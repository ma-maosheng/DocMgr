using DocMgr.Models.Shared;
using System.Collections;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace DocMgr.Views.Shared;

/// <summary>
/// 归还工作台的两种工具栏。
/// </summary>
public enum ReturnWorkbenchWorkspaceMode
{
    /// <summary>部门资料员发起归还。</summary>
    Application,

    /// <summary>资料管理员审批、交接与办结。</summary>
    Approval
}

/// <summary>
/// 资料归还与硬盘归还共用的右侧主区域：工具栏、标题条、左侧单一清单和右侧办理区。
/// 左侧清单按待归还、正归还、已归还切换；与申请列表模板分开，因为归还要在右侧就地办理。
/// </summary>
public partial class ReturnWorkbenchWorkspaceView : UserControl
{
    /// <summary>左侧清单阶段：待归还、正归还、已归还。</summary>
    public static readonly DependencyProperty ListStageProperty = DependencyProperty.Register(
        nameof(ListStage),
        typeof(ReturnListStage),
        typeof(ReturnWorkbenchWorkspaceView),
        new FrameworkPropertyMetadata(ReturnListStage.Pending, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));

    /// <summary>发起或审批。</summary>
    public static readonly DependencyProperty WorkspaceModeProperty = DependencyProperty.Register(
        nameof(WorkspaceMode),
        typeof(ReturnWorkbenchWorkspaceMode),
        typeof(ReturnWorkbenchWorkspaceView),
        new PropertyMetadata(ReturnWorkbenchWorkspaceMode.Application));

    /// <summary>标题。</summary>
    public static readonly DependencyProperty PageTitleProperty = DependencyProperty.Register(
        nameof(PageTitle),
        typeof(string),
        typeof(ReturnWorkbenchWorkspaceView),
        new PropertyMetadata(string.Empty));

    /// <summary>标题下的一行说明。</summary>
    public static readonly DependencyProperty PageSubtitleProperty = DependencyProperty.Register(
        nameof(PageSubtitle),
        typeof(string),
        typeof(ReturnWorkbenchWorkspaceView),
        new PropertyMetadata(string.Empty));

    /// <summary>说明下方的补充提示。空则不显示。</summary>
    public static readonly DependencyProperty BannerHintProperty = DependencyProperty.Register(
        nameof(BannerHint),
        typeof(string),
        typeof(ReturnWorkbenchWorkspaceView),
        new PropertyMetadata(string.Empty));

    /// <summary>发起归还。</summary>
    public static readonly DependencyProperty StartReturnCommandProperty = DependencyProperty.Register(
        nameof(StartReturnCommand),
        typeof(ICommand),
        typeof(ReturnWorkbenchWorkspaceView));

    /// <summary>打开归还单，或审批页的查看。</summary>
    public static readonly DependencyProperty OpenCommandProperty = DependencyProperty.Register(
        nameof(OpenCommand),
        typeof(ICommand),
        typeof(ReturnWorkbenchWorkspaceView));

    /// <summary>审批页的办理。</summary>
    public static readonly DependencyProperty ProcessCommandProperty = DependencyProperty.Register(
        nameof(ProcessCommand),
        typeof(ICommand),
        typeof(ReturnWorkbenchWorkspaceView));

    /// <summary>撤回作废，或审批页的强制作废。</summary>
    public static readonly DependencyProperty WithdrawCommandProperty = DependencyProperty.Register(
        nameof(WithdrawCommand),
        typeof(ICommand),
        typeof(ReturnWorkbenchWorkspaceView));

    /// <summary>关闭右侧办理区。</summary>
    public static readonly DependencyProperty CloseEditingCommandProperty = DependencyProperty.Register(
        nameof(CloseEditingCommand),
        typeof(ICommand),
        typeof(ReturnWorkbenchWorkspaceView));

    /// <summary>是否显示「关闭办理」。</summary>
    public static readonly DependencyProperty ShowCloseEditingProperty = DependencyProperty.Register(
        nameof(ShowCloseEditing),
        typeof(bool),
        typeof(ReturnWorkbenchWorkspaceView),
        new PropertyMetadata(false));

    /// <summary>业务状态下拉项。</summary>
    public static readonly DependencyProperty StatusItemsProperty = DependencyProperty.Register(
        nameof(StatusItems),
        typeof(IEnumerable),
        typeof(ReturnWorkbenchWorkspaceView));

    /// <summary>当前业务状态。</summary>
    public static readonly DependencyProperty SelectedStatusProperty = DependencyProperty.Register(
        nameof(SelectedStatus),
        typeof(object),
        typeof(ReturnWorkbenchWorkspaceView),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));

    /// <summary>状态项的显示属性。字符串列表留空。</summary>
    public static readonly DependencyProperty StatusDisplayMemberPathProperty = DependencyProperty.Register(
        nameof(StatusDisplayMemberPath),
        typeof(string),
        typeof(ReturnWorkbenchWorkspaceView),
        new PropertyMetadata(string.Empty, OnStatusDisplayMemberPathChanged));

    /// <summary>状态筛选提示。</summary>
    public static readonly DependencyProperty StatusToolTipProperty = DependencyProperty.Register(
        nameof(StatusToolTip),
        typeof(string),
        typeof(ReturnWorkbenchWorkspaceView),
        new PropertyMetadata("可按业务状态筛选；选【全部】列出各状态申请（含未提交）"));

    /// <summary>归还年度下拉项。</summary>
    public static readonly DependencyProperty YearItemsProperty = DependencyProperty.Register(
        nameof(YearItems),
        typeof(IEnumerable),
        typeof(ReturnWorkbenchWorkspaceView));

    /// <summary>当前归还年度。</summary>
    public static readonly DependencyProperty SelectedYearProperty = DependencyProperty.Register(
        nameof(SelectedYear),
        typeof(object),
        typeof(ReturnWorkbenchWorkspaceView),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));

    /// <summary>关键词。</summary>
    public static readonly DependencyProperty KeywordProperty = DependencyProperty.Register(
        nameof(Keyword),
        typeof(string),
        typeof(ReturnWorkbenchWorkspaceView),
        new FrameworkPropertyMetadata(string.Empty, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));

    /// <summary>关键词输入框提示。</summary>
    public static readonly DependencyProperty KeywordToolTipProperty = DependencyProperty.Register(
        nameof(KeywordToolTip),
        typeof(string),
        typeof(ReturnWorkbenchWorkspaceView),
        new PropertyMetadata(string.Empty));

    /// <summary>按当前条件查询。</summary>
    public static readonly DependencyProperty SearchCommandProperty = DependencyProperty.Register(
        nameof(SearchCommand),
        typeof(ICommand),
        typeof(ReturnWorkbenchWorkspaceView));

    /// <summary>重新加载列表。</summary>
    public static readonly DependencyProperty RefreshCommandProperty = DependencyProperty.Register(
        nameof(RefreshCommand),
        typeof(ICommand),
        typeof(ReturnWorkbenchWorkspaceView));

    /// <summary>工具栏中业务状态与关键词之间的附加筛选项。</summary>
    public static readonly DependencyProperty ExtraFilterContentProperty = DependencyProperty.Register(
        nameof(ExtraFilterContent),
        typeof(object),
        typeof(ReturnWorkbenchWorkspaceView));

    /// <summary>待归还清单标题。</summary>
    public static readonly DependencyProperty CandidateTitleProperty = DependencyProperty.Register(
        nameof(CandidateTitle),
        typeof(string),
        typeof(ReturnWorkbenchWorkspaceView),
        new PropertyMetadata("待归还"));

    /// <summary>归还单列表标题。</summary>
    public static readonly DependencyProperty ReturnListTitleProperty = DependencyProperty.Register(
        nameof(ReturnListTitle),
        typeof(string),
        typeof(ReturnWorkbenchWorkspaceView),
        new PropertyMetadata("归还单"));

    /// <summary>待归还清单标题右侧的附加内容。</summary>
    public static readonly DependencyProperty CandidateHeaderContentProperty = DependencyProperty.Register(
        nameof(CandidateHeaderContent),
        typeof(object),
        typeof(ReturnWorkbenchWorkspaceView));

    /// <summary>待归还清单表格。</summary>
    public static readonly DependencyProperty CandidateListContentProperty = DependencyProperty.Register(
        nameof(CandidateListContent),
        typeof(object),
        typeof(ReturnWorkbenchWorkspaceView));

    /// <summary>归还单表格。</summary>
    public static readonly DependencyProperty ReturnListContentProperty = DependencyProperty.Register(
        nameof(ReturnListContent),
        typeof(object),
        typeof(ReturnWorkbenchWorkspaceView));

    /// <summary>右侧办理区。</summary>
    public static readonly DependencyProperty EditorContentProperty = DependencyProperty.Register(
        nameof(EditorContent),
        typeof(object),
        typeof(ReturnWorkbenchWorkspaceView));

    public ReturnWorkbenchWorkspaceView()
    {
        InitializeComponent();
        Loaded += (_, _) => ApplyStatusDisplayMemberPath();
    }

    /// <summary>左侧清单阶段。</summary>
    public ReturnListStage ListStage
    {
        get => (ReturnListStage)GetValue(ListStageProperty);
        set => SetValue(ListStageProperty, value);
    }

    /// <summary>发起或审批。</summary>
    public ReturnWorkbenchWorkspaceMode WorkspaceMode
    {
        get => (ReturnWorkbenchWorkspaceMode)GetValue(WorkspaceModeProperty);
        set => SetValue(WorkspaceModeProperty, value);
    }

    /// <summary>标题。</summary>
    public string PageTitle
    {
        get => (string)GetValue(PageTitleProperty);
        set => SetValue(PageTitleProperty, value);
    }

    /// <summary>标题下的一行说明。</summary>
    public string PageSubtitle
    {
        get => (string)GetValue(PageSubtitleProperty);
        set => SetValue(PageSubtitleProperty, value);
    }

    /// <summary>说明下方的补充提示。</summary>
    public string BannerHint
    {
        get => (string)GetValue(BannerHintProperty);
        set => SetValue(BannerHintProperty, value);
    }

    /// <summary>发起归还。</summary>
    public ICommand? StartReturnCommand
    {
        get => (ICommand?)GetValue(StartReturnCommandProperty);
        set => SetValue(StartReturnCommandProperty, value);
    }

    /// <summary>打开或查看。</summary>
    public ICommand? OpenCommand
    {
        get => (ICommand?)GetValue(OpenCommandProperty);
        set => SetValue(OpenCommandProperty, value);
    }

    /// <summary>办理。</summary>
    public ICommand? ProcessCommand
    {
        get => (ICommand?)GetValue(ProcessCommandProperty);
        set => SetValue(ProcessCommandProperty, value);
    }

    /// <summary>撤回作废或强制作废。</summary>
    public ICommand? WithdrawCommand
    {
        get => (ICommand?)GetValue(WithdrawCommandProperty);
        set => SetValue(WithdrawCommandProperty, value);
    }

    /// <summary>关闭办理。</summary>
    public ICommand? CloseEditingCommand
    {
        get => (ICommand?)GetValue(CloseEditingCommandProperty);
        set => SetValue(CloseEditingCommandProperty, value);
    }

    /// <summary>是否显示「关闭办理」。</summary>
    public bool ShowCloseEditing
    {
        get => (bool)GetValue(ShowCloseEditingProperty);
        set => SetValue(ShowCloseEditingProperty, value);
    }

    /// <summary>业务状态下拉项。</summary>
    public IEnumerable? StatusItems
    {
        get => (IEnumerable?)GetValue(StatusItemsProperty);
        set => SetValue(StatusItemsProperty, value);
    }

    /// <summary>当前业务状态。</summary>
    public object? SelectedStatus
    {
        get => GetValue(SelectedStatusProperty);
        set => SetValue(SelectedStatusProperty, value);
    }

    /// <summary>状态项的显示属性。</summary>
    public string StatusDisplayMemberPath
    {
        get => (string)GetValue(StatusDisplayMemberPathProperty);
        set => SetValue(StatusDisplayMemberPathProperty, value);
    }

    /// <summary>状态筛选提示。</summary>
    public string StatusToolTip
    {
        get => (string)GetValue(StatusToolTipProperty);
        set => SetValue(StatusToolTipProperty, value);
    }

    /// <summary>归还年度下拉项。</summary>
    public IEnumerable? YearItems
    {
        get => (IEnumerable?)GetValue(YearItemsProperty);
        set => SetValue(YearItemsProperty, value);
    }

    /// <summary>当前归还年度。</summary>
    public object? SelectedYear
    {
        get => GetValue(SelectedYearProperty);
        set => SetValue(SelectedYearProperty, value);
    }

    /// <summary>关键词。</summary>
    public string Keyword
    {
        get => (string)GetValue(KeywordProperty);
        set => SetValue(KeywordProperty, value);
    }

    /// <summary>关键词输入框提示。</summary>
    public string KeywordToolTip
    {
        get => (string)GetValue(KeywordToolTipProperty);
        set => SetValue(KeywordToolTipProperty, value);
    }

    /// <summary>查询。</summary>
    public ICommand? SearchCommand
    {
        get => (ICommand?)GetValue(SearchCommandProperty);
        set => SetValue(SearchCommandProperty, value);
    }

    /// <summary>刷新。</summary>
    public ICommand? RefreshCommand
    {
        get => (ICommand?)GetValue(RefreshCommandProperty);
        set => SetValue(RefreshCommandProperty, value);
    }

    /// <summary>附加筛选项。</summary>
    public object? ExtraFilterContent
    {
        get => GetValue(ExtraFilterContentProperty);
        set => SetValue(ExtraFilterContentProperty, value);
    }

    /// <summary>待归还清单标题。</summary>
    public string CandidateTitle
    {
        get => (string)GetValue(CandidateTitleProperty);
        set => SetValue(CandidateTitleProperty, value);
    }

    /// <summary>归还单列表标题。</summary>
    public string ReturnListTitle
    {
        get => (string)GetValue(ReturnListTitleProperty);
        set => SetValue(ReturnListTitleProperty, value);
    }

    /// <summary>待归还清单标题右侧的附加内容。</summary>
    public object? CandidateHeaderContent
    {
        get => GetValue(CandidateHeaderContentProperty);
        set => SetValue(CandidateHeaderContentProperty, value);
    }

    /// <summary>待归还清单表格。</summary>
    public object? CandidateListContent
    {
        get => GetValue(CandidateListContentProperty);
        set => SetValue(CandidateListContentProperty, value);
    }

    /// <summary>归还单表格。</summary>
    public object? ReturnListContent
    {
        get => GetValue(ReturnListContentProperty);
        set => SetValue(ReturnListContentProperty, value);
    }

    /// <summary>右侧办理区。</summary>
    public object? EditorContent
    {
        get => GetValue(EditorContentProperty);
        set => SetValue(EditorContentProperty, value);
    }

    private static void OnStatusDisplayMemberPathChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is ReturnWorkbenchWorkspaceView view)
        {
            view.ApplyStatusDisplayMemberPath();
        }
    }

    private void ApplyStatusDisplayMemberPath()
    {
        if (StatusFilterCombo == null)
        {
            return;
        }

        StatusFilterCombo.DisplayMemberPath = StatusDisplayMemberPath ?? string.Empty;
    }
}
