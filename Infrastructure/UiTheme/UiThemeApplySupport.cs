using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;
using DocMgr.Models.Shared;

namespace DocMgr.Infrastructure.UiTheme;

/// <summary>
/// 把选定色系写进应用资源。Application 会冻结启动时加载的画刷，因此这里替换资源实例，配合 DynamicResource 刷新界面。
/// </summary>
public static class UiThemeApplySupport
{
    /// <summary>
    /// 按色系键套用主界面配色。未知键回落到默认雾灰。
    /// </summary>
    public static void Apply(string? themeKey)
    {
        if (Application.Current == null)
        {
            return;
        }

        UiThemePalette palette = UiThemePaletteCatalog.Resolve(themeKey);
        ResourceDictionary resources = Application.Current.Resources;

        SetColor(resources, "ThemePrimaryColor", palette.Primary);
        SetColor(resources, "ThemePrimaryDarkColor", palette.PrimaryDark);
        SetColor(resources, "ThemePrimaryDeepColor", palette.PrimaryDeep);
        SetColor(resources, "ThemeCanvasColor", palette.Canvas);
        SetColor(resources, "ThemeSurfaceColor", palette.Surface);
        SetColor(resources, "ThemeLineColor", palette.Line);
        SetColor(resources, "ThemeInkColor", palette.Ink);
        SetColor(resources, "ThemeMutedColor", palette.Muted);
        SetColor(resources, "ThemeDangerColor", palette.Danger);
        SetColor(resources, "ThemeDangerDarkColor", palette.DangerDark);
        SetColor(resources, "ThemeSelectColor", palette.Select);
        SetColor(resources, "ThemeSelectInactiveColor", palette.SelectInactive);
        SetColor(resources, "ThemeAltRowColor", palette.AltRow);
        SetColor(resources, "ThemeShadowColor", palette.Shadow);

        SetBrush(resources, "ThemePrimaryBrush", palette.Primary);
        SetBrush(resources, "ThemePrimaryDarkBrush", palette.PrimaryDark);
        SetBrush(resources, "ThemePrimaryDeepBrush", palette.PrimaryDeep);
        SetBrush(resources, "ThemeCanvasBrush", palette.Canvas);
        SetBrush(resources, "ThemeSurfaceBrush", palette.Surface);
        SetBrush(resources, "ThemeLineBrush", palette.Line);
        SetBrush(resources, "ThemeInkBrush", palette.Ink);
        SetBrush(resources, "ThemeMutedBrush", palette.Muted);
        SetBrush(resources, "ThemeDangerBrush", palette.Danger);
        SetBrush(resources, "ThemeDangerDarkBrush", palette.DangerDark);
        SetBrush(resources, "ThemeSelectBrush", palette.Select);
        SetBrush(resources, "ThemeSelectInactiveBrush", palette.SelectInactive);
        SetBrush(resources, "ThemeAltRowBrush", palette.AltRow);
        SetBrush(resources, "ThemeInputFillBrush", palette.InputFill);
        SetBrush(resources, "ThemeInputHoverBrush", palette.InputHover);
        SetBrush(resources, "ThemeFocusBrush", palette.Primary);
        SetBrush(resources, "ThemeDisabledFillBrush", palette.DisabledFill);
        SetBrush(resources, "ThemeHeaderHoverBrush", palette.PrimaryDark);
        SetBrush(resources, "ThemeReadOnlyFillBrush", palette.ReadOnlyFill);
        SetBrush(resources, "ThemeDisabledInkBrush", palette.DisabledInk);
        SetBrush(resources, "ThemeSelectSelectedBrush", palette.SelectSelected);
        SetBrush(resources, "ThemeGhostFillBrush", palette.GhostFill);
        SetBrush(resources, "ThemeGhostBorderBrush", palette.GhostBorder);
        SetBrush(resources, "ThemeGhostDisabledFillBrush", palette.GhostDisabledFill);
        SetBrush(resources, "ThemeGhostDisabledInkBrush", palette.GhostDisabledInk);
        SetBrush(resources, "ThemeScrollThumbBrush", palette.ScrollThumb);
        SetBrush(resources, "ThemeSecondaryFillBrush", palette.SecondaryFill);
        SetBrush(resources, "ThemeSecondaryBorderBrush", palette.SecondaryBorder);
        SetBrush(resources, "ThemeRowHoverBrush", palette.RowHover);
        SetBrush(resources, "ThemeGridLineBrush", palette.GridLine);
        SetBrush(resources, "ThemeButtonDisabledFillBrush", palette.ButtonDisabledFill);
        SetBrush(resources, "ThemeButtonDisabledBorderBrush", palette.ButtonDisabledBorder);
        SetBrush(resources, "ThemeNavHoverBrush", palette.NavHover);
        SetBrush(resources, "ThemeNavActiveBrush", palette.NavActive);
        SetBrush(resources, "ThemeNavActiveBarBrush", palette.NavActiveBar);
        SetBrush(resources, "ThemeNavDisabledBrush", palette.NavDisabled);
        SetBrush(resources, "ThemeNavSubForegroundBrush", palette.NavSubForeground);
        SetBrush(resources, "ThemeNavSubBrush", palette.NavSub);
        SetBrush(resources, "ThemeNavSubDisabledBrush", palette.NavSubDisabled);
        SetBrush(resources, "ThemeNavMutedBrush", palette.NavMuted);
        SetBrush(resources, "ThemeNavSubSubBrush", palette.NavSubSub);
        SetBrush(resources, "ThemeNavSubSubHoverBrush", palette.NavSubSubHover);
        SetBrush(resources, "ThemeNavSubSubDisabledBrush", palette.NavSubSubDisabled);
        SetBrush(resources, "ThemeNavExpanderForegroundBrush", palette.NavExpanderForeground);
        SetBrush(resources, "ThemeNavExpanderCheckedBrush", palette.NavExpanderChecked);
        SetBrush(resources, "ThemeNavDividerBrush", palette.NavDivider);
        SetBrush(resources, "ThemeNavVersionBrush", palette.NavVersion);
        SetBrush(resources, "ThemeRoleChipFillBrush", palette.RoleChipFill);
        SetBrush(resources, "ThemeRoleChipInkBrush", palette.RoleChipInk);

        SetGradient(resources, "ThemePrimaryButtonBrush", palette.ButtonStart, palette.Primary, palette.PrimaryDark);
        SetGradient(resources, "ThemePrimaryButtonHoverBrush", palette.ButtonHoverStart, palette.ButtonHoverMid, palette.ButtonHoverEnd);
        SetGradient(resources, "ThemeDangerButtonBrush", palette.DangerButtonStart, palette.Danger, palette.DangerDark);
        SetGradient(resources, "ThemeGridHeaderBrush", palette.GridHeaderStart, palette.Primary);
        SetGradient(resources, "ThemeSidebarBrush", palette.PrimaryDeep, palette.SidebarMid, palette.SidebarEnd);
        SetGradient(resources, "ThemeHomeHeroBrush", palette.PrimaryDeep, palette.HeroMid, palette.HeroEnd);

        SetShadow(resources, "ThemeCardShadow", palette.Shadow);
        SetShadow(resources, "ThemeDropShadow", palette.Shadow);
    }

    /// <summary>
    /// 恢复默认雾灰，供注销后回到登录窗前使用。
    /// </summary>
    public static void ApplyDefault()
    {
        Apply(UiThemeKeys.Default);
    }

    private static void SetColor(ResourceDictionary resources, string key, Color color)
    {
        resources[key] = color;
    }

    private static void SetBrush(ResourceDictionary resources, string key, Color color)
    {
        resources[key] = new SolidColorBrush(color);
    }

    private static void SetGradient(ResourceDictionary resources, string key, params Color[] colors)
    {
        LinearGradientBrush? existing = Application.Current.TryFindResource(key) as LinearGradientBrush;
        var brush = new LinearGradientBrush
        {
            StartPoint = existing?.StartPoint ?? new Point(0.5, 0),
            EndPoint = existing?.EndPoint ?? new Point(0.5, 1)
        };

        for (int i = 0; i < colors.Length; i++)
        {
            double offset = existing != null && i < existing.GradientStops.Count
                ? existing.GradientStops[i].Offset
                : colors.Length == 1 ? 0 : (double)i / (colors.Length - 1);
            brush.GradientStops.Add(new GradientStop(colors[i], offset));
        }

        resources[key] = brush;
    }

    private static void SetShadow(ResourceDictionary resources, string key, Color color)
    {
        DropShadowEffect shadow = Application.Current.TryFindResource(key) is DropShadowEffect existing
            ? existing.Clone()
            : new DropShadowEffect
            {
                BlurRadius = 14,
                ShadowDepth = 2,
                Direction = 270,
                Opacity = 0.10
            };

        shadow.Color = color;
        resources[key] = shadow;
    }
}
