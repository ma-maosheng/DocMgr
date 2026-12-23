using System.Collections;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Threading;

namespace DocMgr.Views.Shared;

/// <summary>
/// 申请列表主区域的两种工具栏。
/// </summary>
public enum ApplicationListWorkspaceMode
{
    /// <summary>部门资料员发起：新增、打开、撤回作废。</summary>
    Application,

    /// <summary>资料管理员审批：查看、办理、强制作废。</summary>
    Approval
}

/// <summary>
/// 发起列表与审批列表共用的右侧主区域：工具栏、标题条、列表区。
/// 表格列由各页作为内容填入。
/// </summary>
[ContentProperty(nameof(ListContent))]
public partial class ApplicationListWorkspaceView : UserControl
{
    /// <summary>发起或审批。</summary>
    public static readonly DependencyProperty WorkspaceModeProperty = DependencyProperty.Register(
        nameof(WorkspaceMode),
        typeof(ApplicationListWorkspaceMode),
        typeof(ApplicationListWorkspaceView),
        new PropertyMetadata(ApplicationListWorkspaceMode.Application));

    /// <summary>标题。</summary>
    public static readonly DependencyProperty PageTitleProperty = DependencyProperty.Register(
        nameof(PageTitle),
        typeof(string),
        typeof(ApplicationListWorkspaceView),
        new PropertyMetadata(string.Empty));

    /// <summary>标题下的一行说明。</summary>
    public static readonly DependencyProperty PageSubtitleProperty = DependencyProperty.Register(
        nameof(PageSubtitle),
        typeof(string),
        typeof(ApplicationListWorkspaceView),
        new PropertyMetadata(string.Empty));

    /// <summary>说明下方的补充提示。空则不显示。</summary>
    public static readonly DependencyProperty BannerHintProperty = DependencyProperty.Register(
        nameof(BannerHint),
        typeof(string),
        typeof(ApplicationListWorkspaceView),
        new PropertyMetadata(string.Empty));

    /// <summary>新增。</summary>
    public static readonly DependencyProperty AddCommandProperty = DependencyProperty.Register(
        nameof(AddCommand),
        typeof(ICommand),
        typeof(ApplicationListWorkspaceView));

    /// <summary>打开申请，或审批页的查看。</summary>
    public static readonly DependencyProperty OpenCommandProperty = DependencyProperty.Register(
        nameof(OpenCommand),
        typeof(ICommand),
        typeof(ApplicationListWorkspaceView));

    /// <summary>撤回作废，或审批页的强制作废。</summary>
    public static readonly DependencyProperty WithdrawCommandProperty = DependencyProperty.Register(
        nameof(WithdrawCommand),
        typeof(ICommand),
        typeof(ApplicationListWorkspaceView));

    /// <summary>审批页的办理。</summary>
    public static readonly DependencyProperty ProcessCommandProperty = DependencyProperty.Register(
        nameof(ProcessCommand),
        typeof(ICommand),
        typeof(ApplicationListWorkspaceView));

    /// <summary>借出审批内嵌办理区的关闭。</summary>
    public static readonly DependencyProperty CloseEditingCommandProperty = DependencyProperty.Register(
        nameof(CloseEditingCommand),
        typeof(ICommand),
        typeof(ApplicationListWorkspaceView));

    /// <summary>是否显示「关闭办理」。</summary>
    public static readonly DependencyProperty ShowCloseEditingProperty = DependencyProperty.Register(
        nameof(ShowCloseEditing),
        typeof(bool),
        typeof(ApplicationListWorkspaceView),
        new PropertyMetadata(false));

    /// <summary>业务状态下拉项。</summary>
    public static readonly DependencyProperty StatusItemsProperty = DependencyProperty.Register(
        nameof(StatusItems),
        typeof(IEnumerable),
        typeof(ApplicationListWorkspaceView),
        new PropertyMetadata(null, OnStatusItemsChanged));

    /// <summary>当前业务状态。</summary>
    public static readonly DependencyProperty SelectedStatusProperty = DependencyProperty.Register(
        nameof(SelectedStatus),
        typeof(object),
        typeof(ApplicationListWorkspaceView),
        new FrameworkPropertyMetadata(
            null,
            FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
            OnSelectedStatusChanged));

    /// <summary>状态项的显示属性。字符串列表留空。</summary>
    public static readonly DependencyProperty StatusDisplayMemberPathProperty = DependencyProperty.Register(
        nameof(StatusDisplayMemberPath),
        typeof(string),
        typeof(ApplicationListWorkspaceView),
        new PropertyMetadata(string.Empty, OnStatusDisplayMemberPathChanged));

    /// <summary>状态筛选提示。</summary>
    public static readonly DependencyProperty StatusToolTipProperty = DependencyProperty.Register(
        nameof(StatusToolTip),
        typeof(string),
        typeof(ApplicationListWorkspaceView),
        new PropertyMetadata("可按业务状态筛选；选【全部】列出各状态申请（含未提交）"));

    /// <summary>申请年度下拉项。</summary>
    public static readonly DependencyProperty YearItemsProperty = DependencyProperty.Register(
        nameof(YearItems),
        typeof(IEnumerable),
        typeof(ApplicationListWorkspaceView));

    /// <summary>当前申请年度。</summary>
    public static readonly DependencyProperty SelectedYearProperty = DependencyProperty.Register(
        nameof(SelectedYear),
        typeof(object),
        typeof(ApplicationListWorkspaceView),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));

    /// <summary>关键词。</summary>
    public static readonly DependencyProperty KeywordProperty = DependencyProperty.Register(
        nameof(Keyword),
        typeof(string),
        typeof(ApplicationListWorkspaceView),
        new FrameworkPropertyMetadata(string.Empty, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));

    /// <summary>关键词输入框提示。</summary>
    public static readonly DependencyProperty KeywordToolTipProperty = DependencyProperty.Register(
        nameof(KeywordToolTip),
        typeof(string),
        typeof(ApplicationListWorkspaceView),
        new PropertyMetadata(string.Empty));

    /// <summary>按当前条件查询。</summary>
    public static readonly DependencyProperty SearchCommandProperty = DependencyProperty.Register(
        nameof(SearchCommand),
        typeof(ICommand),
        typeof(ApplicationListWorkspaceView));

    /// <summary>重新加载列表。</summary>
    public static readonly DependencyProperty RefreshCommandProperty = DependencyProperty.Register(
        nameof(RefreshCommand),
        typeof(ICommand),
        typeof(ApplicationListWorkspaceView));

    /// <summary>是否启用申请人多选。办理页未启用时仍保留空位；申请页仅资料管理员启用。</summary>
    public static readonly DependencyProperty ShowApplicantFilterProperty = DependencyProperty.Register(
        nameof(ShowApplicantFilter),
        typeof(bool),
        typeof(ApplicationListWorkspaceView),
        new PropertyMetadata(false));

    /// <summary>申请人选项。</summary>
    public static readonly DependencyProperty ApplicantOptionsProperty = DependencyProperty.Register(
        nameof(ApplicantOptions),
        typeof(IEnumerable),
        typeof(ApplicationListWorkspaceView));

    /// <summary>已选申请人摘要。</summary>
    public static readonly DependencyProperty SelectedApplicantSummaryProperty = DependencyProperty.Register(
        nameof(SelectedApplicantSummary),
        typeof(string),
        typeof(ApplicationListWorkspaceView),
        new PropertyMetadata("全部"));

    /// <summary>申请人弹出层是否打开。</summary>
    public static readonly DependencyProperty IsApplicantPopupOpenProperty = DependencyProperty.Register(
        nameof(IsApplicantPopupOpen),
        typeof(bool),
        typeof(ApplicationListWorkspaceView),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));

    /// <summary>是否勾选全部申请人。</summary>
    public static readonly DependencyProperty IsAllApplicantsSelectedProperty = DependencyProperty.Register(
        nameof(IsAllApplicantsSelected),
        typeof(bool),
        typeof(ApplicationListWorkspaceView),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));

    /// <summary>列表区内容，通常是表格或借出审批的左右分栏。</summary>
    public static readonly DependencyProperty ListContentProperty = DependencyProperty.Register(
        nameof(ListContent),
        typeof(object),
        typeof(ApplicationListWorkspaceView));

    /// <summary>列表区内边距。借出审批分栏页用 0。</summary>
    public static readonly DependencyProperty ListPaddingProperty = DependencyProperty.Register(
        nameof(ListPadding),
        typeof(Thickness),
        typeof(ApplicationListWorkspaceView),
        new PropertyMetadata(new Thickness(10)));

    private bool _syncingStatusSelection;

    public ApplicationListWorkspaceView()
    {
        InitializeComponent();
        Loaded += OnWorkspaceLoaded;
        StatusFilterCombo.SelectionChanged += StatusFilterCombo_SelectionChanged;
    }

    /// <summary>发起或审批。</summary>
    public ApplicationListWorkspaceMode WorkspaceMode
    {
        get => (ApplicationListWorkspaceMode)GetValue(WorkspaceModeProperty);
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

    /// <summary>新增。</summary>
    public ICommand? AddCommand
    {
        get => (ICommand?)GetValue(AddCommandProperty);
        set => SetValue(AddCommandProperty, value);
    }

    /// <summary>打开或查看。</summary>
    public ICommand? OpenCommand
    {
        get => (ICommand?)GetValue(OpenCommandProperty);
        set => SetValue(OpenCommandProperty, value);
    }

    /// <summary>撤回作废或强制作废。</summary>
    public ICommand? WithdrawCommand
    {
        get => (ICommand?)GetValue(WithdrawCommandProperty);
        set => SetValue(WithdrawCommandProperty, value);
    }

    /// <summary>办理。</summary>
    public ICommand? ProcessCommand
    {
        get => (ICommand?)GetValue(ProcessCommandProperty);
        set => SetValue(ProcessCommandProperty, value);
    }

    /// <summary>关闭内嵌办理区。</summary>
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

    /// <summary>申请年度下拉项。</summary>
    public IEnumerable? YearItems
    {
        get => (IEnumerable?)GetValue(YearItemsProperty);
        set => SetValue(YearItemsProperty, value);
    }

    /// <summary>当前申请年度。</summary>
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

    /// <summary>是否启用申请人多选。</summary>
    public bool ShowApplicantFilter
    {
        get => (bool)GetValue(ShowApplicantFilterProperty);
        set => SetValue(ShowApplicantFilterProperty, value);
    }

    /// <summary>申请人选项。</summary>
    public IEnumerable? ApplicantOptions
    {
        get => (IEnumerable?)GetValue(ApplicantOptionsProperty);
        set => SetValue(ApplicantOptionsProperty, value);
    }

    /// <summary>已选申请人摘要。</summary>
    public string SelectedApplicantSummary
    {
        get => (string)GetValue(SelectedApplicantSummaryProperty);
        set => SetValue(SelectedApplicantSummaryProperty, value);
    }

    /// <summary>申请人弹出层是否打开。</summary>
    public bool IsApplicantPopupOpen
    {
        get => (bool)GetValue(IsApplicantPopupOpenProperty);
        set => SetValue(IsApplicantPopupOpenProperty, value);
    }

    /// <summary>是否勾选全部申请人。</summary>
    public bool IsAllApplicantsSelected
    {
        get => (bool)GetValue(IsAllApplicantsSelectedProperty);
        set => SetValue(IsAllApplicantsSelectedProperty, value);
    }

    /// <summary>列表区内容。</summary>
    public object? ListContent
    {
        get => GetValue(ListContentProperty);
        set => SetValue(ListContentProperty, value);
    }

    /// <summary>列表区内边距。</summary>
    public Thickness ListPadding
    {
        get => (Thickness)GetValue(ListPaddingProperty);
        set => SetValue(ListPaddingProperty, value);
    }

    private static void OnStatusDisplayMemberPathChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is ApplicationListWorkspaceView view)
        {
            view.ApplyStatusDisplayMemberPath();
        }
    }

    private static void OnStatusItemsChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is ApplicationListWorkspaceView view)
        {
            view.RestoreStatusSelection();
        }
    }

    private static void OnSelectedStatusChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is ApplicationListWorkspaceView view)
        {
            view.RestoreStatusSelection();
        }
    }

    private void OnWorkspaceLoaded(object sender, RoutedEventArgs e)
    {
        ApplyStatusDisplayMemberPath();
        RestoreStatusSelection();
        Dispatcher.BeginInvoke(RestoreStatusSelection, DispatcherPriority.Loaded);
        Dispatcher.BeginInvoke(RestoreStatusSelection, DispatcherPriority.Background);
    }

    private void StatusFilterCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingStatusSelection)
        {
            return;
        }

        if (StatusFilterCombo.SelectedItem == null)
        {
            RestoreStatusSelection();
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

    /// <summary>
    /// Frame 导航会把对象型状态项的选中值清掉。列表仍按未筛选显示时，把下拉恢复为当前项或首项【全部】。
    /// </summary>
    private void RestoreStatusSelection()
    {
        if (StatusFilterCombo == null || _syncingStatusSelection)
        {
            return;
        }

        object? desired = SelectedStatus;
        if (desired != null)
        {
            desired = FindStatusItem(desired) ?? desired;
        }
        else if (StatusFilterCombo.Items.Count > 0)
        {
            desired = StatusFilterCombo.Items[0];
        }

        if (desired == null)
        {
            return;
        }

        if (Equals(StatusFilterCombo.SelectedItem, desired) && Equals(SelectedStatus, desired))
        {
            return;
        }

        _syncingStatusSelection = true;
        try
        {
            object matched = FindStatusItem(desired) ?? desired;
            if (!Equals(StatusFilterCombo.SelectedItem, matched))
            {
                StatusFilterCombo.SelectedItem = matched;
            }

            if (StatusFilterCombo.SelectedItem != null && !Equals(SelectedStatus, StatusFilterCombo.SelectedItem))
            {
                SelectedStatus = StatusFilterCombo.SelectedItem;
            }
        }
        finally
        {
            _syncingStatusSelection = false;
        }
    }

    private object? FindStatusItem(object desired)
    {
        foreach (object item in StatusFilterCombo.Items)
        {
            if (Equals(item, desired) || ReferenceEquals(item, desired))
            {
                return item;
            }
        }

        string? desiredLabel = ReadStatusLabel(desired);
        if (string.IsNullOrWhiteSpace(desiredLabel))
        {
            return null;
        }

        foreach (object item in StatusFilterCombo.Items)
        {
            if (string.Equals(ReadStatusLabel(item), desiredLabel, StringComparison.Ordinal))
            {
                return item;
            }
        }

        return null;
    }

    private string? ReadStatusLabel(object? item)
    {
        if (item == null)
        {
            return null;
        }

        if (item is string text)
        {
            return text;
        }

        string path = StatusDisplayMemberPath ?? string.Empty;
        if (string.IsNullOrWhiteSpace(path))
        {
            return item.ToString();
        }

        return item.GetType().GetProperty(path)?.GetValue(item)?.ToString();
    }
}
