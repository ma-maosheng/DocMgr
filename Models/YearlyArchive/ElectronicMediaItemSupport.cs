using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace DocMgr.Models.YearlyArchive
{
    /// <summary>
    /// 电子登记介质明细辅助方法。
    /// </summary>
    public static class ElectronicMediaItemSupport
    {
        /// <summary>
        /// 登记申请存储目录格式说明。
        /// </summary>
        public const string RegistrationStoragePathFormatDescription =
            "格式说明：\\年度\\项目\\资料名称\\资料子项名称；单独填写 \\ 表示根目录";

        /// <summary>
        /// 登记申请存储目录规范性示例。
        /// </summary>
        public const string RegistrationStoragePathFormatExamples =
            "示例：\\ ；\\2026\\基础测绘\\原始资料\\航摄影像";

        private static readonly Regex RegistrationStoragePathPattern =
            new(@"^\\[^\\]+(\\[^\\]+)*$", RegexOptions.CultureInvariant);

        /// <summary>
        /// 递归枚举选项：跳过无权限目录，并跳过目录联接，避免绕回后把同一批文件重复计入。
        /// <see cref="SearchOption.AllDirectories"/> 遇无权限目录会终止整个枚举，
        /// 导致盘符作为父目录时数据量统计为 0、日期解析抛异常。
        /// </summary>
        public static readonly EnumerationOptions RecursiveIgnoreInaccessibleEnumerationOptions = new()
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            ReturnSpecialDirectories = false,
            AttributesToSkip = FileAttributes.ReparsePoint
        };

        private static readonly HashSet<string> IgnoredBusinessDirectoryNames = new(StringComparer.OrdinalIgnoreCase)
        {
            "$Recycle.Bin",
            "System Volume Information",
            "Recovery",
            "Config.Msi",
            "Documents and Settings",
            "found.000",
            "found.001"
        };

        /// <summary>
        /// 子树内可读文件的字节合计，以及这些文件的最早创建时间、最晚修改时间。
        /// </summary>
        public readonly record struct DirectoryTreeMeasure(long Bytes, DateTime? CreatedAt, DateTime? ModifiedAt);

        /// <summary>
        /// 单个文件的大小与时间。读不到时字节为 0、时间为空。
        /// </summary>
        public readonly record struct FileMeasure(long Bytes, DateTime? CreatedAt, DateTime? ModifiedAt);

        /// <summary>
        /// 一级业务文件夹：排除空名、以 . 或 $ 开头、隐藏、系统，以及回收站等系统目录名。
        /// </summary>
        public static bool IsBusinessDirectory(DirectoryInfo directory)
        {
            string name = directory.Name.Trim();
            if (string.IsNullOrWhiteSpace(name)
                || name.StartsWith(".", StringComparison.Ordinal)
                || name.StartsWith("$", StringComparison.Ordinal)
                || IgnoredBusinessDirectoryNames.Contains(name))
            {
                return false;
            }

            try
            {
                if (directory.Attributes.HasFlag(FileAttributes.Hidden)
                    || directory.Attributes.HasFlag(FileAttributes.System))
                {
                    return false;
                }
            }
            catch (IOException)
            {
                return false;
            }
            catch (UnauthorizedAccessException)
            {
                return false;
            }

            return true;
        }

        /// <summary>
        /// 统计目录子树中的文件字节与时间。跳过无权限目录和目录联接，不把文件夹本身计入文件数。
        /// </summary>
        public static DirectoryTreeMeasure MeasureDirectoryTree(string directoryPath)
        {
            long bytes = 0;
            DateTime? createdAt = null;
            DateTime? modifiedAt = null;
            try
            {
                foreach (FileInfo info in new DirectoryInfo(directoryPath).EnumerateFiles("*", RecursiveIgnoreInaccessibleEnumerationOptions))
                {
                    FileMeasure measure = MeasureFile(info);
                    if (measure.Bytes <= 0 && measure.CreatedAt == null && measure.ModifiedAt == null)
                    {
                        continue;
                    }

                    bytes += measure.Bytes;
                    if (createdAt == null || (measure.CreatedAt != null && measure.CreatedAt < createdAt))
                    {
                        createdAt = measure.CreatedAt ?? createdAt;
                    }

                    if (modifiedAt == null || (measure.ModifiedAt != null && measure.ModifiedAt > modifiedAt))
                    {
                        modifiedAt = measure.ModifiedAt ?? modifiedAt;
                    }
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }

            return new DirectoryTreeMeasure(bytes, createdAt, modifiedAt);
        }

        /// <summary>
        /// 读取文件大小与时间。失败时返回空测量，调用方仍可保留这条文件明细。
        /// </summary>
        public static FileMeasure MeasureFile(FileInfo info)
        {
            try
            {
                return new FileMeasure(info.Length, info.CreationTime, info.LastWriteTime);
            }
            catch (IOException)
            {
                return default;
            }
            catch (UnauthorizedAccessException)
            {
                return default;
            }
        }

        /// <summary>
        /// 字节换算为 MB，保留 4 位小数。0 字节返回 0。
        /// </summary>
        public static decimal BytesToMb(long bytes)
        {
            if (bytes <= 0)
            {
                return 0;
            }

            return Math.Round(bytes / 1024m / 1024m, 4);
        }

        /// <summary>
        /// 目录型：子项有统一父目录；父目录下可同时有文件与一级子目录，明细 <c>EntryKind</c> 允许混合。
        /// </summary>
        public static bool IsDirectoryOrganizationForm(string? dataOrganizationForm) =>
            string.Equals(
                dataOrganizationForm?.Trim(),
                ArchiveRegisterDomainValues.ElectronicDataOrganizationFormDirectory,
                StringComparison.Ordinal);

        /// <summary>
        /// 缺省条目类型提示值。目录型允许混合，不得用本方法强制覆盖已扫描的 <c>EntryKind</c>。
        /// </summary>
        public static string ResolveEntryKind(string? dataOrganizationForm)
        {
            return IsDirectoryOrganizationForm(dataOrganizationForm)
                ? ArchiveRegisterDomainValues.ElectronicEntryKindDirectory
                : string.Empty;
        }

        /// <summary>
        /// 明细未填 <c>EntryKind</c> 时不猜测（允许目录/文件混合）。
        /// </summary>
        public static string ResolveMissingEntryKindFallback(string? dataOrganizationForm)
        {
            return string.Empty;
        }

        public static bool IsAllowedEntryKind(string? dataOrganizationForm, string? entryKind)
        {
            string kind = entryKind?.Trim() ?? string.Empty;
            if (IsDirectoryOrganizationForm(dataOrganizationForm))
            {
                return string.Equals(kind, ArchiveRegisterDomainValues.ElectronicEntryKindDirectory, StringComparison.Ordinal)
                    || string.Equals(kind, ArchiveRegisterDomainValues.ElectronicEntryKindFile, StringComparison.Ordinal);
            }

            return false;
        }

        /// <summary>
        /// 校验数据组织形式与目录/文件明细种类是否一致（建档、出入网、存量直办共用）。
        /// </summary>
        public static IReadOnlyList<string> CollectDataOrganizationEntryErrors(
            string? dataOrganizationForm,
            IEnumerable<YearlyArchiveRegisterElectronicMediaItemEntry>? entries,
            string itemPrefix,
            bool requireEntries)
        {
            var errors = new List<string>();
            var list = entries?.ToList() ?? [];
            string form = dataOrganizationForm?.Trim() ?? string.Empty;

            if (requireEntries && list.Count == 0)
            {
                errors.Add($"{itemPrefix}至少需要一条目录/文件明细");
                return errors;
            }

            if (list.Count == 0 || string.IsNullOrWhiteSpace(form))
            {
                return errors;
            }

            if (IsDirectoryOrganizationForm(form))
            {
                if (list.Any(entry => !IsAllowedEntryKind(form, entry.EntryKind)))
                {
                    errors.Add($"{itemPrefix}目录型明细只能是目录或文件");
                }

                return errors;
            }

            return errors;
        }

        public static int CountDirectoryEntries(IEnumerable<YearlyArchiveRegisterElectronicMediaItemEntry>? entries) =>
            entries?.Count(entry => string.Equals(
                entry.EntryKind?.Trim(),
                ArchiveRegisterDomainValues.ElectronicEntryKindDirectory,
                StringComparison.Ordinal)) ?? 0;

        public static int CountFileEntries(IEnumerable<YearlyArchiveRegisterElectronicMediaItemEntry>? entries) =>
            entries?.Count(entry => string.Equals(
                entry.EntryKind?.Trim(),
                ArchiveRegisterDomainValues.ElectronicEntryKindFile,
                StringComparison.Ordinal)) ?? 0;

        public static string ResolveSubCategoryScope(string? materialCategory)
        {
            if (string.Equals(materialCategory, ArchiveRegisterDomainValues.ElectronicMaterialCategoryDocument, StringComparison.Ordinal))
            {
                return ArchiveRegisterDomainValues.ElectronicMaterialCategoryDocumentScope;
            }

            if (string.Equals(materialCategory, ArchiveRegisterDomainValues.ElectronicMaterialCategoryData, StringComparison.Ordinal))
            {
                return ArchiveRegisterDomainValues.ElectronicMaterialCategoryDataScope;
            }

            if (string.Equals(materialCategory, ArchiveRegisterDomainValues.ElectronicMaterialCategorySoftware, StringComparison.Ordinal))
            {
                return ArchiveRegisterDomainValues.ElectronicMaterialCategorySoftwareScope;
            }

            return string.Empty;
        }

        public static string BuildStoragePathSummary(YearlyArchiveRegisterMedia media)
        {
            ArgumentNullException.ThrowIfNull(media);

            return JoinDistinctValues(
                media.Items.Select(item => item.StoragePath),
                "；",
                StringComparer.OrdinalIgnoreCase);
        }

        public static decimal ResolveMediaDataSizeMb(YearlyArchiveRegisterMedia media)
        {
            ArgumentNullException.ThrowIfNull(media);

            return media.Items.Sum(ResolveMediaItemDataSizeMb);
        }

        public static decimal ResolveMediaItemDataSizeMb(YearlyArchiveRegisterMediaItem item)
        {
            ArgumentNullException.ThrowIfNull(item);

            var detail = item.ElectronicDetail;
            if (detail == null)
            {
                return 0;
            }

            if (detail.DataSizeMb > 0)
            {
                return detail.DataSizeMb;
            }

            return detail.Entries.Sum(entry => entry.SizeMb ?? 0);
        }

        /// <summary>
        /// 是否为盘符根目录（如 D:\）。
        /// </summary>
        public static bool IsDriveRoot(string? path)
        {
            string trimmed = path?.Trim() ?? string.Empty;
            if (trimmed.Length != 3)
            {
                return false;
            }

            return char.IsLetter(trimmed[0])
                && trimmed[1] == ':'
                && (trimmed[2] == '\\' || trimmed[2] == '/');
        }

        /// <summary>
        /// 登记申请用存储目录：去掉盘符，统一为 “\目录\子目录” 形式；仅根目录时为 “\”。
        /// </summary>
        public static string FormatStoragePathForRegistration(string? path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return string.Empty;
            }

            path = path.Trim().Replace('/', '\\');

            if (path.StartsWith(@"\\", StringComparison.Ordinal))
            {
                path = "\\" + path[2..];
            }
            else if (path.Length >= 2 && path[1] == ':')
            {
                path = path[2..];
            }

            path = path.TrimStart('\\').TrimEnd('\\');
            return string.IsNullOrEmpty(path) ? "\\" : "\\" + path;
        }

        /// <summary>
        /// 是否为登记申请允许的根目录 “\”。
        /// </summary>
        public static bool IsRegistrationRootStoragePath(string? path) =>
            string.Equals(FormatStoragePathForRegistration(path), "\\", StringComparison.Ordinal);

        /// <summary>
        /// 校验并规范化登记申请用的存储目录。允许单独填写 “\” 表示根目录。
        /// </summary>
        public static bool TryValidateRegistrationStoragePath(
            string? path,
            out string normalizedPath,
            out string errorMessage)
        {
            normalizedPath = string.Empty;
            errorMessage = string.Empty;

            if (string.IsNullOrWhiteSpace(path))
            {
                errorMessage = "未填写";
                return false;
            }

            normalizedPath = FormatStoragePathForRegistration(path);
            if (IsRegistrationRootStoragePath(normalizedPath))
            {
                return true;
            }

            if (!RegistrationStoragePathPattern.IsMatch(normalizedPath))
            {
                errorMessage = $"格式不规范，请使用 {RegistrationStoragePathFormatDescription}（{RegistrationStoragePathFormatExamples}）";
                return false;
            }

            var segments = normalizedPath[1..].Split('\\', StringSplitOptions.None);
            foreach (var segment in segments)
            {
                if (string.IsNullOrWhiteSpace(segment))
                {
                    errorMessage = "目录层级不能包含空段或连续反斜杠";
                    return false;
                }

                if (segment is "." or "..")
                {
                    errorMessage = "目录名不能为 . 或 ..";
                    return false;
                }

                if (segment.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                {
                    errorMessage = $"目录名“{segment}”包含非法字符";
                    return false;
                }
            }

            return true;
        }

        public static string BuildStoragePathDisplaySummary(YearlyArchiveRegisterMedia media)
        {
            ArgumentNullException.ThrowIfNull(media);

            return string.Join("\n", CollectStoragePathDisplayLines(media));
        }

        public static IReadOnlyList<string> CollectStoragePathDisplayLines(YearlyArchiveRegisterMedia media)
        {
            return CollectMediaContentPathLines(media)
                .Select(line => line.StoragePath)
                .ToList();
        }

        public static IReadOnlyList<ElectronicMediaContentPathLine> CollectMediaContentPathLines(YearlyArchiveRegisterMedia media)
        {
            ArgumentNullException.ThrowIfNull(media);

            return OrderMediaItems(media.Items)
                .SelectMany(CollectMediaItemContentPathLines)
                .Where(line => !string.IsNullOrWhiteSpace(line.ItemName)
                    || !string.IsNullOrWhiteSpace(line.StoragePath))
                .ToList();
        }

        /// <summary>
        /// 单条资料子项在列表中的子项名称与来源路径（子项内多段时用换行合并为同一行展示）。
        /// </summary>
        public static ElectronicMediaContentPathLine ResolveMediaItemDisplayContentPathLine(YearlyArchiveRegisterMediaItem item)
        {
            ArgumentNullException.ThrowIfNull(item);

            var lines = CollectMediaItemContentPathLines(item).ToList();
            if (lines.Count == 0)
            {
                return new ElectronicMediaContentPathLine(
                    item.ContentDesc?.Trim() ?? string.Empty,
                    FormatStoragePathForRegistration(item.StoragePath));
            }

            if (lines.Count == 1)
            {
                return lines[0];
            }

            return new ElectronicMediaContentPathLine(
                string.Join("\n", lines.Select(line => line.ItemName)),
                string.Join("\n", lines.Select(line => line.StoragePath)));
        }

        public static string BuildItemNameDisplay(YearlyArchiveRegisterMedia media)
        {
            ArgumentNullException.ThrowIfNull(media);

            return string.Join("\n", CollectItemNameDisplayLines(media));
        }

        public static IReadOnlyList<string> CollectItemNameDisplayLines(YearlyArchiveRegisterMedia media)
        {
            return CollectMediaContentPathLines(media)
                .Select(line => line.ItemName)
                .ToList();
        }

        private static IEnumerable<YearlyArchiveRegisterMediaItem> OrderMediaItems(
            IEnumerable<YearlyArchiveRegisterMediaItem> items)
        {
            return items
                .OrderBy(item => item.ContentDesc, StringComparer.OrdinalIgnoreCase)
                .ThenBy(item => item.Id);
        }

        private static IEnumerable<ElectronicMediaContentPathLine> CollectMediaItemContentPathLines(
            YearlyArchiveRegisterMediaItem item)
        {
            var summaries = SplitDelimitedTextSegments(item.ContentDesc).ToList();
            var paths = ResolveMediaItemStoragePathSegments(item).ToList();

            if (summaries.Count == 0 && paths.Count == 0)
            {
                yield break;
            }

            if (summaries.Count <= 1 && paths.Count <= 1)
            {
                yield return new ElectronicMediaContentPathLine(
                    summaries.FirstOrDefault() ?? string.Empty,
                    paths.FirstOrDefault() ?? string.Empty);
                yield break;
            }

            int lineCount = Math.Max(summaries.Count, paths.Count);
            for (int index = 0; index < lineCount; index++)
            {
                yield return new ElectronicMediaContentPathLine(
                    index < summaries.Count ? summaries[index] : string.Empty,
                    index < paths.Count ? paths[index] : string.Empty);
            }
        }

        private static IEnumerable<string> ResolveMediaItemStoragePathSegments(YearlyArchiveRegisterMediaItem item)
        {
            var storagePathSegments = SplitPathSegments(item.StoragePath)
                .Select(NormalizePathLine)
                .Where(path => !string.IsNullOrWhiteSpace(path))
                .ToList();

            if (storagePathSegments.Count > 0)
            {
                return storagePathSegments;
            }

            return CollectElectronicEntryFullPaths(item)
                .Select(NormalizePathLine)
                .Where(path => !string.IsNullOrWhiteSpace(path));
        }

        private static string NormalizePathLine(string path)
        {
            path = path.Trim().Replace('/', '\\');
            if (string.IsNullOrWhiteSpace(path))
            {
                return string.Empty;
            }

            // 登记存储目录：\目录\子目录（无盘符），保持原样。
            if (path.StartsWith("\\", StringComparison.Ordinal))
            {
                return path;
            }

            if (!Path.IsPathRooted(path))
            {
                return path;
            }

            try
            {
                return Path.GetFullPath(path);
            }
            catch (IOException)
            {
                return path;
            }
            catch (ArgumentException)
            {
                return path;
            }
        }

        private static IEnumerable<string> CollectElectronicEntryFullPaths(YearlyArchiveRegisterMediaItem item)
        {
            if (item.ElectronicDetail?.Entries == null || item.ElectronicDetail.Entries.Count == 0)
            {
                yield break;
            }

            string root = item.StoragePath?.Trim() ?? string.Empty;
            foreach (var entry in item.ElectronicDetail.Entries.OrderBy(e => e.SortOrder))
            {
                string relative = entry.EntryName?.Trim() ?? string.Empty;
                if (string.IsNullOrWhiteSpace(relative))
                {
                    continue;
                }

                if (Path.IsPathRooted(relative))
                {
                    yield return Path.GetFullPath(relative);
                    continue;
                }

                if (string.IsNullOrWhiteSpace(root))
                {
                    yield return relative;
                    continue;
                }

                yield return Path.GetFullPath(Path.Combine(root, relative));
            }
        }

        private static IEnumerable<string> SplitPathSegments(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                yield break;
            }

            foreach (var segment in value.Split(['；', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (!string.IsNullOrWhiteSpace(segment))
                {
                    yield return segment;
                }
            }
        }

        private static IEnumerable<string> SplitDelimitedTextSegments(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                yield break;
            }

            foreach (var segment in value.Split(['；', ';', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (!string.IsNullOrWhiteSpace(segment))
                {
                    yield return segment;
                }
            }
        }

        private static string JoinDistinctValues(
            IEnumerable<string?> values,
            string separator,
            StringComparer comparer)
        {
            return string.Join(separator, values
                .Where(value => !string.IsNullOrWhiteSpace(value))
                .Distinct(comparer)!);
        }

        public static string FormatSizeMb(decimal sizeMb)
        {
            if (sizeMb <= 0)
            {
                return "0 MB";
            }

            if (sizeMb >= 1024)
            {
                return $"{Math.Round(sizeMb / 1024m, 2):0.##} GB";
            }

            return $"{Math.Round(sizeMb, 2):0.##} MB";
        }

        /// <summary>
        /// 构建电子子项打印扩展信息片段（资料类型、所属子类、组织形式、数据量、目录/文件个数）。
        /// </summary>
        public static IReadOnlyList<string> BuildElectronicItemPrintExtraParts(YearlyArchiveRegisterMediaItem item)
        {
            ArgumentNullException.ThrowIfNull(item);

            var detail = item.ElectronicDetail;
            if (detail == null)
            {
                return Array.Empty<string>();
            }

            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(detail.MaterialCategory))
            {
                parts.Add($"资料类型：{detail.MaterialCategory}");
            }

            if (!string.IsNullOrWhiteSpace(detail.SubCategory))
            {
                parts.Add($"所属子类：{detail.SubCategory}");
            }

            if (!string.IsNullOrWhiteSpace(detail.DataOrganizationForm))
            {
                parts.Add($"组织形式：{detail.DataOrganizationForm}");
            }

            if (detail.DataSizeMb > 0)
            {
                parts.Add($"数据量：{FormatSizeMb(detail.DataSizeMb)}");
            }

            int entryCount = detail.Entries?.Count ?? 0;
            if (entryCount > 0)
            {
                parts.Add(BuildScannedEntryCountDisplay(detail.DataOrganizationForm, detail.Entries, treatAsUnknown: false));
            }

            return parts;
        }

        public static string FormatModifiedDate(DateTime? modifiedAt)
        {
            return modifiedAt?.ToString("yyyy-MM-dd HH:mm") ?? "-";
        }

        public static DateTime? ResolveEntryCreatedAt(string fullPath, string? entryKind)
        {
            if (string.IsNullOrWhiteSpace(fullPath))
            {
                return null;
            }

            if (string.Equals(entryKind, ArchiveRegisterDomainValues.ElectronicEntryKindFile, StringComparison.Ordinal))
            {
                if (!File.Exists(fullPath))
                {
                    return null;
                }

                return new FileInfo(fullPath).CreationTime;
            }

            if (!Directory.Exists(fullPath))
            {
                return null;
            }

            DateTime? earliest = null;
            foreach (var filePath in Directory.EnumerateFiles(fullPath, "*", RecursiveIgnoreInaccessibleEnumerationOptions))
            {
                try
                {
                    var creationTime = new FileInfo(filePath).CreationTime;
                    if (earliest == null || creationTime < earliest)
                    {
                        earliest = creationTime;
                    }
                }
                catch (IOException)
                {
                    // 个别文件读取失败时跳过，继续在其余文件中求最早创建时间。
                }
                catch (UnauthorizedAccessException)
                {
                    // 无访问权限的文件跳过，继续遍历其余文件。
                }
            }

            if (earliest != null)
            {
                return earliest;
            }

            try
            {
                return new DirectoryInfo(fullPath).CreationTime;
            }
            catch (IOException)
            {
                return null;
            }
            catch (UnauthorizedAccessException)
            {
                return null;
            }
        }

        public static DateTime? ResolveEntryModifiedAt(string fullPath, string? entryKind)
        {
            if (string.IsNullOrWhiteSpace(fullPath))
            {
                return null;
            }

            if (string.Equals(entryKind, ArchiveRegisterDomainValues.ElectronicEntryKindFile, StringComparison.Ordinal))
            {
                if (!File.Exists(fullPath))
                {
                    return null;
                }

                return new FileInfo(fullPath).LastWriteTime;
            }

            if (!Directory.Exists(fullPath))
            {
                return null;
            }

            DateTime? latest = null;
            foreach (var filePath in Directory.EnumerateFiles(fullPath, "*", RecursiveIgnoreInaccessibleEnumerationOptions))
            {
                try
                {
                    var writeTime = new FileInfo(filePath).LastWriteTime;
                    if (latest == null || writeTime > latest)
                    {
                        latest = writeTime;
                    }
                }
                catch (IOException)
                {
                    // 个别文件读取失败时跳过，继续在其余文件中求最近修改时间。
                }
                catch (UnauthorizedAccessException)
                {
                    // 无访问权限的文件跳过，继续遍历其余文件。
                }
            }

            if (latest != null)
            {
                return latest;
            }

            try
            {
                return new DirectoryInfo(fullPath).LastWriteTime;
            }
            catch (IOException)
            {
                return null;
            }
            catch (UnauthorizedAccessException)
            {
                return null;
            }
        }

        public static string BuildContentScanSummary(
            string? dataOrganizationForm,
            int entryCount,
            int directoryEntryCount,
            int fileEntryCount,
            decimal totalSizeMb)
        {
            if (entryCount <= 0)
            {
                return "尚未扫描目录/文件明细";
            }

            string sizeText = FormatSizeMb(totalSizeMb);
            if (IsDirectoryOrganizationForm(dataOrganizationForm))
            {
                string countText = ElectronicContentEntryStatsSupport.FormatFilePlusFolder(fileEntryCount, directoryEntryCount);
                return $"已扫描 {ElectronicContentEntryStatsSupport.FilePlusFolderTitle} {countText}，合计 {sizeText}";
            }

            return $"已加载 {entryCount} 条明细，合计 {sizeText}";
        }

        public static string BuildScannedEntryCountDisplay(
            string? dataOrganizationForm,
            IEnumerable<YearlyArchiveRegisterElectronicMediaItemEntry>? entries,
            bool treatAsUnknown)
        {
            var list = entries?.ToList() ?? [];
            if (treatAsUnknown && list.Count == 0)
            {
                return $"{ElectronicContentEntryStatsSupport.FilePlusFolderTitle}：未知";
            }

            int directoryCount = CountDirectoryEntries(list);
            int fileCount = CountFileEntries(list);
            if (IsDirectoryOrganizationForm(dataOrganizationForm))
            {
                return $"{ElectronicContentEntryStatsSupport.FilePlusFolderTitle} {ElectronicContentEntryStatsSupport.FormatFilePlusFolder(fileCount, directoryCount)}";
            }

            return $"明细个数：{list.Count}";
        }

        public static string BuildScannedEntryCountDisplayFromKinds(
            string? dataOrganizationForm,
            IEnumerable<string?> entryKinds,
            bool treatAsUnknown)
        {
            var mapped = (entryKinds ?? Array.Empty<string?>())
                .Select(kind => new YearlyArchiveRegisterElectronicMediaItemEntry
                {
                    EntryKind = kind?.Trim() ?? string.Empty
                });
            return BuildScannedEntryCountDisplay(dataOrganizationForm, mapped, treatAsUnknown);
        }
    }
}
