using System.Windows.Media;
using DocMgr.Models.Shared;

namespace DocMgr.Infrastructure.UiTheme;

/// <summary>
/// 内置界面色系色板。
/// </summary>
internal static class UiThemePaletteCatalog
{
    public static UiThemePalette Resolve(string? themeKey)
    {
        return UiThemeCatalog.Normalize(themeKey) switch
        {
            UiThemeKeys.InkBlue => InkBlue,
            UiThemeKeys.PineGreen => PineGreen,
            UiThemeKeys.WarmUmber => WarmUmber,
            UiThemeKeys.SlateGray => SlateGray,
            UiThemeKeys.StoneGray => StoneGray,
            UiThemeKeys.Graphite => Graphite,
            UiThemeKeys.CoolGray => CoolGray,
            UiThemeKeys.WarmGray => WarmGray,
            UiThemeKeys.SteelGray => SteelGray,
            UiThemeKeys.FogGray => FogGray,
            UiThemeKeys.SandGray => SandGray,
            UiThemeKeys.OliveGray => OliveGray,
            UiThemeKeys.Taupe => Taupe,
            UiThemeKeys.SurveyTeal => SurveyTeal,
            _ => FogGray
        };
    }

    private static Color C(string hex) => (Color)ColorConverter.ConvertFromString(hex)!;

    private static readonly UiThemePalette SurveyTeal = new()
    {
        Key = UiThemeKeys.SurveyTeal,
        Primary = C("#397E7A"),
        PrimaryDark = C("#2F6B67"),
        PrimaryDeep = C("#173E3B"),
        Canvas = C("#F1F5F4"),
        Surface = C("#FFFFFF"),
        Line = C("#D5E0DE"),
        Ink = C("#1F3533"),
        Muted = C("#5F7370"),
        Danger = C("#A85A5A"),
        DangerDark = C("#8F4A4A"),
        Select = C("#D7EBE8"),
        SelectInactive = C("#E7F2F0"),
        AltRow = C("#F4F8F7"),
        InputFill = C("#F7FBFA"),
        InputHover = C("#8BB8B4"),
        DisabledFill = C("#E8EEED"),
        ReadOnlyFill = C("#F3F6F5"),
        DisabledInk = C("#8A9A98"),
        SelectSelected = C("#C5E0DC"),
        GhostFill = C("#E8F3F2"),
        GhostBorder = C("#C5D9D6"),
        GhostDisabledFill = C("#EEF2F1"),
        GhostDisabledInk = C("#9AA8A6"),
        ScrollThumb = C("#8AA8A4"),
        SecondaryFill = C("#E8F3F2"),
        SecondaryBorder = C("#B7CEC9"),
        RowHover = C("#EEF6F5"),
        GridLine = C("#E4EEEC"),
        ButtonDisabledFill = C("#E4ECEB"),
        ButtonDisabledBorder = C("#C9D6D4"),
        Shadow = C("#1F4F4C"),
        ButtonStart = C("#4A9A94"),
        ButtonHoverStart = C("#56A8A1"),
        ButtonHoverMid = C("#3F8A85"),
        ButtonHoverEnd = C("#336F6A"),
        GridHeaderStart = C("#458A86"),
        SidebarMid = C("#1C4A47"),
        SidebarEnd = C("#143532"),
        HeroMid = C("#2A6561"),
        HeroEnd = C("#4A9A94"),
        DangerButtonStart = C("#B56A6A"),
        NavHover = C("#245E5A"),
        NavActive = C("#2A6561"),
        NavActiveBar = C("#7DCCC4"),
        NavDisabled = C("#9AA8B0"),
        NavSubForeground = C("#CFD8DC"),
        NavSub = C("#1A4441"),
        NavSubDisabled = C("#163834"),
        NavMuted = C("#C5DDDA"),
        NavSubSub = C("#143532"),
        NavSubSubHover = C("#1E4C48"),
        NavSubSubDisabled = C("#102C2A"),
        NavExpanderForeground = C("#D0D8DC"),
        NavExpanderChecked = C("#1F524E"),
        NavDivider = C("#3D6E6A"),
        NavVersion = C("#9EC9C5"),
        RoleChipFill = C("#E0F2F1"),
        RoleChipInk = C("#215E5A")
    };

    private static readonly UiThemePalette InkBlue = new()
    {
        Key = UiThemeKeys.InkBlue,
        Primary = C("#2C5F8A"),
        PrimaryDark = C("#234C6E"),
        PrimaryDeep = C("#152C42"),
        Canvas = C("#F2F5F8"),
        Surface = C("#FFFFFF"),
        Line = C("#D3DCE6"),
        Ink = C("#1C2834"),
        Muted = C("#5A6A7A"),
        Danger = C("#A85A5A"),
        DangerDark = C("#8F4A4A"),
        Select = C("#D5E3F0"),
        SelectInactive = C("#E6EEF5"),
        AltRow = C("#F3F6F9"),
        InputFill = C("#F6F9FB"),
        InputHover = C("#8AADC8"),
        DisabledFill = C("#E6ECF1"),
        ReadOnlyFill = C("#F1F4F7"),
        DisabledInk = C("#8A96A2"),
        SelectSelected = C("#C3D6E8"),
        GhostFill = C("#E7EEF5"),
        GhostBorder = C("#C3D0DC"),
        GhostDisabledFill = C("#EEF1F4"),
        GhostDisabledInk = C("#9AA4AE"),
        ScrollThumb = C("#8AA0B4"),
        SecondaryFill = C("#E7EEF5"),
        SecondaryBorder = C("#B7C6D4"),
        RowHover = C("#EEF3F8"),
        GridLine = C("#E2E8EF"),
        ButtonDisabledFill = C("#E4EAEF"),
        ButtonDisabledBorder = C("#C9D3DC"),
        Shadow = C("#1A3A56"),
        ButtonStart = C("#3D78A8"),
        ButtonHoverStart = C("#4A86B6"),
        ButtonHoverMid = C("#3370A0"),
        ButtonHoverEnd = C("#27557A"),
        GridHeaderStart = C("#3A6F9A"),
        SidebarMid = C("#1A3A56"),
        SidebarEnd = C("#12283C"),
        HeroMid = C("#24557A"),
        HeroEnd = C("#3D78A8"),
        DangerButtonStart = C("#B56A6A"),
        NavHover = C("#1E4464"),
        NavActive = C("#24557A"),
        NavActiveBar = C("#8BB8D8"),
        NavDisabled = C("#9AA8B0"),
        NavSubForeground = C("#D0D8E0"),
        NavSub = C("#17344C"),
        NavSubDisabled = C("#122A3C"),
        NavMuted = C("#C5D4E0"),
        NavSubSub = C("#12283C"),
        NavSubSubHover = C("#1A3C58"),
        NavSubSubDisabled = C("#0E2030"),
        NavExpanderForeground = C("#D0D8E0"),
        NavExpanderChecked = C("#1C3E5A"),
        NavDivider = C("#3D5F7A"),
        NavVersion = C("#9BB4C8"),
        RoleChipFill = C("#E3EDF5"),
        RoleChipInk = C("#234C6E")
    };

    private static readonly UiThemePalette PineGreen = new()
    {
        Key = UiThemeKeys.PineGreen,
        Primary = C("#3A6B4E"),
        PrimaryDark = C("#2E553E"),
        PrimaryDeep = C("#1A3324"),
        Canvas = C("#F3F6F3"),
        Surface = C("#FFFFFF"),
        Line = C("#D4DFD6"),
        Ink = C("#1E2F24"),
        Muted = C("#5C7164"),
        Danger = C("#A85A5A"),
        DangerDark = C("#8F4A4A"),
        Select = C("#D6E8DC"),
        SelectInactive = C("#E6F1EA"),
        AltRow = C("#F4F8F5"),
        InputFill = C("#F6FAF7"),
        InputHover = C("#8BB39A"),
        DisabledFill = C("#E7EEE9"),
        ReadOnlyFill = C("#F2F6F3"),
        DisabledInk = C("#8A9A90"),
        SelectSelected = C("#C4DCCB"),
        GhostFill = C("#E7F1EA"),
        GhostBorder = C("#C5D6CB"),
        GhostDisabledFill = C("#EEF2EF"),
        GhostDisabledInk = C("#9AA8A0"),
        ScrollThumb = C("#8AA494"),
        SecondaryFill = C("#E7F1EA"),
        SecondaryBorder = C("#B7C9BC"),
        RowHover = C("#EEF5F0"),
        GridLine = C("#E3EBE5"),
        ButtonDisabledFill = C("#E4EBE6"),
        ButtonDisabledBorder = C("#C9D4CC"),
        Shadow = C("#1E4030"),
        ButtonStart = C("#4C8564"),
        ButtonHoverStart = C("#589472"),
        ButtonHoverMid = C("#41785A"),
        ButtonHoverEnd = C("#345F46"),
        GridHeaderStart = C("#467A5A"),
        SidebarMid = C("#214332"),
        SidebarEnd = C("#163024"),
        HeroMid = C("#2F5A42"),
        HeroEnd = C("#4C8564"),
        DangerButtonStart = C("#B56A6A"),
        NavHover = C("#27543C"),
        NavActive = C("#2F5A42"),
        NavActiveBar = C("#8FCBAA"),
        NavDisabled = C("#9AA8B0"),
        NavSubForeground = C("#D0DCD4"),
        NavSub = C("#1C3A2A"),
        NavSubDisabled = C("#163024"),
        NavMuted = C("#C5DDD0"),
        NavSubSub = C("#163024"),
        NavSubSubHover = C("#214332"),
        NavSubSubDisabled = C("#10241A"),
        NavExpanderForeground = C("#D0DCD4"),
        NavExpanderChecked = C("#234A34"),
        NavDivider = C("#3F6B52"),
        NavVersion = C("#9EC9B0"),
        RoleChipFill = C("#E3F0E8"),
        RoleChipInk = C("#2E553E")
    };

    private static readonly UiThemePalette WarmUmber = new()
    {
        Key = UiThemeKeys.WarmUmber,
        Primary = C("#8B5E3C"),
        PrimaryDark = C("#704A30"),
        PrimaryDeep = C("#3E2A1C"),
        Canvas = C("#F7F4F0"),
        Surface = C("#FFFFFF"),
        Line = C("#E2D8CE"),
        Ink = C("#33261C"),
        Muted = C("#75685C"),
        Danger = C("#A85A5A"),
        DangerDark = C("#8F4A4A"),
        Select = C("#EDE0D4"),
        SelectInactive = C("#F4EBE3"),
        AltRow = C("#F8F4EF"),
        InputFill = C("#FBF8F5"),
        InputHover = C("#C4A48A"),
        DisabledFill = C("#EEE8E2"),
        ReadOnlyFill = C("#F5F1EC"),
        DisabledInk = C("#9A8E84"),
        SelectSelected = C("#E2D0C0"),
        GhostFill = C("#F3EBE3"),
        GhostBorder = C("#D9CBBE"),
        GhostDisabledFill = C("#F2EEEA"),
        GhostDisabledInk = C("#A89C92"),
        ScrollThumb = C("#B09A88"),
        SecondaryFill = C("#F3EBE3"),
        SecondaryBorder = C("#D0C0B2"),
        RowHover = C("#F6F0EA"),
        GridLine = C("#EBE3DB"),
        ButtonDisabledFill = C("#EBE4DD"),
        ButtonDisabledBorder = C("#D4C8BC"),
        Shadow = C("#4A3424"),
        ButtonStart = C("#A5724C"),
        ButtonHoverStart = C("#B48058"),
        ButtonHoverMid = C("#966644"),
        ButtonHoverEnd = C("#7A5236"),
        GridHeaderStart = C("#9A6A46"),
        SidebarMid = C("#4A3426"),
        SidebarEnd = C("#342418"),
        HeroMid = C("#6A4A34"),
        HeroEnd = C("#A5724C"),
        DangerButtonStart = C("#B56A6A"),
        NavHover = C("#5A3E2C"),
        NavActive = C("#6A4A34"),
        NavActiveBar = C("#D4B496"),
        NavDisabled = C("#B0A49A"),
        NavSubForeground = C("#E0D6CC"),
        NavSub = C("#463226"),
        NavSubDisabled = C("#38281E"),
        NavMuted = C("#E0D2C4"),
        NavSubSub = C("#342418"),
        NavSubSubHover = C("#4A3426"),
        NavSubSubDisabled = C("#281C14"),
        NavExpanderForeground = C("#E0D6CC"),
        NavExpanderChecked = C("#523828"),
        NavDivider = C("#7A5A44"),
        NavVersion = C("#CDB8A4"),
        RoleChipFill = C("#F3EBE3"),
        RoleChipInk = C("#704A30")
    };

    private static readonly UiThemePalette SlateGray = UiThemePaletteFactory.Create(
        UiThemeKeys.SlateGray, "#4F6B6A", "#3F5655", "#243332", "#F3F5F5", "#24302F", "#667372");

    private static readonly UiThemePalette StoneGray = UiThemePaletteFactory.Create(
        UiThemeKeys.StoneGray, "#5C6560", "#4A524E", "#2A302D", "#F4F5F4", "#2A302D", "#6B736E");

    private static readonly UiThemePalette Graphite = UiThemePaletteFactory.Create(
        UiThemeKeys.Graphite, "#4A5560", "#3B444E", "#1F262C", "#F4F5F6", "#22282E", "#66707A");

    private static readonly UiThemePalette CoolGray = UiThemePaletteFactory.Create(
        UiThemeKeys.CoolGray, "#5A6874", "#48545E", "#273038", "#F4F6F7", "#243038", "#6A7680");

    private static readonly UiThemePalette WarmGray = UiThemePaletteFactory.Create(
        UiThemeKeys.WarmGray, "#6B645C", "#564F49", "#322E2A", "#F6F5F3", "#322E2A", "#756E66");

    private static readonly UiThemePalette SteelGray = UiThemePaletteFactory.Create(
        UiThemeKeys.SteelGray, "#4E6270", "#3E4E5A", "#243038", "#F3F5F6", "#243038", "#667480");

    private static readonly UiThemePalette FogGray = UiThemePaletteFactory.Create(
        UiThemeKeys.FogGray, "#6A7380", "#555D68", "#2E343C", "#F5F6F7", "#2C3238", "#747C86");

    private static readonly UiThemePalette SandGray = UiThemePaletteFactory.Create(
        UiThemeKeys.SandGray, "#7A7064", "#62594F", "#38322C", "#F7F5F2", "#38322C", "#7A7268");

    private static readonly UiThemePalette OliveGray = UiThemePaletteFactory.Create(
        UiThemeKeys.OliveGray, "#5E6754", "#4B5344", "#2A3026", "#F4F5F2", "#2A3026", "#6C7464");

    private static readonly UiThemePalette Taupe = UiThemePaletteFactory.Create(
        UiThemeKeys.Taupe, "#6E6258", "#584E46", "#342E28", "#F6F4F2", "#342E28", "#766C64");
}
