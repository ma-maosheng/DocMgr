using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using DocMgr.Models.HardDiskMedia;
using DocMgr.ViewModels.HardDiskMedia;
using DocMgr.Views.Shared;
using Microsoft.Extensions.DependencyInjection;

namespace DocMgr.Views.HardDiskMedia
{
    /// <summary>
    /// 硬盘出库申请与出库办理共用的主页面。
    /// </summary>
    public partial class HardDiskMediaOutboundWorkbenchPage : Page
    {
        private readonly IServiceScope _pageScope;
        private readonly int? _initialApplicationId;
        private readonly string? _initialStatusLabel;
        private readonly bool? _signedAttachmentUploadedFilter;
        private readonly bool _matchAllYears;

        public HardDiskOutboundWorkspaceMode WorkspaceMode { get; }

        public HardDiskMediaOutboundWorkbenchPage(
            HardDiskOutboundWorkspaceMode workspaceMode = HardDiskOutboundWorkspaceMode.Application,
            int? initialApplicationId = null,
            string? initialStatusLabel = null,
            bool? signedAttachmentUploadedFilter = null,
            bool matchAllYears = false)
        {
            InitializeComponent();
            WorkspaceMode = workspaceMode;
            _initialApplicationId = initialApplicationId;
            _initialStatusLabel = initialStatusLabel;
            _signedAttachmentUploadedFilter = signedAttachmentUploadedFilter;
            _matchAllYears = matchAllYears;

            bool approvalMode = workspaceMode == HardDiskOutboundWorkspaceMode.Approval;
            OutboundWorkspace.WorkspaceMode = approvalMode
                ? ApplicationListWorkspaceMode.Approval
                : ApplicationListWorkspaceMode.Application;
            Title = approvalMode ? "出库办理" : "出库申请";

            _pageScope = App.CurrentProvider.CreateScope();
            if (approvalMode)
            {
                var approvalViewModel = _pageScope.ServiceProvider.GetRequiredService<HardDiskMediaApprovalPageViewModel>();
                DataContext = approvalViewModel;
                OutboundWorkspace.PageTitle = "出库办理";
                OutboundWorkspace.PageSubtitle = "办理硬盘借出申请的审批、交接与办结。";
                OutboundWorkspace.KeywordToolTip = "申请单编号、硬盘编号、资产编号、申请人、去向";
                OutboundWorkspace.OpenCommand = approvalViewModel.ViewApplicationCommand;
                OutboundWorkspace.ProcessCommand = approvalViewModel.ApproveCommand;
                OutboundWorkspace.WithdrawCommand = approvalViewModel.ForceWithdrawCommand;
                OutboundWorkspace.ShowApplicantFilter = true;
            }
            else
            {
                var applicationViewModel = _pageScope.ServiceProvider.GetRequiredService<HardDiskMediaOutboundApplicationPageViewModel>();
                DataContext = applicationViewModel;
                OutboundWorkspace.PageTitle = applicationViewModel.PageTitle;
                OutboundWorkspace.PageSubtitle = "提交硬盘借出申请。审批、交接与办结由资料管理员办理。";
                OutboundWorkspace.BannerHint = "临时出库归还期限为 1 个月，可提前填写预计归还日期；长期出库不设归还期限；永久出库表示硬盘另有他用无需归还。一单仅关联一块硬盘，需借出多块请分别新建申请。";
                OutboundWorkspace.KeywordToolTip = "申请单编号、硬盘编号、资产编号、序列号、申请人";
                OutboundWorkspace.AddCommand = applicationViewModel.AddCommand;
                OutboundWorkspace.OpenCommand = applicationViewModel.EditCommand;
                OutboundWorkspace.WithdrawCommand = applicationViewModel.WithdrawCommand;
                OutboundWorkspace.SetBinding(
                    ApplicationListWorkspaceView.ShowApplicantFilterProperty,
                    new Binding(nameof(HardDiskMediaOutboundApplicationPageViewModel.ShowApplicantFilter))
                    {
                        Mode = BindingMode.OneWay
                    });
            }

            Loaded += HardDiskMediaOutboundWorkbenchPage_Loaded;
            Unloaded += HardDiskMediaOutboundWorkbenchPage_Unloaded;
        }

        private async void HardDiskMediaOutboundWorkbenchPage_Loaded(object sender, RoutedEventArgs e)
        {
            if (DataContext is HardDiskMediaApprovalPageViewModel approvalViewModel)
            {
                await approvalViewModel.InitializeAsync(
                    _initialApplicationId,
                    _initialStatusLabel,
                    _signedAttachmentUploadedFilter,
                    _matchAllYears);
                return;
            }

            if (DataContext is HardDiskMediaOutboundApplicationPageViewModel applicationViewModel)
            {
                await applicationViewModel.InitializeAsync();
            }
        }

        private void HardDiskMediaOutboundWorkbenchPage_Unloaded(object sender, RoutedEventArgs e)
        {
            Loaded -= HardDiskMediaOutboundWorkbenchPage_Loaded;
            Unloaded -= HardDiskMediaOutboundWorkbenchPage_Unloaded;
            _pageScope.Dispose();
        }

        private void DgApplications_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (DataContext is HardDiskMediaOutboundApplicationPageViewModel applicationViewModel
                && applicationViewModel.EditCommand.CanExecute(null))
            {
                applicationViewModel.EditCommand.Execute(null);
                return;
            }

            if (DataContext is HardDiskMediaApprovalPageViewModel approvalViewModel
                && approvalViewModel.ViewApplicationCommand.CanExecute(null))
            {
                approvalViewModel.ViewApplicationCommand.Execute(null);
            }
        }
    }
}
