using DocMgr.Models.YearlyArchive;
using DocMgr.ViewModels.YearlyArchive;
using DocMgr.Views.Shared;
using Microsoft.Extensions.DependencyInjection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace DocMgr.Views.YearlyArchive
{
    /// <summary>
    /// 建档申请与建档办理共用的主页面。
    /// </summary>
    public partial class ArchiveRegisterWorkbenchPage : Page
    {
        private readonly IServiceScope _pageScope;
        private readonly int? _initialRecordId;

        public ArchiveRegisterWorkspaceMode WorkspaceMode { get; }

        public ArchiveRegisterWorkbenchPage(
            ArchiveRegisterWorkspaceMode workspaceMode = ArchiveRegisterWorkspaceMode.Application,
            int? initialRecordId = null)
        {
            InitializeComponent();
            WorkspaceMode = workspaceMode;
            RegisterWorkspace.WorkspaceMode = workspaceMode == ArchiveRegisterWorkspaceMode.Approval
                ? ApplicationListWorkspaceMode.Approval
                : ApplicationListWorkspaceMode.Application;
            Title = workspaceMode == ArchiveRegisterWorkspaceMode.Approval ? "建档办理" : "建档申请";
            _initialRecordId = initialRecordId;
            _pageScope = App.CurrentProvider.CreateScope();
            var vmFactory = _pageScope.ServiceProvider
                .GetRequiredService<Func<ArchiveRegisterWorkspaceMode, int, ArchiveRegisterWorkbenchPageViewModel>>();
            DataContext = vmFactory(workspaceMode, _initialRecordId.GetValueOrDefault());
            Loaded += ArchiveRegisterWorkbenchPage_Loaded;
            Unloaded += ArchiveRegisterWorkbenchPage_Unloaded;
        }

        private async void ArchiveRegisterWorkbenchPage_Loaded(object sender, RoutedEventArgs e)
        {
            if (DataContext is ArchiveRegisterWorkbenchPageViewModel vm)
            {
                await vm.InitializeAsync();
            }
        }

        private void ArchiveRegisterWorkbenchPage_Unloaded(object sender, RoutedEventArgs e)
        {
            Loaded -= ArchiveRegisterWorkbenchPage_Loaded;
            Unloaded -= ArchiveRegisterWorkbenchPage_Unloaded;
            _pageScope.Dispose();
        }

        private void DgRecords_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (DataContext is ArchiveRegisterWorkbenchPageViewModel vm &&
                vm.ListOpenCommand.CanExecute(null))
            {
                vm.ListOpenCommand.Execute(null);
            }
        }
    }
}
