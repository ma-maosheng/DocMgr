using System.Threading;

namespace DocMgr.Infrastructure;

/// <summary>
/// 各终端（含运行 SQL Server 的库服务器本机）发现库内更高版本后的升级判定与互斥。
/// </summary>
public static class AppReleaseClientUpgradeSupport
{
    private static int _upgradeStarted;

    /// <summary>本进程是否已开始下载并启动静默安装。</summary>
    public static bool IsUpgradeInProgress => Volatile.Read(ref _upgradeStarted) != 0;

    /// <summary>库内版本高于本机当前程序版本时需要升级。</summary>
    public static bool NeedsUpgrade(string? publishedVersion) =>
        AppReleaseVersionSupport.IsNewer(publishedVersion, AppVersionInfo.DisplayVersion);

    /// <summary>升级前提示。登录时与已打开主窗口时共用。</summary>
    public static string BuildUpgradePrompt(string publishedVersion) =>
        $"检测到新版本 {publishedVersion}（当前 {AppVersionInfo.DisplayVersion}）。\n\n将下载安装包并自动安装，完成后重新打开。请稍候，不要关闭计算机。";

    /// <summary>抢到升级执行权时返回 true，避免登录、上传和主窗口检查同时启动安装。</summary>
    public static bool TryBeginUpgrade() =>
        Interlocked.CompareExchange(ref _upgradeStarted, 1, 0) == 0;

    /// <summary>下载或启动安装失败后允许再次尝试。</summary>
    public static void ClearUpgradeMark() =>
        Interlocked.Exchange(ref _upgradeStarted, 0);
}
