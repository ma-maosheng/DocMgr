namespace DocMgr.Models.Shared;

/// <summary>
/// 个人设置中的界面色系选项。
/// </summary>
public sealed class UiThemeOption
{
    /// <summary>
    /// 创建色系选项。
    /// </summary>
    public UiThemeOption(string key, string displayName)
    {
        Key = key;
        DisplayName = displayName;
    }

    /// <summary>写入偏好的色系键。</summary>
    public string Key { get; }

    /// <summary>界面显示名称。</summary>
    public string DisplayName { get; }
}
