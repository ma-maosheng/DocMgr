using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DocMgr.Models.YearlyArchive;
using DocMgr.ViewModels.YearlyArchive;
using DocMgr.Views.Shared;
using Microsoft.Extensions.DependencyInjection;

namespace DocMgr.Views.YearlyArchive
{
    /// <summary>
    /// 借出申请与借出办理共用的主页面。
    /// </summary>
    public partial class ArchiveOutboundWorkbenchPage : Page
    {
        private readonly IServiceScope _pageScope;
        private readonly int _initialRecordId;
        private ArchiveOutboundWorkbenchPageViewModel? _viewModel;

        public ArchiveOutboundWorkspaceMode WorkspaceMode { get; }

        public ArchiveOutboundWorkbenchPage(
            ArchiveOutboundWorkspaceMode workspaceMode = ArchiveOutboundWorkspaceMode.Application,
            int initialRecordId = 0)
        {
            InitializeComponent();
            WorkspaceMode = workspaceMode;
            bool approvalMode = workspaceMode != ArchiveOutboundWorkspaceMode.Application;
            OutboundWorkspace.WorkspaceMode = approvalMode
                ? ApplicationListWorkspaceMode.Approval
                : ApplicationListWorkspaceMode.Application;
            Title = approvalMode ? "借出办理" : "借出申请";
            _initialRecordId = initialRecordId;
            _pageScope = App.CurrentProvider.CreateScope();
            var vmFactory = _pageScope.ServiceProvider
                .GetRequiredService<Func<ArchiveOutboundWorkspaceMode, int, ArchiveOutboundWorkbenchPageViewModel>>();
            _viewModel = vmFactory(workspaceMode, initialRecordId);
            DataContext = _viewModel;
            _viewModel.PropertyChanged += OnViewModelPropertyChanged;

            Loaded += ArchiveOutboundWorkbenchPage_Loaded;
            Unloaded += ArchiveOutboundWorkbenchPage_Unloaded;
        }

        private async void ArchiveOutboundWorkbenchPage_Loaded(object sender, RoutedEventArgs e)
        {
            if (_viewModel == null)
            {
                return;
            }

            await _viewModel.InitializeAsync();
            if (WorkspaceMode == ArchiveOutboundWorkspaceMode.Application && _initialRecordId > 0)
            {
                await _viewModel.OpenRecordByIdAsync(_initialRecordId);
            }

            ApplySplitLayout(_viewModel.HasEditingViewModel);
        }

        private void ArchiveOutboundWorkbenchPage_Unloaded(object sender, RoutedEventArgs e)
        {
            Loaded -= ArchiveOutboundWorkbenchPage_Loaded;
            Unloaded -= ArchiveOutboundWorkbenchPage_Unloaded;
            if (_viewModel != null)
            {
                _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
            }

            _pageScope.Dispose();
        }

        private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(ArchiveOutboundWorkbenchPageViewModel.HasEditingViewModel)
                && _viewModel != null)
            {
                ApplySplitLayout(_viewModel.HasEditingViewModel);
            }
        }

        /// <summary>
        /// 办理区打开时：左侧列表约占 2/5、右侧办理区约占 3/5，并启用左右拖拽分隔条；
        /// 关闭办理区后列表恢复占满整行。申请模式始终只显示列表。
        /// 分栏放在共用列表模板的内容区，名称不能再登记到页面，因此按列和子元素顺序定位。
        /// </summary>
        private void ApplySplitLayout(bool showDetail)
        {
            if (WorkspaceMode == ArchiveOutboundWorkspaceMode.Application)
            {
                showDetail = false;
            }

            if (Content is not ApplicationListWorkspaceView workspace
                || workspace.ListContent is not Grid splitGrid
                || splitGrid.ColumnDefinitions.Count < 3
                || splitGrid.Children.Count < 3
                || splitGrid.Children[1] is not GridSplitter splitter
                || splitGrid.Children[2] is not Border detailPane)
            {
                return;
            }

            ColumnDefinition listColumn = splitGrid.ColumnDefinitions[0];
            ColumnDefinition splitterColumn = splitGrid.ColumnDefinitions[1];
            ColumnDefinition detailColumn = splitGrid.ColumnDefinitions[2];
            if (showDetail)
            {
                listColumn.Width = new GridLength(2, GridUnitType.Star);
                listColumn.MinWidth = 220;
                splitterColumn.Width = new GridLength(8);
                detailColumn.Width = new GridLength(3, GridUnitType.Star);
                detailColumn.MinWidth = 420;
                splitter.Visibility = Visibility.Visible;
                detailPane.Visibility = Visibility.Visible;
            }
            else
            {
                listColumn.Width = new GridLength(1, GridUnitType.Star);
                listColumn.MinWidth = 220;
                splitterColumn.Width = new GridLength(0);
                detailColumn.Width = new GridLength(0);
                detailColumn.MinWidth = 0;
                splitter.Visibility = Visibility.Collapsed;
                detailPane.Visibility = Visibility.Collapsed;
            }
        }

        private void DgRecords_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (DataContext is ArchiveOutboundWorkbenchPageViewModel vm && vm.OpenCommand.CanExecute(null))
            {
                vm.OpenCommand.Execute(null);
            }
        }
    }
}
