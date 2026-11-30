using System.Windows;
using DocMgr.Views.Shared;

namespace DocMgr.Views.YearlyArchive;

/// <summary>
/// 供不在可视树中的表格列绑定本控件。属性类型固定为明细表，空值时不会把下一级路径当成无效属性。
/// </summary>
public sealed class ElectronicFilingDetailGridProxy : Freezable
{
    public static readonly DependencyProperty GridProperty = DependencyProperty.Register(
        nameof(Grid),
        typeof(ElectronicFilingDetailGrid),
        typeof(ElectronicFilingDetailGridProxy));

    public ElectronicFilingDetailGrid? Grid
    {
        get => (ElectronicFilingDetailGrid?)GetValue(GridProperty);
        set => SetValue(GridProperty, value);
    }

    /// <inheritdoc />
    protected override Freezable CreateInstanceCore() => new ElectronicFilingDetailGridProxy();
}

/// <summary>
/// 电子立档明细。已有明细只读；待立档明细可编辑立档存储路径。
/// </summary>
public partial class ElectronicFilingDetailGrid : LedgerGridHost
{
    public static readonly DependencyProperty IsExpandedProperty = DependencyProperty.Register(
        nameof(IsExpanded),
        typeof(bool),
        typeof(ElectronicFilingDetailGrid),
        new PropertyMetadata(true));

    public static readonly DependencyProperty FilingNoHeaderProperty = DependencyProperty.Register(
        nameof(FilingNoHeader),
        typeof(string),
        typeof(ElectronicFilingDetailGrid),
        new PropertyMetadata("立档编号", OnFilingNoHeaderChanged));

    public static readonly DependencyProperty AllowEditStoragePathProperty = DependencyProperty.Register(
        nameof(AllowEditStoragePath),
        typeof(bool),
        typeof(ElectronicFilingDetailGrid),
        new PropertyMetadata(false, OnAllowEditStoragePathChanged));

    public static readonly DependencyProperty ShowStoragePathEditableBadgeProperty = DependencyProperty.Register(
        nameof(ShowStoragePathEditableBadge),
        typeof(bool),
        typeof(ElectronicFilingDetailGrid),
        new PropertyMetadata(false));

    private static readonly DependencyPropertyKey IsPathReadOnlyPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(IsPathReadOnly),
        typeof(bool),
        typeof(ElectronicFilingDetailGrid),
        new PropertyMetadata(true));

    public static readonly DependencyProperty IsPathReadOnlyProperty = IsPathReadOnlyPropertyKey.DependencyProperty;

    public ElectronicFilingDetailGrid()
    {
        InitializeComponent();
        FilingNoColumn.Header = FilingNoHeader;
        if (Resources["SelfProxy"] is ElectronicFilingDetailGridProxy proxy)
        {
            proxy.Grid = this;
        }
    }

    /// <summary>明细分页头展开时显示表格。</summary>
    public bool IsExpanded
    {
        get => (bool)GetValue(IsExpandedProperty);
        set => SetValue(IsExpandedProperty, value);
    }

    /// <summary>编号列标题。已立档明细为「立档编号」，待立档明细为「拟立档编号」。</summary>
    public string FilingNoHeader
    {
        get => (string)GetValue(FilingNoHeaderProperty);
        set => SetValue(FilingNoHeaderProperty, value);
    }

    /// <summary>立档存储路径是否按可编辑列展示。</summary>
    public bool AllowEditStoragePath
    {
        get => (bool)GetValue(AllowEditStoragePathProperty);
        set => SetValue(AllowEditStoragePathProperty, value);
    }

    /// <summary>可编辑列标题是否显示「可编辑」标记。由页面按当前立档方式传入。</summary>
    public bool ShowStoragePathEditableBadge
    {
        get => (bool)GetValue(ShowStoragePathEditableBadgeProperty);
        set => SetValue(ShowStoragePathEditableBadgeProperty, value);
    }

    /// <summary>整表只读。可编辑路径时关闭，其余列仍单独只读。</summary>
    public bool IsPathReadOnly => (bool)GetValue(IsPathReadOnlyProperty);

    private static void OnFilingNoHeaderChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is ElectronicFilingDetailGrid grid && grid.FilingNoColumn != null)
        {
            grid.FilingNoColumn.Header = e.NewValue as string ?? "立档编号";
        }
    }

    private static void OnAllowEditStoragePathChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var grid = (ElectronicFilingDetailGrid)d;
        grid.SetValue(IsPathReadOnlyPropertyKey, !(bool)e.NewValue);
    }
}
