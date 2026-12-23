using System;
using System.Collections.Generic;

namespace DocMgr.Models.Shared;

/// <summary>
/// 可选界面色系目录。未知键回落到默认雾灰。
/// </summary>
public static class UiThemeCatalog
{
    /// <summary>个人设置下拉用的色系列表。</summary>
    public static IReadOnlyList<UiThemeOption> Options { get; } =
    [
        new UiThemeOption(UiThemeKeys.FogGray, "雾灰"),
        new UiThemeOption(UiThemeKeys.SurveyTeal, "测绘青绿"),
        new UiThemeOption(UiThemeKeys.InkBlue, "墨蓝"),
        new UiThemeOption(UiThemeKeys.PineGreen, "松柏绿"),
        new UiThemeOption(UiThemeKeys.WarmUmber, "暖褐"),
        new UiThemeOption(UiThemeKeys.SlateGray, "青灰"),
        new UiThemeOption(UiThemeKeys.StoneGray, "岩灰"),
        new UiThemeOption(UiThemeKeys.Graphite, "石墨"),
        new UiThemeOption(UiThemeKeys.CoolGray, "冷灰"),
        new UiThemeOption(UiThemeKeys.WarmGray, "暖灰"),
        new UiThemeOption(UiThemeKeys.SteelGray, "钢灰"),
        new UiThemeOption(UiThemeKeys.SandGray, "砂灰"),
        new UiThemeOption(UiThemeKeys.OliveGray, "橄榄灰"),
        new UiThemeOption(UiThemeKeys.Taupe, "灰褐")
    ];

    /// <summary>
    /// 将偏好中的色系键规范为目录内已知值。
    /// </summary>
    public static string Normalize(string? themeKey)
    {
        string key = themeKey?.Trim() ?? string.Empty;
        foreach (UiThemeOption option in Options)
        {
            if (string.Equals(option.Key, key, StringComparison.Ordinal))
            {
                return option.Key;
            }
        }

        return UiThemeKeys.Default;
    }

    /// <summary>
    /// 判断色系键是否属于当前可选目录。
    /// </summary>
    public static bool IsKnown(string? themeKey)
    {
        string key = themeKey?.Trim() ?? string.Empty;
        foreach (UiThemeOption option in Options)
        {
            if (string.Equals(option.Key, key, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }
}
