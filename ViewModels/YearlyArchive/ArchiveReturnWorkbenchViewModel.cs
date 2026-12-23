using DocMgr.Models.Shared;
using DocMgr.Models.SystemSettings;
using DocMgr.Models.YearlyArchive;
using DocMgr.Services.Interfaces;
using DocMgr.Services.YearlyArchive;
using DocMgr.ViewModels.Base;
using DocMgr.ViewModels.Shared;
using DocMgr.Views.Shared;
using DocMgr.Views.YearlyArchive;
using Microsoft.Win32;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;

namespace DocMgr.ViewModels.YearlyArchive
{
    /// <summary>
    /// 资料归还工作台：申请侧发起；审批入库侧完成审批 → 交接 → 办结。
    /// </summary>
    public sealed partial class ArchiveReturnWorkbenchViewModel : ViewModelBase
    {
        private const string FilterAll = "全部";
        private const string OutboundFilterOverdue = "超期未还";
        private const string ReturnKindNormal = "正常归还";
        private const string ReturnKindAbnormal = "异常归还";

        private readonly IArchiveReturnService _returnService;
        private readonly IArchiveOutboundService _outboundService;
        private readonly IUserContextService _userContextService;
        private readonly IUserService _userService;
        private readonly IDialogService _dialogService;
        private readonly List<YearlyArchiveOutboundRecord> _allReturnableOutbounds = new();
        private readonly List<YearlyArchiveReturnRecord> _allReturns = new();
        private ApprovalChainResolution? _approvalChain;

        private int _selectedYear;
        private string _searchKeyword = string.Empty;
        private string _selectedReturnStatus = FilterAll;
        private string _selectedOutboundFilter = FilterAll;
        private string _selectedReturnKindFilter = FilterAll;
        private string _selectedBorrowerFilter = FilterAll;
        private ReturnListStage _listStage;
        private bool _listsLoaded;
        private YearlyArchiveOutboundRecord? _selectedOutbound;
        private YearlyArchiveReturnRecord? _selectedReturn;
        private YearlyArchiveReturnRecord? _editingRecord;
        private string _editHeader = string.Empty;
        private string _abnormalFlowHint = string.Empty;
        private string _workflowHintText = string.Empty;
        private bool _isBusy;
        private bool _isAdmin;
        private bool _isActive = true;
        private int _editingLoadGeneration;
        private readonly SemaphoreSlim _editingDbGate = new(1, 1);
        private Task _editingSideEffectsTask = Task.CompletedTask;

        /// <summary>页面卸载时调用，阻止卸载后继续访问已释放的页面作用域服务。</summary>
        public void Deactivate() => _isActive = false;

        public ArchiveReturnWorkbenchViewModel(
            ArchiveReturnWorkspaceMode workspaceMode,
            IArchiveReturnService returnService,
            IArchiveOutboundService outboundService,
            IUserContextService userContextService,
            IUserService userService,
            IDialogService dialogService)
        {
            _workspaceMode = workspaceMode;
            _listStage = workspaceMode == ArchiveReturnWorkspaceMode.Application
                ? ReturnListStage.Pending
                : ReturnListStage.InProgress;
            _returnService = returnService;
            _outboundService = outboundService;
            _userContextService = userContextService;
            _userService = userService;
            _dialogService = dialogService;

            SearchCommand = new RelayCommand(_ => ApplyFilters(), _ => !IsBusy);
            RefreshCommand = new RelayCommand(async _ => await RefreshAsync(), _ => !IsBusy);
            ViewOutboundDetailCommand = new RelayCommand(async _ => await ViewOutboundDetailAsync(), _ => !IsBusy && SelectedOutbound != null);
            StartReturnCommand = new RelayCommand(async _ => await StartReturnAsync(), _ => !IsBusy && CanStartReturn);
            OpenReturnCommand = new RelayCommand(async _ => await OpenReturnAsync(), _ => !IsBusy && SelectedReturn != null);
            SaveDraftCommand = new RelayCommand(async _ => await SaveAsync(false), _ => !IsBusy && CanSaveDraft);
            RegisterCommand = new RelayCommand(async _ => await SaveAsync(true), _ => !IsBusy && CanSubmit);
            ApproveCommand = new RelayCommand(async _ => await ApproveAsync(), _ => !IsBusy && CanApprove);
            ConfirmHandoverCommand = new RelayCommand(async _ => await ConfirmHandoverAsync(), _ => !IsBusy && CanConfirmHandover);
            CompleteCommand = new RelayCommand(async _ => await CompleteAsync(), _ => !IsBusy && CanComplete);
            VoidCommand = new RelayCommand(async _ => await VoidAsync(), _ => !IsBusy && CanVoid);
            PrintSignedHandoverCommand = new RelayCommand(async _ => await PrintHandoverDocumentAsync(), _ => !IsBusy && CanPrintSignedHandoverOnApplication);
            PrintHandoverSheetCommand = new RelayCommand(async _ => await PrintHandoverDocumentAsync(), _ => !IsBusy && CanPrintHandoverSheet);
            UploadSignedAttachmentCommand = new RelayCommand(async _ => await UploadSignedAttachmentAsync(), _ => !IsBusy && CanUploadSignedAttachment);
            CaptureSignedAttachmentCommand = new RelayCommand(async _ => await CaptureSignedAttachmentAsync(), _ => !IsBusy && CanUploadSignedAttachment);
            SupplementOtherAttachmentCommand = new RelayCommand(async _ => await SupplementOtherAttachmentAsync(), _ => !IsBusy && CanSupplementOtherAttachments);
            CaptureOtherAttachmentCommand = new RelayCommand(async _ => await CaptureOtherAttachmentAsync(), _ => !IsBusy && CanSupplementOtherAttachments);
            ViewSignedAttachmentCommand = new RelayCommand(async _ => await ViewSignedAttachmentAsync(), _ => SelectedSignedAttachment != null);
            DeleteSignedAttachmentCommand = new RelayCommand(async _ => await DeleteSignedAttachmentAsync(), _ => !IsBusy && CanDeleteSignedAttachment && SelectedSignedAttachment != null);
            CancelEditCommand = new RelayCommand(_ => CancelEdit(), _ => IsEditing);
            AssignRehomeTargetCommand = new RelayCommand<ArchiveReturnItemEditRowViewModel>(
                async row => await AssignRehomeTargetAsync(row),
                row => !IsBusy && IsEditable && row?.NeedsRehome == true);

            EditItemDetailsPanel = new ItemDetailsListPresenter<ArchiveReturnItemEditRowViewModel>(
                "归还明细",
                summaryBuilder: ItemDetailsPanelSummarySupport.BuildReturnItemSummary);
            EditItems.CollectionChanged += (_, _) =>
                EditItemDetailsPanel.RefreshItems(EditItems, preserveExpanded: EditItemDetailsPanel.IsExpanded);
            EditItemDetailsPanel.RefreshItems(EditItems);
        }

        private readonly ArchiveReturnWorkspaceMode _workspaceMode;

        public ArchiveReturnWorkspaceMode WorkspaceMode => _workspaceMode;

        public string PageTitle => _workspaceMode switch
        {
            ArchiveReturnWorkspaceMode.Application => "归还申请",
            _ => "归还办理"
        };

        public string PageSubtitle => _workspaceMode switch
        {
            ArchiveReturnWorkspaceMode.Application => "选择待归还出库单，填写归还申请；无论资料是否完好，均须打印签批交接单并完成线下签字后提交（扫描件由资料室上传）。",
            _ => "审批、实物交接；由资料管理员上传签批交接单并办结。"
        };

        /// <summary>资料室侧工作台（审批入库；含兼容旧 Handover 入口）。</summary>
        private bool IsAdminWorkbenchMode =>
            _workspaceMode is ArchiveReturnWorkspaceMode.Approval or ArchiveReturnWorkspaceMode.Handover;

        /// <summary>办理页，或资料管理员打开的申请页，按借出/归还人筛选。</summary>
        public bool ShowBorrowerFilter =>
            IsAdminWorkbenchMode
            || (_workspaceMode == ArchiveReturnWorkspaceMode.Application
                && _returnService.IsArchiveAdminUser(_userContextService.CurrentUser));

        /// <summary>左侧清单阶段。申请页默认待归还，办理页默认正归还。</summary>
        public ReturnListStage ListStage
        {
            get => _listStage;
            set
            {
                if (!SetProperty(ref _listStage, value))
                {
                    return;
                }

                OnPropertyChanged(nameof(ShowPendingReturnFilter));
                OnPropertyChanged(nameof(ShowReturnKindFilter));
                OnPropertyChanged(nameof(EditorEmptyHint));
                if (value == ReturnListStage.InProgress
                    && string.Equals(_selectedReturnStatus, ApplicationWorkflowStatus.TextCompleted, StringComparison.Ordinal))
                {
                    _selectedReturnStatus = FilterAll;
                    OnPropertyChanged(nameof(SelectedReturnStatus));
                }

                if (_listsLoaded && !IsBusy)
                {
                    ApplyFilters();
                }
            }
        }

        /// <summary>待归还阶段显示超期筛选。</summary>
        public bool ShowPendingReturnFilter => ListStage == ReturnListStage.Pending;

        /// <summary>正归还与已归还显示登记类型。</summary>
        public bool ShowReturnKindFilter => ListStage != ReturnListStage.Pending;

        /// <summary>右侧尚未打开单据时的提示，随清单阶段变化。</summary>
        public string EditorEmptyHint => ListStage switch
        {
            ReturnListStage.Pending => IsAdminWorkbenchMode
                ? "左侧列出尚未发起归还的借出，供对照查看。"
                : "请从左侧选择待归还出库单发起归还。",
            ReturnListStage.Completed => "请从左侧打开已归还的归还单。",
            _ => "请从左侧打开正在办理的归还单。"
        };

        /// <summary>办理页「借出/归还人」选项，首项为「全部」。</summary>
        public ObservableCollection<string> BorrowerFilterOptions { get; } = new()
        {
            FilterAll
        };

        public ObservableCollection<int> Years { get; } = new();

        public ObservableCollection<string> ReturnStatusOptions { get; } = new()
        {
            FilterAll,
            ApplicationWorkflowStatus.TextDraft,
            ApplicationWorkflowStatus.TextSubmitted,
            ApplicationWorkflowStatus.TextApproved,
            ApplicationWorkflowStatus.TextSignedUploaded,
            ApplicationWorkflowStatus.TextCompleted,
            ApplicationWorkflowStatus.TextWithdrawn,
            ApplicationWorkflowStatus.TextForceWithdrawn
        };

        /// <summary>正归还阶段的业务状态，不含已办结。</summary>
        public ObservableCollection<string> InProgressStatusOptions { get; } = new()
        {
            FilterAll,
            ApplicationWorkflowStatus.TextDraft,
            ApplicationWorkflowStatus.TextSubmitted,
            ApplicationWorkflowStatus.TextApproved,
            ApplicationWorkflowStatus.TextSignedUploaded,
            ApplicationWorkflowStatus.TextWithdrawn,
            ApplicationWorkflowStatus.TextForceWithdrawn
        };

        public ObservableCollection<string> OutboundFilterOptions { get; } = new()
        {
            FilterAll,
            OutboundFilterOverdue
        };

        /// <summary>归还单登记类型：全部、正常归还、异常归还。</summary>
        public ObservableCollection<string> ReturnKindFilterOptions { get; } = new()
        {
            FilterAll,
            ReturnKindNormal,
            ReturnKindAbnormal
        };

        public ObservableCollection<YearlyArchiveOutboundRecord> ReturnableOutbounds { get; } = new();

        public ObservableCollection<YearlyArchiveReturnRecord> Returns { get; } = new();

        public ObservableCollection<ArchiveReturnItemEditRowViewModel> EditItems { get; } = new();

        public ItemDetailsListPresenter<ArchiveReturnItemEditRowViewModel> EditItemDetailsPanel { get; }

        public ObservableCollection<SystemAttachment> SignedAttachments { get; } = new();

        public string SearchKeyword
        {
            get => _searchKeyword;
            set => SetProperty(ref _searchKeyword, value);
        }

        public string SelectedReturnStatus
        {
            get => _selectedReturnStatus;
            set => SetProperty(ref _selectedReturnStatus, value);
        }

        public string SelectedOutboundFilter
        {
            get => _selectedOutboundFilter;
            set
            {
                if (SetProperty(ref _selectedOutboundFilter, value) && _listsLoaded && !IsBusy)
                {
                    ApplyFilters();
                }
            }
        }

        /// <summary>按整单归还结果筛选归还单。正常归还为明细均无灭失，异常归还为存在灭失份数。</summary>
        public string SelectedReturnKindFilter
        {
            get => _selectedReturnKindFilter;
            set
            {
                if (SetProperty(ref _selectedReturnKindFilter, value) && _listsLoaded && !IsBusy)
                {
                    ApplyFilters();
                }
            }
        }

        /// <summary>办理页按借出人筛选待归还出库单与归还单；「全部」不过滤。</summary>
        public string SelectedBorrowerFilter
        {
            get => _selectedBorrowerFilter;
            set
            {
                if (SetProperty(ref _selectedBorrowerFilter, value) && _listsLoaded && !IsBusy)
                {
                    ApplyFilters();
                }
            }
        }

        public RelayCommand SearchCommand { get; }
        public RelayCommand RefreshCommand { get; }
        public RelayCommand ViewOutboundDetailCommand { get; }
        public RelayCommand StartReturnCommand { get; }
        public RelayCommand OpenReturnCommand { get; }
        public RelayCommand SaveDraftCommand { get; }
        public RelayCommand RegisterCommand { get; }
        public RelayCommand ApproveCommand { get; }
        public RelayCommand ConfirmHandoverCommand { get; }
        public RelayCommand CompleteCommand { get; }
        public RelayCommand VoidCommand { get; }
        public RelayCommand PrintSignedHandoverCommand { get; }
        public RelayCommand PrintHandoverSheetCommand { get; }
        public RelayCommand UploadSignedAttachmentCommand { get; }
        public RelayCommand CaptureSignedAttachmentCommand { get; }
        public RelayCommand SupplementOtherAttachmentCommand { get; }
        public RelayCommand CaptureOtherAttachmentCommand { get; }
        public RelayCommand ViewSignedAttachmentCommand { get; }
        public RelayCommand DeleteSignedAttachmentCommand { get; }
        public RelayCommand CancelEditCommand { get; }
        public RelayCommand<ArchiveReturnItemEditRowViewModel> AssignRehomeTargetCommand { get; }

        public int SelectedYear
        {
            get => _selectedYear;
            set
            {
                if (SetProperty(ref _selectedYear, value) && value > 0)
                {
                    _ = RefreshAsync();
                }
            }
        }

        public YearlyArchiveOutboundRecord? SelectedOutbound
        {
            get => _selectedOutbound;
            set => SetProperty(ref _selectedOutbound, value);
        }

        public YearlyArchiveReturnRecord? SelectedReturn
        {
            get => _selectedReturn;
            set => SetProperty(ref _selectedReturn, value);
        }

        public YearlyArchiveReturnRecord? EditingRecord
        {
            get => _editingRecord;
            private set
            {
                if (SetProperty(ref _editingRecord, value))
                {
                    OnPropertyChanged(nameof(IsEditing));
                    OnPropertyChanged(nameof(IsEditable));
                    OnPropertyChanged(nameof(ShowAbnormalReturnPanel));
                    OnPropertyChanged(nameof(CanComplete));
                    OnPropertyChanged(nameof(CanVoid));
                    OnPropertyChanged(nameof(CanPrintSignedHandoverOnApplication));
                    OnPropertyChanged(nameof(CanPrintHandoverSheet));
                    OnPropertyChanged(nameof(HasAbnormalReturnItems));
                }
            }
        }

        public string EditHeader
        {
            get => _editHeader;
            private set => SetProperty(ref _editHeader, value);
        }

        public string LossDescription
        {
            get => EditingRecord?.LossDescription ?? string.Empty;
            set
            {
                if (EditingRecord == null)
                {
                    return;
                }

                string normalized = value ?? string.Empty;
                if (!string.Equals(EditingRecord.LossDescription, normalized, StringComparison.Ordinal))
                {
                    EditingRecord.LossDescription = normalized;
                    OnPropertyChanged();
                }
            }
        }

        public string AbnormalFlowHint
        {
            get => _abnormalFlowHint;
            private set => SetProperty(ref _abnormalFlowHint, value);
        }

        public bool IsBusy
        {
            get => _isBusy;
            private set => SetProperty(ref _isBusy, value);
        }

        public bool IsAdmin
        {
            get => _isAdmin;
            private set => SetProperty(ref _isAdmin, value);
        }

        public bool IsEditing => EditingRecord != null;

        public bool IsEditable
        {
            get
            {
                if (EditingRecord is not { Status: YearlyArchiveReturnRecord.Draft }
                    || _workspaceMode != ArchiveReturnWorkspaceMode.Application)
                {
                    return false;
                }

                var user = _userContextService.CurrentUser;
                if (user == null || !_returnService.CanSubmitApplication(user))
                {
                    return false;
                }

                return EditingRecord.Id <= 0 || EditingRecord.RegisteredByUserId == user.Id;
            }
        }

        public bool CanStartReturn =>
            _workspaceMode == ArchiveReturnWorkspaceMode.Application
            && SelectedOutbound != null
            && _returnService.CanSubmitApplication(_userContextService.CurrentUser);

        public bool CanSaveDraft => IsEditable;

        public bool CanSubmit => IsEditable;

        public bool CanApprove =>
            IsAdminWorkbenchMode
            && IsAdmin
            && EditingRecord is { Id: > 0, Status: YearlyArchiveReturnRecord.Submitted };

        public bool CanConfirmHandover =>
            IsAdminWorkbenchMode
            && IsAdmin
            && EditingRecord is { Id: > 0, Status: YearlyArchiveReturnRecord.Approved };

        public bool CanUploadSignedAttachment =>
            IsAdminWorkbenchMode
            && IsAdmin
            && EditingRecord is { Id: > 0, Status: YearlyArchiveReturnRecord.SignedUploaded };

        /// <summary>办结后资料管理员可增补「其他附件」。</summary>
        public bool CanSupplementOtherAttachments =>
            IsAdminWorkbenchMode
            && ApprovalWorkflowButtonSupport.CanSupplementOtherAttachments(
                EditingRecord?.Status == YearlyArchiveReturnRecord.Completed,
                IsAdmin);

        public bool CanDeleteSignedAttachment =>
            IsAdminWorkbenchMode
            && IsAdmin
            && EditingRecord is { Id: > 0 } record
            && record.Status is not (
                YearlyArchiveReturnRecord.Completed
                or YearlyArchiveReturnRecord.WithdrawnVoid
                or YearlyArchiveReturnRecord.ForceVoided);

        public bool ShowApplicationActions => _workspaceMode == ArchiveReturnWorkspaceMode.Application;

        /// <summary>审批入库工作台：同时展示审批与交接办结操作区。</summary>
        public bool ShowApprovalActions => IsAdminWorkbenchMode;

        /// <summary>审批信息蓝框：仅在打开归还单后展示。</summary>
        public bool ShowApprovalEditorPanel => ShowApprovalActions && IsEditing;

        /// <summary>左侧「待归还出库单」：申请与审批入库页均展示（审批页仅查看/对照，不可发起）。</summary>
        public bool ShowOutboundCandidatesPanel => true;

        /// <summary>待归还出库单上的「发起归还」仅申请页可用。</summary>
        public bool ShowStartReturnButton => _workspaceMode == ArchiveReturnWorkspaceMode.Application;

        public bool HasAbnormalReturnItems =>
            EditingRecord != null
            && ArchiveReturnDomainValues.HasAbnormalReturnItems(EditItems.Select(item => item.Source));

        public bool ShowAbnormalReturnPanel =>
            IsEditing && HasAbnormalReturnItems;

        /// <summary>申请侧可打印签批交接单。</summary>
        public bool CanPrintSignedHandoverOnApplication =>
            ShowApplicationActions
            && EditingRecord is { Id: > 0 } record
            && record.Status is YearlyArchiveReturnRecord.Draft or YearlyArchiveReturnRecord.Submitted;

        /// <summary>审批侧可打印交接单。</summary>
        public bool CanPrintHandoverSheet =>
            ShowApprovalActions
            && EditingRecord is { Id: > 0 } record
            && record.Status is YearlyArchiveReturnRecord.Approved
                or YearlyArchiveReturnRecord.SignedUploaded
                or YearlyArchiveReturnRecord.Completed;

        /// <summary>已上传签批交接单且已打印后可确认办结。</summary>
        public bool CanComplete =>
            IsAdminWorkbenchMode
            && IsAdmin
            && EditingRecord is { Status: YearlyArchiveReturnRecord.SignedUploaded, PrintCount: > 0, SignedAttachmentUploaded: true };

        /// <summary>申请侧撤回作废；审批侧逾期强制作废。</summary>
        public string VoidActionText => _workspaceMode == ArchiveReturnWorkspaceMode.Application
            ? "撤回作废"
            : "强制作废";

        public string VoidActionToolTip => _workspaceMode == ArchiveReturnWorkspaceMode.Application
            ? "申请人撤回，状态变为「已作废（撤回）」"
            : "资料管理员强制作废（须满足逾期时限），状态变为「已作废（强制）」";

        /// <summary>申请人仅草稿/已提交可撤回；管理员仅草稿/已提交可强制（逾期资格由 Service 再校验）。</summary>
        public bool CanVoid
        {
            get
            {
                if (EditingRecord is not { Id: > 0 } record)
                {
                    return false;
                }

                if (_workspaceMode == ArchiveReturnWorkspaceMode.Application)
                {
                    var user = _userContextService.CurrentUser;
                    bool isOwnerApplicant = user != null
                        && OfflineApprovalPermissionSupport.CanApplicantOperate(user)
                        && record.RegisteredByUserId == user.Id;
                    return ApplicationListActionSupport.CanApplicantWithdraw(
                        record.Status,
                        isOwnerApplicant);
                }

                return ApplicationListActionSupport.CanForceVoid(
                    record.Status,
                    isArchiveAdmin: IsAdmin,
                    forceVoidEligible: true);
            }
        }

        public string WorkflowHintText
        {
            get => _workflowHintText;
            private set => SetProperty(ref _workflowHintText, value);
        }

        public string ApproveHintText
        {
            get
            {
                if (CanApprove)
                {
                    string names = _approvalChain == null
                        ? string.Empty
                        : string.Join("、", _approvalChain.EnabledSigners().Select(signer => signer.DisplayName));
                    return string.IsNullOrWhiteSpace(names)
                        ? "请核对后点击“审批通过”。"
                        : $"请核对启用的签字人（{names}）后点击“审批通过”。";
                }

                return EditingRecord?.Status == YearlyArchiveReturnRecord.Approved
                    ? "审批已通过，请办理实物交接。"
                    : string.Empty;
            }
        }

        public string ConfirmHandoverHintText
        {
            get
            {
                if (CanConfirmHandover)
                {
                    return "请确认交接双方与日期无误后办理实物交接；确认后请上传签批交接单。";
                }

                return EditingRecord?.Status == YearlyArchiveReturnRecord.SignedUploaded
                       && EditingRecord is { SignedAttachmentUploaded: false }
                    ? "后续：确认实物交接后，请上传签批交接单。"
                    : string.Empty;
            }
        }

        public string UploadHintText => CanUploadSignedAttachment
            ? "后续：上传签批交接单后，请打印交接单并点击“确认办结”。"
            : (CanSupplementOtherAttachments
                ? "办结后仅可增补「其他附件」；不可删除已有附件。"
                : "请先确认实物交接，再上传签批交接单。");

        public string CompleteHintText => CanComplete
            ? "下一步：确认办结，完成资料收回入库。"
            : EditingRecord is { Status: YearlyArchiveReturnRecord.SignedUploaded, SignedAttachmentUploaded: true, PrintCount: <= 0 }
                ? "请先打印交接单，再确认办结。"
                : EditingRecord is { Status: YearlyArchiveReturnRecord.SignedUploaded, SignedAttachmentUploaded: false }
                    ? "请先上传签批交接单并打印交接单，再确认办结。"
                    : "请先完成实物交接并上传签批交接单，再确认办结。";

        public async Task InitializeAsync()
        {
            if (!_isActive)
            {
                return;
            }

            IsAdmin = _returnService.IsArchiveAdminUser(_userContextService.CurrentUser);
            OnPropertyChanged(nameof(ShowBorrowerFilter));

            int currentYear = DateTime.Now.Year;
            Years.Clear();
            for (int year = currentYear; year >= currentYear - 9; year--)
            {
                Years.Add(year);
            }

            _selectedYear = currentYear;
            OnPropertyChanged(nameof(SelectedYear));
            await RefreshAsync();
        }

        private async Task RefreshAsync()
        {
            if (!_isActive || IsBusy || SelectedYear <= 0)
            {
                return;
            }

            var user = _userContextService.CurrentUser;
            if (user == null)
            {
                return;
            }

            SearchKeyword = string.Empty;
            SelectedReturnStatus = FilterAll;
            _selectedOutboundFilter = FilterAll;
            OnPropertyChanged(nameof(SelectedOutboundFilter));
            _selectedReturnKindFilter = FilterAll;
            OnPropertyChanged(nameof(SelectedReturnKindFilter));
            _selectedBorrowerFilter = FilterAll;
            OnPropertyChanged(nameof(SelectedBorrowerFilter));

            IsBusy = true;
            try
            {
                await ReloadListsAsync(user);
            }
            finally
            {
                IsBusy = false;
            }
        }

        private async Task ReloadListsAsync(User user)
        {
            if (!_isActive)
            {
                return;
            }

            await WaitForEditingSideEffectsAsync().ConfigureAwait(true);
            if (!_isActive)
            {
                return;
            }

            await UsePageDbAsync(async () =>
            {
                if (!_isActive)
                {
                    return;
                }

                int? selectedOutboundId = SelectedOutbound?.Id;
                int? selectedReturnId = SelectedReturn?.Id;

                _allReturnableOutbounds.Clear();
                // 待归还按出库申请日期所在年（借出年度）；归还单按归还日期所在年（归还年度）。
                var returnable = await _returnService.GetReturnableOutboundsAsync(SelectedYear);
                if (!_returnService.IsArchiveAdminUser(user))
                {
                    returnable = returnable
                        .Where(record => IsCurrentUserOutbound(record, user))
                        .ToList();
                }

                _allReturnableOutbounds.AddRange(returnable);

                _allReturns.Clear();
                var returns = await _returnService.ListReturnsAsync(SelectedYear, user);
                _allReturns.AddRange(returns);

                UpdateBorrowerFilterOptions();
                ApplyFilters(selectedOutboundId, selectedReturnId);
            }).ConfigureAwait(true);
        }

        private void ApplyFilters(int? preferredOutboundId = null, int? preferredReturnId = null)
        {
            ReturnableOutbounds.Clear();
            foreach (var record in _allReturnableOutbounds.Where(MatchesOutboundFilters))
            {
                ReturnableOutbounds.Add(record);
            }

            Returns.Clear();
            foreach (var record in _allReturns.Where(MatchesReturnFilters))
            {
                Returns.Add(record);
            }

            SelectedOutbound = preferredOutboundId.HasValue
                ? ReturnableOutbounds.FirstOrDefault(record => record.Id == preferredOutboundId.Value)
                : ReturnableOutbounds.FirstOrDefault();

            SelectedReturn = preferredReturnId.HasValue
                ? Returns.FirstOrDefault(record => record.Id == preferredReturnId.Value)
                : Returns.FirstOrDefault();
            _listsLoaded = true;
        }

        /// <summary>从当前年度的待归还出库单与归还单收集借出人，供办理页筛选。</summary>
        private void UpdateBorrowerFilterOptions()
        {
            if (!ShowBorrowerFilter)
            {
                return;
            }

            string previous = _selectedBorrowerFilter;
            var names = _allReturnableOutbounds
                .Select(record => record.ApplicantName?.Trim())
                .Concat(_allReturns.Select(record => record.BorrowerName?.Trim()))
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .Cast<string>()
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(name => name, StringComparer.CurrentCultureIgnoreCase)
                .ToList();

            BorrowerFilterOptions.Clear();
            BorrowerFilterOptions.Add(FilterAll);
            foreach (string name in names)
            {
                BorrowerFilterOptions.Add(name);
            }

            _selectedBorrowerFilter = BorrowerFilterOptions.Any(item =>
                    string.Equals(item, previous, StringComparison.OrdinalIgnoreCase))
                ? previous
                : FilterAll;
            OnPropertyChanged(nameof(SelectedBorrowerFilter));
        }

        /// <summary>正常归还：每条明细灭失份数为 0。异常归还：任意明细灭失份数大于 0。</summary>
        private bool MatchesReturnKindFilter(YearlyArchiveReturnRecord record)
        {
            if (string.Equals(_selectedReturnKindFilter, FilterAll, StringComparison.Ordinal))
            {
                return true;
            }

            bool abnormal = record.Items != null
                && ArchiveReturnDomainValues.HasAbnormalReturnItems(record.Items);
            if (string.Equals(_selectedReturnKindFilter, ReturnKindAbnormal, StringComparison.Ordinal))
            {
                return abnormal;
            }

            if (string.Equals(_selectedReturnKindFilter, ReturnKindNormal, StringComparison.Ordinal))
            {
                return !abnormal;
            }

            return true;
        }

        private bool MatchesBorrowerFilter(string? personName)
        {
            if (!ShowBorrowerFilter
                || string.Equals(_selectedBorrowerFilter, FilterAll, StringComparison.Ordinal))
            {
                return true;
            }

            return string.Equals(
                personName?.Trim(),
                _selectedBorrowerFilter.Trim(),
                StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>非资料管理员的待归还列表只保留本人借出。</summary>
        private static bool IsCurrentUserOutbound(YearlyArchiveOutboundRecord record, User user)
        {
            if (record.ApplicantUserId > 0)
            {
                return record.ApplicantUserId == user.Id;
            }

            return string.Equals(
                record.ApplicantName?.Trim(),
                user.RealName?.Trim(),
                StringComparison.OrdinalIgnoreCase);
        }

        private bool MatchesOutboundFilters(YearlyArchiveOutboundRecord record)
        {
            if (SelectedOutboundFilter == OutboundFilterOverdue
                && !IsOverdueOutbound(record))
            {
                return false;
            }

            if (!MatchesBorrowerFilter(record.ApplicantName))
            {
                return false;
            }

            return MatchesKeyword(
                SearchKeyword,
                record.OutboundNo,
                record.MaterialSummary,
                record.ApplicantName,
                record.ApplicantDept,
                record.ProjectName);
        }

        private bool MatchesListStage(YearlyArchiveReturnRecord record)
        {
            bool completed = record.Status == YearlyArchiveReturnRecord.Completed;
            return ListStage == ReturnListStage.Completed ? completed : !completed;
        }

        private bool MatchesReturnFilters(YearlyArchiveReturnRecord record)
        {
            if (!MatchesListStage(record))
            {
                return false;
            }

            if (ListStage == ReturnListStage.InProgress && SelectedReturnStatus != FilterAll)
            {
                if (string.Equals(
                        SelectedReturnStatus,
                        ApplicationWorkflowStatus.TextSignedUploaded,
                        StringComparison.Ordinal))
                {
                    if (record.Status != YearlyArchiveReturnRecord.SignedUploaded)
                    {
                        return false;
                    }
                }
                else if (!string.Equals(
                             ApplicationWorkflowStatus.ToDisplay(record.Status),
                             SelectedReturnStatus,
                             StringComparison.Ordinal)
                         && !string.Equals(record.StatusStr, SelectedReturnStatus, StringComparison.Ordinal))
                {
                    return false;
                }
            }

            if (!MatchesBorrowerFilter(record.BorrowerName))
            {
                return false;
            }

            if (!MatchesReturnKindFilter(record))
            {
                return false;
            }

            return MatchesKeyword(
                SearchKeyword,
                record.ReturnNo,
                record.SourceOutboundNo,
                record.BorrowerName,
                record.BorrowerDept,
                record.ProjectName,
                record.RegisteredByName,
                record.Reason,
                record.Remark);
        }

        private static bool IsOverdueOutbound(YearlyArchiveOutboundRecord record) =>
            ArchiveOutboundReturnSupport.IsOutboundOverdue(record, DateTime.Today);

        private static bool MatchesKeyword(string? keyword, params string?[] fields)
        {
            string trimmed = keyword?.Trim() ?? string.Empty;
            if (trimmed.Length == 0)
            {
                return true;
            }

            return fields.Any(field =>
                !string.IsNullOrWhiteSpace(field)
                && field.Contains(trimmed, StringComparison.OrdinalIgnoreCase));
        }

        private async Task StartReturnAsync()
        {
            var outbound = SelectedOutbound;
            var user = _userContextService.CurrentUser;
            if (outbound == null || user == null)
            {
                return;
            }

            IsBusy = true;
            try
            {
                var draft = await UsePageDbAsync(() => _returnService.CreateDraftFromOutboundAsync(outbound.Id, user));
                LoadEditing(draft);
            }
            catch (InvalidOperationException ex)
            {
                _dialogService.ShowError(ex.Message);
            }
            finally
            {
                IsBusy = false;
            }
        }

        private async Task ViewOutboundDetailAsync()
        {
            var outbound = SelectedOutbound;
            if (outbound == null)
            {
                return;
            }

            IsBusy = true;
            try
            {
                var record = await UsePageDbAsync(() => _outboundService.GetRecordAsync(outbound.Id));
                if (record == null)
                {
                    _dialogService.ShowError("未找到该出库单，可能已被删除。");
                    return;
                }

                var viewModel = new ArchiveReturnOutboundDetailViewModel(record);
                var window = new ArchiveReturnOutboundDetailWindow
                {
                    Owner = Application.Current.MainWindow,
                    DataContext = viewModel
                };
                window.ShowDialog();
            }
            catch (Exception ex)
            {
                _dialogService.ShowError("打开借出详情失败：" + ex.Message);
            }
            finally
            {
                IsBusy = false;
            }
        }

        private async Task OpenReturnAsync()
        {
            var selected = SelectedReturn;
            if (selected == null)
            {
                return;
            }

            IsBusy = true;
            try
            {
                var record = await UsePageDbAsync(() => _returnService.GetReturnAsync(selected.Id));
                if (record == null)
                {
                    _dialogService.ShowError("未找到该归还单，可能已被删除。");
                    return;
                }

                LoadEditing(record);
            }
            finally
            {
                IsBusy = false;
            }
        }

        private async Task SaveAsync(bool submitForRegistration)
        {
            if (EditingRecord == null)
            {
                return;
            }

            var user = _userContextService.CurrentUser;
            if (user == null)
            {
                return;
            }

            if (submitForRegistration)
            {
                var locationChangedItems = EditItems
                    .Where(row => string.Equals(
                        row.Source.ContainerStatusKind,
                        ArchiveReturnContainerAssessment.StatusLocationChanged,
                        StringComparison.Ordinal))
                    .ToList();
                if (locationChangedItems.Count > 0)
                {
                    string preview = string.Join(
                        "\n",
                        locationChangedItems.Take(5).Select(row =>
                            $"· {row.ItemName}：{row.StorageLocation} → {row.CurrentStorageLocation}"));
                    if (!_dialogService.ShowConfirm(
                            $"有 {locationChangedItems.Count} 条明细借出后盒位已变更，登记后办结将归入当前盒位：\n{preview}\n\n是否继续登记？",
                            "盒位已变确认"))
                    {
                        return;
                    }
                }

                var blocked = EditItems.Where(row => row.NeedsRehome && row.Source.RehomeTargetBoxId is null or <= 0).ToList();
                if (blocked.Count > 0)
                {
                    _dialogService.ShowError($"有 {blocked.Count} 条明细原盒已失效，请先点击「指定目标盒」后再登记。");
                    return;
                }
            }

            var request = new SaveReturnRequest
            {
                Record = EditingRecord,
                Items = EditItems.Select(item => item.Source).ToList(),
                SubmitForRegistration = submitForRegistration
            };

            IsBusy = true;
            try
            {
                var result = await UsePageDbAsync(() => _returnService.SaveReturnFlowAsync(request, user));
                if (!result.Success)
                {
                    _dialogService.ShowError(result.Message);
                    return;
                }

                _dialogService.ShowMessage(result.Message);
                await ReloadSavedRecordAsync(result.RecordId);
            }
            finally
            {
                IsBusy = false;
                await TryReloadListsAfterOperationAsync();
            }
        }

        private async Task AssignRehomeTargetAsync(ArchiveReturnItemEditRowViewModel? row)
        {
            if (row == null || EditingRecord == null || !IsEditable)
            {
                return;
            }

            var user = _userContextService.CurrentUser;
            if (user == null)
            {
                return;
            }

            IsBusy = true;
            try
            {
                // 未落库草稿先保存，以便写入 RehomeTargetBoxId
                if (EditingRecord.Id <= 0 || row.Source.Id <= 0)
                {
                    var saveResult = await UsePageDbAsync(() => _returnService.SaveReturnFlowAsync(
                        new SaveReturnRequest
                        {
                            Record = EditingRecord,
                            Items = EditItems.Select(item => item.Source).ToList(),
                            SubmitForRegistration = false
                        },
                        user));
                    if (!saveResult.Success)
                    {
                        _dialogService.ShowError(saveResult.Message);
                        return;
                    }

                    await ReloadSavedRecordAsync(saveResult.RecordId);
                    row = EditItems.FirstOrDefault(item => item.Source.FilingFactId == row.Source.FilingFactId
                        && item.Source.SourceOutboundItemId == row.Source.SourceOutboundItemId);
                    if (row == null || EditingRecord == null)
                    {
                        return;
                    }
                }

                var options = await UsePageDbAsync(() => _returnService.GetRehomeTargetOptionsAsync(row.Source.FilingFactId));
                if (options.Count == 0)
                {
                    _dialogService.ShowError("当前没有可用的在用档案盒，请先在迁档中新建空盒或并档后再归还。");
                    return;
                }

                var pickVm = new ArchiveReturnRehomeTargetPickViewModel(options);
                var dialog = new ArchiveReturnRehomeTargetPickDialog
                {
                    Owner = Application.Current.MainWindow,
                    DataContext = pickVm
                };
                if (dialog.ShowDialog() != true || pickVm.SelectedOption == null)
                {
                    return;
                }

                var result = await UsePageDbAsync(() => _returnService.AssignRehomeTargetBoxAsync(
                    EditingRecord.Id,
                    row.Source.Id,
                    pickVm.SelectedOption.BoxId,
                    user));
                if (!result.Success)
                {
                    _dialogService.ShowError(result.Message);
                    return;
                }

                _dialogService.ShowMessage(result.Message);
                await ReloadSavedRecordAsync(result.RecordId);
            }
            catch (Exception ex)
            {
                _dialogService.ShowError("指定归还目标盒失败：" + ex.Message);
            }
            finally
            {
                IsBusy = false;
            }
        }

        private async Task ApproveAsync()
        {
            if (EditingRecord is not { } record || record.Id <= 0)
            {
                return;
            }

            var user = _userContextService.CurrentUser;
            if (user == null)
            {
                return;
            }

            if (string.IsNullOrWhiteSpace(DeptHead) && (_approvalChain?.DeptHead.IsEnabled ?? true))
            {
                _dialogService.ShowMessage("请填写部门审核。");
                return;
            }

            if (_approvalChain != null)
            {
                var probe = new YearlyArchiveReturnRecord
                {
                    DeptHead = DeptHead,
                    ArchiveRoomHead = ArchiveRoomHead,
                    ProductionHead = ProductionHeadName,
                    ArchiveDeputyPresident = ArchiveDeputyPresidentName,
                    ProductionVicePresident = ProductionVicePresidentName
                };
                var missing = ApprovalChainApplySupport.CollectMissingSignerErrors(
                    _approvalChain,
                    nodeKey => ApprovalChainApplySupport.ReadReturnSigner(probe, nodeKey));
                if (missing.Count > 0)
                {
                    _dialogService.ShowMessage(string.Join(Environment.NewLine, missing));
                    return;
                }
            }
            else if (HasAbnormalReturnItems && string.IsNullOrWhiteSpace(ArchiveRoomHead))
            {
                _dialogService.ShowMessage("存在灭失时请填写资料室负责人。");
                return;
            }

            if (!_dialogService.ShowConfirm($"确认审批通过归还单 {record.ReturnNo}？", "审批确认"))
            {
                return;
            }

            IsBusy = true;
            try
            {
                var result = await UsePageDbAsync(() => _returnService.ApproveReturnFlowAsync(record.Id, user, BuildApprovalInput()));
                if (!result.Success)
                {
                    _dialogService.ShowError(result.Message);
                    return;
                }

                _dialogService.ShowMessage(result.Message);
                await ReloadSavedRecordAsync(result.RecordId);
            }
            finally
            {
                IsBusy = false;
                await TryReloadListsAfterOperationAsync();
            }
        }

        private async Task ConfirmHandoverAsync()
        {
            if (EditingRecord is not { } record || record.Id <= 0)
            {
                return;
            }

            var user = _userContextService.CurrentUser;
            if (user == null)
            {
                return;
            }

            if (string.IsNullOrWhiteSpace(HandoverAdmin))
            {
                _dialogService.ShowMessage("请填写办理交接人（资料管理员）。");
                return;
            }

            if (!HandoverDate.HasValue)
            {
                _dialogService.ShowMessage("请填写办理交接日期。");
                return;
            }

            if (!_dialogService.ShowConfirm($"确认归还单 {record.ReturnNo} 已完成实物交接？", "实物交接确认"))
            {
                return;
            }

            IsBusy = true;
            try
            {
                var result = await UsePageDbAsync(() => _returnService.ConfirmHandoverFlowAsync(record.Id, user, BuildHandoverInput()));
                if (!result.Success)
                {
                    _dialogService.ShowError(result.Message);
                    return;
                }

                _dialogService.ShowMessage(result.Message);
                await ReloadSavedRecordAsync(result.RecordId);
            }
            finally
            {
                IsBusy = false;
                await TryReloadListsAfterOperationAsync();
            }
        }

        private async Task CompleteAsync()
        {
            if (EditingRecord is not { } record || record.Id <= 0)
            {
                return;
            }

            var user = _userContextService.CurrentUser;
            if (user == null)
            {
                return;
            }

            if (!CanComplete)
            {
                _dialogService.ShowMessage(
                    record.SignedAttachmentUploaded && record.PrintCount <= 0
                        ? "请先打印交接单，再确认办结。"
                        : "请先上传签批交接单并打印交接单，再确认办结。");
                return;
            }

            string confirmMessage =
                $"确认办结归还单 {record.ReturnNo}？办结后将冲销出库提档对资料台账的影响，且不可撤销。";
            if (HasAbnormalReturnItems)
            {
                confirmMessage +=
                    "\n\n若灭失导致档口内档案盒变为空盒，办结后请资料管理员对空档案盒进行物理处置（取走、合并或注销）。";
            }

            if (!_dialogService.ShowConfirm(confirmMessage, "办结确认"))
            {
                return;
            }

            IsBusy = true;
            try
            {
                var result = await UsePageDbAsync(() => _returnService.CompleteReturnFlowAsync(record.Id, user));
                if (!result.Success)
                {
                    _dialogService.ShowError(result.Message);
                    return;
                }

                _dialogService.ShowMessage(result.Message);
                await ReloadSavedRecordAsync(result.RecordId);
            }
            finally
            {
                IsBusy = false;
                await TryReloadListsAfterOperationAsync();
            }
        }

        private async Task VoidAsync()
        {
            if (EditingRecord is not { } record || record.Id <= 0)
            {
                return;
            }

            var user = _userContextService.CurrentUser;
            if (user == null)
            {
                return;
            }

            if (!_dialogService.ShowConfirm($"确认{VoidActionText}归还单 {record.ReturnNo}？", $"{VoidActionText}确认"))
            {
                return;
            }

            IsBusy = true;
            try
            {
                var result = await UsePageDbAsync(() => _returnService.VoidReturnFlowAsync(record.Id, null, user));
                if (!result.Success)
                {
                    _dialogService.ShowError(result.Message);
                    return;
                }

                _dialogService.ShowMessage(result.Message);
                CancelEdit();
            }
            finally
            {
                IsBusy = false;
                await TryReloadListsAfterOperationAsync();
            }
        }

        private async Task ReloadSavedRecordAsync(int recordId)
        {
            if (!_isActive)
            {
                return;
            }

            int targetId = recordId > 0 ? recordId : EditingRecord?.Id ?? 0;
            if (targetId <= 0)
            {
                return;
            }

            var reloaded = await UsePageDbAsync(() => _returnService.GetReturnAsync(targetId));
            if (reloaded != null)
            {
                LoadEditing(reloaded);
                await WaitForEditingSideEffectsAsync().ConfigureAwait(true);
            }
        }

        private async Task TryReloadListsAfterOperationAsync()
        {
            if (!_isActive)
            {
                return;
            }

            var user = _userContextService.CurrentUser;
            if (user == null || SelectedYear <= 0)
            {
                return;
            }

            await ReloadListsAsync(user);
        }

        private void LoadEditing(YearlyArchiveReturnRecord record)
        {
            EditItems.Clear();
            foreach (var item in record.Items)
            {
                var row = new ArchiveReturnItemEditRowViewModel(item);
                row.ReturnCopyCountsChanged += (_, _) => OnReturnCopyCountsChanged();
                EditItems.Add(row);
            }

            EditingRecord = record;
            EditHeader = $"归还单 {record.ReturnNo}　源出库单 {record.SourceOutboundNo}　借出人 {record.BorrowerName}　状态 {record.StatusStr}";
            OnPropertyChanged(nameof(LossDescription));
            int generation = Interlocked.Increment(ref _editingLoadGeneration);
            _editingSideEffectsTask = LoadEditingSideEffectsAsync(record, generation);
            NotifyEditCommandStates();
        }

        /// <summary>
        /// 编辑区后台加载与列表刷新共用页面级数据库上下文，列表刷新前必须等它结束。
        /// </summary>
        private async Task WaitForEditingSideEffectsAsync()
        {
            Task task;
            do
            {
                task = _editingSideEffectsTask;
                try
                {
                    await task.ConfigureAwait(true);
                }
                catch (Exception)
                {
                    // 编辑区加载失败已在内部提示，不阻断后续列表刷新。
                }
            }
            while (!ReferenceEquals(task, _editingSideEffectsTask));
        }

        /// <summary>
        /// 归还页编辑区后台加载与列表刷新、提交保存共用页面级数据库上下文，必须排队执行。
        /// </summary>
        private async Task UsePageDbAsync(Func<Task> action)
        {
            await _editingDbGate.WaitAsync().ConfigureAwait(true);
            try
            {
                await action().ConfigureAwait(true);
            }
            finally
            {
                _editingDbGate.Release();
            }
        }

        /// <summary>
        /// 归还页编辑区后台加载与列表刷新、提交保存共用页面级数据库上下文，必须排队执行。
        /// </summary>
        private async Task<T> UsePageDbAsync<T>(Func<Task<T>> action)
        {
            await _editingDbGate.WaitAsync().ConfigureAwait(true);
            try
            {
                return await action().ConfigureAwait(true);
            }
            finally
            {
                _editingDbGate.Release();
            }
        }

        /// <summary>
        /// 打开编辑时顺序加载审批字段与附件，避免并行打同一页面级 DbContext。
        /// </summary>
        private async Task LoadEditingSideEffectsAsync(YearlyArchiveReturnRecord record, int generation)
        {
            await _editingDbGate.WaitAsync().ConfigureAwait(true);
            try
            {
                if (generation != Volatile.Read(ref _editingLoadGeneration) || !_isActive)
                {
                    return;
                }

                await LoadApprovalFormFieldsAsync(record).ConfigureAwait(true);
                if (generation != Volatile.Read(ref _editingLoadGeneration) || !_isActive)
                {
                    return;
                }

                await LoadAttachmentsAsync(record.Id).ConfigureAwait(true);
            }
            catch (Exception ex)
            {
                if (generation != Volatile.Read(ref _editingLoadGeneration) || !_isActive)
                {
                    return;
                }

                _dialogService.ShowError("加载归还单编辑信息失败：" + ex.GetBaseException().Message);
            }
            finally
            {
                _editingDbGate.Release();
            }
        }

        private void OnReturnCopyCountsChanged()
        {
            OnPropertyChanged(nameof(HasAbnormalReturnItems));
            OnPropertyChanged(nameof(ShowAbnormalReturnPanel));
            OnPropertyChanged(nameof(CanComplete));
            OnPropertyChanged(nameof(CanPrintHandoverSheet));
            OnPropertyChanged(nameof(ApproveHintText));
            RefreshAbnormalFlowHint();
            RefreshWorkflowHint();
            NotifyShellAliasPropertiesChanged();

            if (IsAdminWorkbenchMode && EditingRecord is { } editingRecord)
            {
                _ = SyncApprovalSignersForLossStateAsync(editingRecord);
            }
        }

        private async Task LoadAttachmentsAsync(int recordId)
        {
            if (!_isActive)
            {
                return;
            }

            SignedAttachments.Clear();
            OtherAttachments.Clear();
            SelectedSignedAttachment = null;

            if (recordId <= 0)
            {
                RefreshAbnormalFlowHint();
                RefreshWorkflowHint();
                return;
            }

            var attachments = await _returnService.GetAttachmentsAsync(recordId);
            ApprovalAttachmentPolicySupport.Partition(
                ApprovalAttachmentPolicySupport.Get(ApprovalWorkflowBusinessTypes.YearlyArchiveReturn),
                attachments.Where(a =>
                {
                    string c = a.FileCategory?.Trim() ?? string.Empty;
                    return string.Equals(c, ArchiveReturnDomainValues.AttachmentKindSignedHandover, StringComparison.Ordinal)
                        || string.Equals(c, ArchiveReturnDomainValues.AttachmentKindOther, StringComparison.Ordinal);
                }),
                all: null,
                SignedAttachments,
                photos: null,
                proof: null,
                OtherAttachments);

            RefreshAbnormalFlowHint();
            RefreshWorkflowHint();
        }

        private void RefreshAbnormalFlowHint()
        {
            if (!ShowAbnormalReturnPanel)
            {
                AbnormalFlowHint = string.Empty;
                return;
            }

            // 灭失说明写入签批交接单，不再单独上传灭失情况表。
            AbnormalFlowHint = ShowApplicationActions
                ? (IsEditable
                    ? "本单存在灭失份数：请填写灭失具体情况（将写入签批交接单），打印并完成线下签字后提交；签批交接单扫描件由资料管理员上传。"
                    : "本单存在灭失份数：请打印签批交接单完成线下签字；签批交接单扫描件由资料管理员上传。")
                : "本单存在灭失份数：灭失说明已体现在签批交接单中，请核对明细与本单启用的审核审批人后办理审批与交接。";
        }

        private void NotifyEditCommandStates()
        {
            OnPropertyChanged(nameof(IsEditable));
            OnPropertyChanged(nameof(CanSaveDraft));
            OnPropertyChanged(nameof(CanSubmit));
            OnPropertyChanged(nameof(CanApprove));
            OnPropertyChanged(nameof(CanConfirmHandover));
            OnPropertyChanged(nameof(CanUploadSignedAttachment));
            OnPropertyChanged(nameof(CanSupplementOtherAttachments));
            OnPropertyChanged(nameof(CanDeleteSignedAttachment));
            OnPropertyChanged(nameof(CanComplete));
            OnPropertyChanged(nameof(CanVoid));
            OnPropertyChanged(nameof(CanPrintSignedHandoverOnApplication));
            OnPropertyChanged(nameof(CanPrintHandoverSheet));
            OnPropertyChanged(nameof(ShowAbnormalReturnPanel));
            OnPropertyChanged(nameof(HasAbnormalReturnItems));
            OnPropertyChanged(nameof(ShowApplicationActions));
            OnPropertyChanged(nameof(ShowApprovalActions));
            OnPropertyChanged(nameof(ShowApprovalEditorPanel));
            OnPropertyChanged(nameof(ShowOutboundCandidatesPanel));
            OnPropertyChanged(nameof(ShowStartReturnButton));
            OnPropertyChanged(nameof(CanStartReturn));
            OnPropertyChanged(nameof(ApproveHintText));
            OnPropertyChanged(nameof(ConfirmHandoverHintText));
            NotifyShellAliasPropertiesChanged();
            OnPropertyChanged(nameof(UploadHintText));
            OnPropertyChanged(nameof(CompleteHintText));
            RefreshAbnormalFlowHint();
            RefreshWorkflowHint();
            CommandManager.InvalidateRequerySuggested();
        }

        private void CancelEdit()
        {
            EditItems.Clear();
            SignedAttachments.Clear();
            SelectedSignedAttachment = null;
            EditingRecord = null;
            EditHeader = string.Empty;
            AbnormalFlowHint = string.Empty;
            WorkflowHintText = string.Empty;
            NotifyEditCommandStates();
        }
    }
}
