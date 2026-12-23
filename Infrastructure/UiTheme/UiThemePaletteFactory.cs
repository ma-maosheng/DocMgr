using System;
using System.Windows.Media;

namespace DocMgr.Infrastructure.UiTheme;

/// <summary>
/// 由主色、底色和文字色生成一套完整界面色板，供中性色系复用。
/// </summary>
internal static class UiThemePaletteFactory
{
    private static readonly Color White = Colors.White;
    private static readonly Color Black = Colors.Black;
    private static readonly Color Danger = C("#A85A5A");
    private static readonly Color DangerDark = C("#8F4A4A");
    private static readonly Color DangerButtonStart = C("#B56A6A");

    /// <summary>
    /// 按种子色生成中性色系色板。
    /// </summary>
    public static UiThemePalette Create(
        string key,
        string primary,
        string primaryDark,
        string primaryDeep,
        string canvas,
        string ink,
        string muted)
    {
        Color primaryColor = C(primary);
        Color primaryDarkColor = C(primaryDark);
        Color primaryDeepColor = C(primaryDeep);
        Color canvasColor = C(canvas);
        Color inkColor = C(ink);
        Color mutedColor = C(muted);
        Color line = Mix(canvasColor, mutedColor, 0.38);
        Color ghostFill = Mix(White, primaryColor, 0.10);
        Color sidebarEnd = Mix(primaryDeepColor, Black, 0.18);

        return new UiThemePalette
        {
            Key = key,
            Primary = primaryColor,
            PrimaryDark = primaryDarkColor,
            PrimaryDeep = primaryDeepColor,
            Canvas = canvasColor,
            Surface = White,
            Line = line,
            Ink = inkColor,
            Muted = mutedColor,
            Danger = Danger,
            DangerDark = DangerDark,
            Select = Mix(White, primaryColor, 0.18),
            SelectInactive = Mix(White, primaryColor, 0.10),
            AltRow = Mix(White, canvasColor, 0.45),
            InputFill = Mix(White, canvasColor, 0.55),
            InputHover = Mix(primaryColor, White, 0.42),
            DisabledFill = Mix(White, mutedColor, 0.18),
            ReadOnlyFill = Mix(White, canvasColor, 0.70),
            DisabledInk = Mix(mutedColor, White, 0.35),
            SelectSelected = Mix(White, primaryColor, 0.28),
            GhostFill = ghostFill,
            GhostBorder = Mix(White, primaryColor, 0.22),
            GhostDisabledFill = Mix(White, mutedColor, 0.10),
            GhostDisabledInk = Mix(mutedColor, White, 0.40),
            ScrollThumb = Mix(primaryColor, mutedColor, 0.40),
            SecondaryFill = ghostFill,
            SecondaryBorder = Mix(White, primaryColor, 0.30),
            RowHover = Mix(White, primaryColor, 0.06),
            GridLine = Mix(White, line, 0.50),
            ButtonDisabledFill = Mix(White, mutedColor, 0.16),
            ButtonDisabledBorder = Mix(White, mutedColor, 0.28),
            Shadow = primaryDeepColor,
            ButtonStart = Mix(primaryColor, White, 0.18),
            ButtonHoverStart = Mix(primaryColor, White, 0.28),
            ButtonHoverMid = Mix(primaryColor, White, 0.08),
            ButtonHoverEnd = primaryDarkColor,
            GridHeaderStart = Mix(primaryColor, White, 0.12),
            SidebarMid = Mix(primaryDeepColor, primaryColor, 0.28),
            SidebarEnd = sidebarEnd,
            HeroMid = Mix(primaryDeepColor, primaryColor, 0.48),
            HeroEnd = Mix(primaryColor, White, 0.18),
            DangerButtonStart = DangerButtonStart,
            NavHover = Mix(primaryDeepColor, primaryColor, 0.38),
            NavActive = Mix(primaryDeepColor, primaryColor, 0.52),
            NavActiveBar = Mix(primaryColor, White, 0.48),
            NavDisabled = Mix(mutedColor, White, 0.28),
            NavSubForeground = Mix(White, primaryColor, 0.14),
            NavSub = Mix(primaryDeepColor, Black, 0.08),
            NavSubDisabled = Mix(primaryDeepColor, Black, 0.16),
            NavMuted = Mix(White, primaryColor, 0.30),
            NavSubSub = sidebarEnd,
            NavSubSubHover = Mix(primaryDeepColor, primaryColor, 0.28),
            NavSubSubDisabled = Mix(sidebarEnd, Black, 0.16),
            NavExpanderForeground = Mix(White, primaryColor, 0.16),
            NavExpanderChecked = Mix(primaryDeepColor, primaryColor, 0.42),
            NavDivider = Mix(primaryDeepColor, primaryColor, 0.58),
            NavVersion = Mix(primaryColor, White, 0.52),
            RoleChipFill = Mix(White, primaryColor, 0.12),
            RoleChipInk = primaryDarkColor
        };
    }

    private static Color C(string hex) => (Color)ColorConverter.ConvertFromString(hex)!;

    private static Color Mix(Color from, Color to, double amount)
    {
        double t = Math.Clamp(amount, 0, 1);
        return Color.FromRgb(
            (byte)Math.Round(from.R + (to.R - from.R) * t),
            (byte)Math.Round(from.G + (to.G - from.G) * t),
            (byte)Math.Round(from.B + (to.B - from.B) * t));
    }
}
