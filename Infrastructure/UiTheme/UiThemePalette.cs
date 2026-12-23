using System.Windows.Media;

namespace DocMgr.Infrastructure.UiTheme;

/// <summary>
/// 一套界面色系的具体色值。
/// </summary>
internal sealed class UiThemePalette
{
    public required string Key { get; init; }

    public required Color Primary { get; init; }
    public required Color PrimaryDark { get; init; }
    public required Color PrimaryDeep { get; init; }
    public required Color Canvas { get; init; }
    public required Color Surface { get; init; }
    public required Color Line { get; init; }
    public required Color Ink { get; init; }
    public required Color Muted { get; init; }
    public required Color Danger { get; init; }
    public required Color DangerDark { get; init; }
    public required Color Select { get; init; }
    public required Color SelectInactive { get; init; }
    public required Color AltRow { get; init; }
    public required Color InputFill { get; init; }
    public required Color InputHover { get; init; }
    public required Color DisabledFill { get; init; }
    public required Color ReadOnlyFill { get; init; }
    public required Color DisabledInk { get; init; }
    public required Color SelectSelected { get; init; }
    public required Color GhostFill { get; init; }
    public required Color GhostBorder { get; init; }
    public required Color GhostDisabledFill { get; init; }
    public required Color GhostDisabledInk { get; init; }
    public required Color ScrollThumb { get; init; }
    public required Color SecondaryFill { get; init; }
    public required Color SecondaryBorder { get; init; }
    public required Color RowHover { get; init; }
    public required Color GridLine { get; init; }
    public required Color ButtonDisabledFill { get; init; }
    public required Color ButtonDisabledBorder { get; init; }
    public required Color Shadow { get; init; }
    public required Color ButtonStart { get; init; }
    public required Color ButtonHoverStart { get; init; }
    public required Color ButtonHoverMid { get; init; }
    public required Color ButtonHoverEnd { get; init; }
    public required Color GridHeaderStart { get; init; }
    public required Color SidebarMid { get; init; }
    public required Color SidebarEnd { get; init; }
    public required Color HeroMid { get; init; }
    public required Color HeroEnd { get; init; }
    public required Color DangerButtonStart { get; init; }
    public required Color NavHover { get; init; }
    public required Color NavActive { get; init; }
    public required Color NavActiveBar { get; init; }
    public required Color NavDisabled { get; init; }
    public required Color NavSubForeground { get; init; }
    public required Color NavSub { get; init; }
    public required Color NavSubDisabled { get; init; }
    public required Color NavMuted { get; init; }
    public required Color NavSubSub { get; init; }
    public required Color NavSubSubHover { get; init; }
    public required Color NavSubSubDisabled { get; init; }
    public required Color NavExpanderForeground { get; init; }
    public required Color NavExpanderChecked { get; init; }
    public required Color NavDivider { get; init; }
    public required Color NavVersion { get; init; }
    public required Color RoleChipFill { get; init; }
    public required Color RoleChipInk { get; init; }
}
