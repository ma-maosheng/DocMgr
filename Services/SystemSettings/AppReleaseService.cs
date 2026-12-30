using System.Data;
using System.IO;
using DocMgr.Data;
using DocMgr.Infrastructure;
using DocMgr.Models.SystemSettings;
using DocMgr.Services.Interfaces;
using DocMgr.Services.YearlyArchive;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace DocMgr.Services.SystemSettings;

/// <summary>
/// 将安装包存入 SQL Server，并在各终端（含数据库服务器本机）发现更高版本时写到临时目录后静默安装。
/// </summary>
public sealed class AppReleaseService : IAppReleaseService
{
    private static readonly TimeSpan CommandTimeout = TimeSpan.FromMinutes(5);

    private readonly AppDbContext _dbContext;

    public AppReleaseService(AppDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    /// <inheritdoc />
    public async Task<AppReleasePackageSummary?> GetPublishedAsync(CancellationToken cancellationToken = default)
    {
        return await _dbContext.AppReleasePackages
            .AsNoTracking()
            .OrderByDescending(item => item.Id)
            .Select(item => new AppReleasePackageSummary
            {
                Id = item.Id,
                Version = item.Version,
                FileName = item.FileName,
                FileSize = item.FileSize,
                UploadedAt = item.UploadedAt,
                UploaderName = item.UploaderName
            })
            .FirstOrDefaultAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async Task<AppReleaseUploadResult> UploadAsync(
        string filePath,
        User user,
        CancellationToken cancellationToken = default)
    {
        if (!ArchiveRegisterBusinessRules.IsSystemAdministrator(user))
        {
            return AppReleaseUploadResult.Fail("仅系统管理员可上传安装包。");
        }

        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            return AppReleaseUploadResult.Fail("未找到要上传的安装包。");
        }

        string extension = Path.GetExtension(filePath);
        if (!string.Equals(extension, ".exe", StringComparison.OrdinalIgnoreCase))
        {
            return AppReleaseUploadResult.Fail("请选择本系统打出的 DocMgr-Setup 安装包（.exe）。");
        }

        var fileInfo = new FileInfo(filePath);
        if (fileInfo.Length < AppReleaseVersionSupport.MinPackageBytes
            || fileInfo.Length > AppReleaseVersionSupport.MaxPackageBytes)
        {
            return AppReleaseUploadResult.Fail("安装包大小应在 1 MB 到 300 MB 之间。");
        }

        if (!await IsWindowsExecutableAsync(filePath, cancellationToken))
        {
            return AppReleaseUploadResult.Fail("所选文件不是可执行的 Windows 安装包。");
        }

        if (!AppReleaseVersionSupport.TryReadPackageVersion(filePath, out string version))
        {
            return AppReleaseUploadResult.Fail("无法从安装包读取版本号。请使用本系统打出的 DocMgr-Setup 安装包。");
        }

        AppReleasePackageSummary? published = await GetPublishedAsync(cancellationToken);
        if (published != null
            && AppReleaseVersionSupport.TryNormalize(published.Version, out string publishedVersion)
            && Version.Parse(version) < Version.Parse(publishedVersion))
        {
            return AppReleaseUploadResult.Fail($"库内已发布 {publishedVersion}，不能改成更低的 {version}。");
        }

        byte[] content = await File.ReadAllBytesAsync(filePath, cancellationToken);
        if (content.LongLength != fileInfo.Length)
        {
            return AppReleaseUploadResult.Fail("读取安装包失败，请重新选择文件。");
        }

        string uploaderName = string.IsNullOrWhiteSpace(user.RealName) ? user.LoginName : user.RealName.Trim();
        var package = new AppReleasePackage
        {
            Version = version,
            FileName = Path.GetFileName(filePath),
            FileSize = content.LongLength,
            FileContent = content,
            UploadedAt = DateTime.Now,
            UploaderName = uploaderName
        };

        int? previousTimeout = _dbContext.Database.GetCommandTimeout();
        _dbContext.Database.SetCommandTimeout(CommandTimeout);
        try
        {
            await using var transaction = await _dbContext.Database.BeginTransactionAsync(cancellationToken);
            await _dbContext.AppReleasePackages.ExecuteDeleteAsync(cancellationToken);
            _dbContext.AppReleasePackages.Add(package);
            await _dbContext.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        finally
        {
            _dbContext.Database.SetCommandTimeout(previousTimeout);
        }

        string sameVersionNote = published != null
            && AppReleaseVersionSupport.TryNormalize(published.Version, out string current)
            && string.Equals(current, version, StringComparison.Ordinal)
            ? "已替换同版本安装包。"
            : "已发布新版本。";
        return AppReleaseUploadResult.Ok($"{sameVersionNote}版本 {version}。所有终端（含数据库服务器本机）若低于该版本将自动安装。");
    }

    /// <inheritdoc />
    public Task<AppReleaseUpgradeStartResult> DownloadAndStartInstallerAsync(
        int packageId,
        IProgress<AppReleaseDownloadProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        // Microsoft.Data.SqlClient 异步读取大 varbinary(max) 会极慢甚至看似卡死；改在后台线程同步流式写出。
        string? connectionString = _dbContext.Database.GetDbConnection().ConnectionString;
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return Task.FromResult(AppReleaseUpgradeStartResult.Fail("无法读取数据库连接，不能下载安装包。"));
        }

        return Task.Run(
            () => DownloadAndStartInstaller(connectionString, packageId, progress, cancellationToken),
            cancellationToken);
    }

    /// <summary>同步流式下载安装包并启动静默升级。仅在后台线程调用。</summary>
    private static AppReleaseUpgradeStartResult DownloadAndStartInstaller(
        string connectionString,
        int packageId,
        IProgress<AppReleaseDownloadProgress>? progress,
        CancellationToken cancellationToken)
    {
        string? setupPath = null;
        try
        {
            var builder = new SqlConnectionStringBuilder(connectionString)
            {
                MultipleActiveResultSets = false
            };

            using var connection = new SqlConnection(builder.ConnectionString);
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandTimeout = (int)CommandTimeout.TotalSeconds;
            command.CommandText = """
                SELECT [Version], [FileSize], [FileContent]
                FROM [AppReleasePackages]
                WHERE [Id] = @packageId
                """;
            command.Parameters.Add(new SqlParameter("@packageId", SqlDbType.Int) { Value = packageId });

            using var reader = command.ExecuteReader(CommandBehavior.SequentialAccess | CommandBehavior.SingleRow);
            if (!reader.Read())
            {
                return AppReleaseUpgradeStartResult.Fail("库内安装包内容为空，请联系系统管理员重新上传。");
            }

            string versionText = reader.IsDBNull(0) ? string.Empty : reader.GetString(0);
            long fileSize = reader.IsDBNull(1) ? 0 : reader.GetInt64(1);
            if (reader.IsDBNull(2) || fileSize <= 0)
            {
                return AppReleaseUpgradeStartResult.Fail("库内安装包内容为空，请联系系统管理员重新上传。");
            }

            string directory = Path.Combine(Path.GetTempPath(), "DocMgrUpgrade");
            Directory.CreateDirectory(directory);
            string version = AppReleaseVersionSupport.TryNormalize(versionText, out string canonical)
                ? canonical
                : "package";
            setupPath = Path.Combine(directory, "DocMgr-Setup-" + version + ".exe");
            progress?.Report(new AppReleaseDownloadProgress(0, fileSize));

            using (Stream blob = reader.GetStream(2))
            using (var output = new FileStream(setupPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920))
            {
                byte[] buffer = new byte[81920];
                long copied = 0;
                int read;
                while ((read = blob.Read(buffer, 0, buffer.Length)) > 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    output.Write(buffer, 0, read);
                    copied += read;
                    progress?.Report(new AppReleaseDownloadProgress(copied, fileSize));
                }

                if (copied != fileSize)
                {
                    TryDeleteUpgradeFile(setupPath);
                    return AppReleaseUpgradeStartResult.Fail("库内安装包大小与记录不一致，请联系系统管理员重新上传。");
                }
            }

            if (!IsWindowsExecutableFile(setupPath))
            {
                TryDeleteUpgradeFile(setupPath);
                return AppReleaseUpgradeStartResult.Fail("库内安装包不是可执行文件，请联系系统管理员重新上传。");
            }

            if (!AppReleaseVersionSupport.TryReadPackageVersion(setupPath, out string fileVersion)
                || !string.Equals(fileVersion, version, StringComparison.Ordinal))
            {
                TryDeleteUpgradeFile(setupPath);
                return AppReleaseUpgradeStartResult.Fail("安装包里的版本号与发布记录不一致，已停止安装。请联系系统管理员重新上传。");
            }

            AppReleaseVersionSupport.StartSilentUpgrade(setupPath);
            return AppReleaseUpgradeStartResult.Ok();
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException or SqlException)
        {
            if (!string.IsNullOrWhiteSpace(setupPath))
            {
                TryDeleteUpgradeFile(setupPath);
            }

            return AppReleaseUpgradeStartResult.Fail("准备安装失败：" + ex.Message);
        }
    }

    private static void TryDeleteUpgradeFile(string setupPath)
    {
        try
        {
            if (File.Exists(setupPath))
            {
                File.Delete(setupPath);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static async Task<bool> IsWindowsExecutableAsync(string filePath, CancellationToken cancellationToken)
    {
        byte[] header = new byte[2];
        await using var stream = File.OpenRead(filePath);
        int read = await stream.ReadAsync(header.AsMemory(0, 2), cancellationToken);
        return read == 2 && header[0] == (byte)'M' && header[1] == (byte)'Z';
    }

    private static bool IsWindowsExecutableFile(string filePath)
    {
        byte[] header = new byte[2];
        using var stream = File.OpenRead(filePath);
        int read = stream.Read(header, 0, 2);
        return read == 2 && header[0] == (byte)'M' && header[1] == (byte)'Z';
    }
}
