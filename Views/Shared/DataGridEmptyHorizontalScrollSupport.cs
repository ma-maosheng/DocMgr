using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace DocMgr.Views.Shared;

/// <summary>
/// 空表时 DataGrid 的横向滚动范围会变成 0，列宽超出可视区域也不出现水平滚动条。
/// 按当前可见列宽补上滚动内容的最小宽度，使空表与有数据时一样可以左右滚动。
/// </summary>
public static class DataGridEmptyHorizontalScrollSupport
{
    private static readonly DependencyProperty IsHookedProperty = DependencyProperty.RegisterAttached(
        "IsHooked",
        typeof(bool),
        typeof(DataGridEmptyHorizontalScrollSupport),
        new PropertyMetadata(false));

    private static readonly DependencyProperty IsSyncingProperty = DependencyProperty.RegisterAttached(
        "IsSyncing",
        typeof(bool),
        typeof(DataGridEmptyHorizontalScrollSupport),
        new PropertyMetadata(false));

    private static readonly ConditionalWeakTable<DataGrid, EventHandler> LayoutHandlers = new();

    /// <summary>
    /// 注册全局处理，应在应用启动时调用一次。
    /// 页面 Loaded 时 Debug 角标会重挂内容，表格自身的 Loaded 类处理在该过程中不可靠，
    /// 因此在窗口、页面和用户控件完成加载后再扫描可视树中的表格。
    /// </summary>
    public static void Register()
    {
        RegisterHostLoaded(typeof(Window));
        RegisterHostLoaded(typeof(Page));
        RegisterHostLoaded(typeof(UserControl));
        RegisterHostUnloaded(typeof(Window));
        RegisterHostUnloaded(typeof(Page));
        RegisterHostUnloaded(typeof(UserControl));
        EventManager.RegisterClassHandler(
            typeof(DataGrid),
            FrameworkElement.UnloadedEvent,
            new RoutedEventHandler(OnGridUnloaded),
            handledEventsToo: true);
    }

    private static void RegisterHostLoaded(Type hostType)
    {
        EventManager.RegisterClassHandler(
            hostType,
            FrameworkElement.LoadedEvent,
            new RoutedEventHandler(OnHostLoaded),
            handledEventsToo: true);
    }

    private static void RegisterHostUnloaded(Type hostType)
    {
        EventManager.RegisterClassHandler(
            hostType,
            FrameworkElement.UnloadedEvent,
            new RoutedEventHandler(OnHostUnloaded),
            handledEventsToo: true);
    }

    private static void OnHostLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement host)
        {
            return;
        }

        if (sender is not Window and not Page and not UserControl)
        {
            return;
        }

        // Debug 角标会在同一 Loaded 过程中重挂页面内容，延后到布局完成再挂钩。
        host.Dispatcher.BeginInvoke(() => HookDataGrids(host), DispatcherPriority.Loaded);
    }

    private static void OnHostUnloaded(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement host)
        {
            return;
        }

        if (sender is not Window and not Page and not UserControl)
        {
            return;
        }

        UnhookDataGrids(host);
    }

    private static void UnhookDataGrids(DependencyObject root)
    {
        if (root is DataGrid grid)
        {
            Unhook(grid);
        }

        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            UnhookDataGrids(VisualTreeHelper.GetChild(root, i));
        }
    }

    private static void HookDataGrids(DependencyObject root)
    {
        if (root is DataGrid grid)
        {
            Hook(grid);
        }

        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            HookDataGrids(VisualTreeHelper.GetChild(root, i));
        }
    }

    private static void Hook(DataGrid grid)
    {
        if ((bool)grid.GetValue(IsHookedProperty))
        {
            SyncScrollExtent(grid);
            return;
        }

        grid.SetValue(IsHookedProperty, true);
        var handler = new EventHandler((_, _) => SyncScrollExtent(grid));
        LayoutHandlers.Add(grid, handler);
        // LayoutUpdated 的 sender 恒为 null，必须按实例捕获表格。
        grid.LayoutUpdated += handler;
        SyncScrollExtent(grid);
    }

    private static void OnGridUnloaded(object sender, RoutedEventArgs e)
    {
        if (sender is DataGrid grid)
        {
            Unhook(grid);
        }
    }

    private static void Unhook(DataGrid grid)
    {
        if (LayoutHandlers.TryGetValue(grid, out EventHandler? handler))
        {
            grid.LayoutUpdated -= handler;
            LayoutHandlers.Remove(grid);
        }

        grid.SetValue(IsHookedProperty, false);
    }

    private static void SyncScrollExtent(DataGrid grid)
    {
        if ((bool)grid.GetValue(IsSyncingProperty) || !grid.IsLoaded)
        {
            return;
        }

        ScrollBarVisibility visibility = ScrollViewer.GetHorizontalScrollBarVisibility(grid);
        if (visibility == ScrollBarVisibility.Disabled)
        {
            return;
        }

        ScrollViewer? scrollViewer = FindDataGridScrollViewer(grid);
        if (scrollViewer?.Content is not FrameworkElement content)
        {
            return;
        }

        double columnWidth = MeasureVisibleColumnWidth(grid);
        if (columnWidth <= 0 || Math.Abs(content.MinWidth - columnWidth) < 0.5)
        {
            return;
        }

        grid.SetValue(IsSyncingProperty, true);
        try
        {
            content.MinWidth = columnWidth;
        }
        finally
        {
            grid.SetValue(IsSyncingProperty, false);
        }
    }

    private static double MeasureVisibleColumnWidth(DataGrid grid)
    {
        double width = 0;
        foreach (DataGridColumn column in grid.Columns)
        {
            if (column.Visibility != Visibility.Visible)
            {
                continue;
            }

            double columnWidth = ResolveColumnScrollWidth(grid, column);
            if (columnWidth <= 0)
            {
                continue;
            }

            width += columnWidth;
        }

        if (grid.RowHeaderActualWidth > 0)
        {
            width += grid.RowHeaderActualWidth;
        }

        return width;
    }

    /// <summary>
    /// 横向滚动范围按列的设计宽度计算。星号列在无限宽测量下会把 ActualWidth 撑到极大值，
    /// 若再写回内容 MinWidth，页面水平滚动范围会远超真实控件宽度。
    /// </summary>
    private static double ResolveColumnScrollWidth(DataGrid grid, DataGridColumn column)
    {
        double minWidth = column.MinWidth > 0 ? column.MinWidth : 0;
        DataGridLength length = column.Width;

        if (length.IsStar)
        {
            return minWidth;
        }

        if (length.IsAbsolute && length.Value > 0)
        {
            return Math.Max(length.Value, minWidth);
        }

        double actualWidth = column.ActualWidth;
        if (actualWidth <= 0)
        {
            return minWidth;
        }

        // Auto 列若被无限宽测量撑开，ActualWidth 会大于表格自身宽度。
        if (grid.ActualWidth > 1 && actualWidth > grid.ActualWidth + 1)
        {
            return minWidth > 0 ? minWidth : 0;
        }

        return Math.Max(actualWidth, minWidth);
    }

    private static ScrollViewer? FindDataGridScrollViewer(DependencyObject root)
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, i);
            if (child is ScrollViewer scrollViewer
                && string.Equals(scrollViewer.Name, "DG_ScrollViewer", StringComparison.Ordinal))
            {
                return scrollViewer;
            }

            ScrollViewer? nested = FindDataGridScrollViewer(child);
            if (nested != null)
            {
                return nested;
            }
        }

        return null;
    }
}
