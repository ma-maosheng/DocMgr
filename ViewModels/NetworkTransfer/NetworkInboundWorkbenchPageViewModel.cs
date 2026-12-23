using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Input;
using DocMgr.Models.NetworkTransfer;
using DocMgr.Models.Shared;
using DocMgr.Models.SystemSettings;
using DocMgr.Services.Interfaces;
using DocMgr.Services.YearlyArchive;
using DocMgr.ViewModels.Base;
using DocMgr.ViewModels.YearlyArchive;
using DocMgr.Views.Shared;

namespace DocMgr.ViewModels.NetworkTransfer
{
    /// <summary>
    /// 入网申请/审批列表工作台。
    /// </summary>
    public sealed class NetworkInboundWorkbenchPageViewModel : ViewModelBase
    {
        public const string PendingInProgressStatus = "进行中（待办结前）";
        private const string AllApplicantsText = "全部申请人";

        private readonly INetworkTransferService _service;
        private readonly IDialogService _dialogService;
        private readonly IUserContextService _userContextService;
        private readonly NetworkTransferWorkspaceMode _mode;
        private readonly List<NetworkInboundRecord> _allRecords = new();
        private readonly int _initialRecordId;
        private bool _isInitialized;
        private bool _isUpdatingFilters;
        private bool _isApplicantPopupOpen;
        private int _applyYear = DateTime.Today.Year;
        private string _searchKeyword = string.Empty;
        private string _selectedStatus = "全部";
        private NetworkInboundRecord? _selectedRecord;

        public NetworkInboundWorkbenchPageViewModel(
            INetworkTransferService service,
            IDialogService dialogService,
            IUserContextService userContextService,
            NetworkTransferWorkspaceMode mode,
            int initialRecordId = 0)
        {
            _service = service;
            _dialogService = dialogService;
            _userContextService = userContextService;
            _mode = mode;
            _initialRecordId = initialRecordId;

            RefreshCommand = new RelayCommand(async _ => await RefreshAsync());
            SearchCommand = new RelayCommand(async _ => await RefreshAsync());
            AddCommand = new RelayCommand(async _ => await AddAsync(), _ => CanAdd);
            OpenCommand = new RelayCommand(async _ => await OpenAsync(), _ => SelectedRecord != null);
            WithdrawCommand = new RelayCommand(async _ => await WithdrawAsync(), _ => CanWithdrawSelected);
        }

        public bool IsApplicationMode => _mode == NetworkTransferWorkspaceMode.Application;

        public bool IsApprovalMode => _mode == NetworkTransferWorkspaceMode.Approval;

        public string PageTitle => IsApplicationMode ? "入网申请" : "入网办理";

        /// <summary>资料管理员打开申请页时提供申请人多选。</summary>
        public bool ShowApplicantFilter =>
            IsApplicationMode
            && ArchiveRegisterBusinessRules.IsArchiveAdminUser(_userContextService.CurrentUser);

        public ObservableCollection<NetworkInboundRecord> Records { get; } = new();

        public ObservableCollection<ArchiveRegisterFilterOptionViewModel> ApplicantOptions { get; } = new();

        public ObservableCollection<int> ApplyYears { get; } = new();

        public ObservableCollection<string> StatusOptions { get; } = new();

        public string SearchKeyword
        {
            get => _searchKeyword;
            set => SetProperty(ref _searchKeyword, value);
        }

        public int ApplyYear
        {
            get => _applyYear;
            set
            {
                if (SetProperty(ref _applyYear, value) && _isInitialized)
                {
                    UpdateApplicantOptions();
                    ApplyFilters();
                }
            }
        }

        public bool IsApplicantPopupOpen
        {
            get => _isApplicantPopupOpen;
            set => SetProperty(ref _isApplicantPopupOpen, value);
        }

        public bool IsAllApplicantsSelected
        {
            get => ApplicantOptions.Count == 0 || ApplicantOptions.All(item => item.IsSelected);
            set
            {
                if (value)
                {
                    SetAllApplicantSelections(true);
                }
            }
        }

        public string SelectedApplicantSummary
        {
            get
            {
                var selectedApplicants = ApplicantOptions
                    .Where(item => item.IsSelected)
                    .Select(item => item.Label)
                    .ToList();

                return selectedApplicants.Count == 0 || selectedApplicants.Count == ApplicantOptions.Count
                    ? AllApplicantsText
                    : string.Join("、", selectedApplicants);
            }
        }

        public string SelectedStatus
        {
            get => _selectedStatus;
            set
            {
                if (SetProperty(ref _selectedStatus, value) && _isInitialized)
                {
                    ApplyFilters();
                }
            }
        }

        public NetworkInboundRecord? SelectedRecord
        {
            get => _selectedRecord;
            set
            {
                if (SetProperty(ref _selectedRecord, value))
                {
                    CommandManager.InvalidateRequerySuggested();
                }
            }
        }

        private bool CanAdd =>
            IsApplicationMode
            && OfflineApprovalPermissionSupport.CanCreateDraft(
                _userContextService.CurrentUser,
                ApprovalWorkflowBusinessTypes.NetworkInbound);

        private bool CanWithdrawSelected
        {
            get
            {
                if (!IsApplicationMode || SelectedRecord == null)
                {
                    return false;
                }

                var user = _userContextService.CurrentUser;
                bool isOwnerApplicant = user != null
                    && OfflineApprovalPermissionSupport.CanApplicantOperate(user)
                    && SelectedRecord.ApplicantUserId == user.Id;
                return ApplicationListActionSupport.CanApplicantWithdraw(
                    SelectedRecord.Status,
                    isOwnerApplicant);
            }
        }

        public RelayCommand RefreshCommand { get; }
        public RelayCommand SearchCommand { get; }
        public RelayCommand AddCommand { get; }
        public RelayCommand OpenCommand { get; }
        public RelayCommand WithdrawCommand { get; }

        public async Task InitializeAsync()
        {
            if (_isInitialized)
            {
                ApplyFilters();
                return;
            }

            StatusOptions.Clear();
            StatusOptions.Add("全部");
            StatusOptions.Add(PendingInProgressStatus);
            foreach (var option in ApplicationWorkflowStatus.AllOptions)
            {
                StatusOptions.Add(option.Label);
            }

            ApplyYears.Clear();
            int currentYear = DateTime.Today.Year;
            for (int year = currentYear; year >= currentYear - 5; year--)
            {
                ApplyYears.Add(year);
            }

            if (IsApprovalMode)
            {
                _selectedStatus = PendingInProgressStatus;
                OnPropertyChanged(nameof(SelectedStatus));
            }

            await RefreshAsync();
            _isInitialized = true;

            if (_initialRecordId > 0)
            {
                SelectedRecord = Records.FirstOrDefault(item => item.Id == _initialRecordId)
                    ?? _allRecords.FirstOrDefault(item => item.Id == _initialRecordId);
                if (SelectedRecord != null)
                {
                    await OpenAsync();
                }
            }
        }

        private async Task RefreshAsync()
        {
            try
            {
                int? selectedId = SelectedRecord?.Id;
                string? keyword = string.IsNullOrWhiteSpace(SearchKeyword) ? null : SearchKeyword.Trim();
                var list = await _service.SearchInboundRecordsAsync(keyword, status: null, applyYear: null);
                _allRecords.Clear();
                _allRecords.AddRange(list);
                UpdateApplicantOptions();
                ApplyFilters();
                if (selectedId.HasValue)
                {
                    SelectedRecord = Records.FirstOrDefault(item => item.Id == selectedId.Value);
                }
            }
            catch (Exception ex)
            {
                _dialogService.ShowError(ex.Message);
            }
        }

        private void ApplyFilters()
        {
            IEnumerable<NetworkInboundRecord> query = _allRecords.Where(item => item.ApplyTime.Year == ApplyYear);

            if (IsApplicationMode
                && !ArchiveRegisterBusinessRules.IsArchiveAdminUser(_userContextService.CurrentUser)
                && _userContextService.CurrentUser != null)
            {
                int userId = _userContextService.CurrentUser.Id;
                query = query.Where(item => item.ApplicantUserId == userId);
            }

            if (ShowApplicantFilter)
            {
                var selectedApplicants = ApplicantOptions
                    .Where(item => item.IsSelected)
                    .Select(item => item.Label)
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);
                query = query.Where(item =>
                    selectedApplicants.Count == 0
                    || selectedApplicants.Contains(item.ApplicantName?.Trim() ?? string.Empty));
            }

            if (string.Equals(SelectedStatus, PendingInProgressStatus, StringComparison.Ordinal))
            {
                query = query.Where(item =>
                    item.Status is NetworkInboundRecord.StatusSubmitted
                        or NetworkInboundRecord.StatusApproved
                        or NetworkInboundRecord.StatusSignedUploaded);
            }
            else if (!string.Equals(SelectedStatus, "全部", StringComparison.Ordinal)
                     && !string.IsNullOrWhiteSpace(SelectedStatus))
            {
                var matched = ApplicationWorkflowStatus.AllOptions
                    .FirstOrDefault(item => string.Equals(item.Label, SelectedStatus, StringComparison.Ordinal));
                if (!string.IsNullOrWhiteSpace(matched.Label))
                {
                    query = query.Where(item => item.Status == matched.Value);
                }
            }

            Records.Clear();
            foreach (var item in query.OrderByDescending(r => r.ApplyTime).ThenByDescending(r => r.Id))
            {
                Records.Add(item);
            }

            CommandManager.InvalidateRequerySuggested();
        }

        private void UpdateApplicantOptions()
        {
            if (!ShowApplicantFilter)
            {
                foreach (var option in ApplicantOptions)
                {
                    option.PropertyChanged -= OnApplicantOptionPropertyChanged;
                }

                ApplicantOptions.Clear();
                return;
            }

            var selectedApplicants = ApplicantOptions
                .Where(item => item.IsSelected)
                .Select(item => item.Label)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            foreach (var option in ApplicantOptions)
            {
                option.PropertyChanged -= OnApplicantOptionPropertyChanged;
            }

            var applicants = _allRecords
                .Where(item => item.ApplyTime.Year == ApplyYear)
                .Where(item => !string.IsNullOrWhiteSpace(item.ApplicantName))
                .Select(item => item.ApplicantName.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(item => item, StringComparer.CurrentCulture)
                .ToList();

            bool selectAll = selectedApplicants.Count == 0 || selectedApplicants.Count == ApplicantOptions.Count;

            ApplicantOptions.Clear();
            foreach (var applicant in applicants)
            {
                var option = new ArchiveRegisterFilterOptionViewModel(applicant, selectAll || selectedApplicants.Contains(applicant));
                option.PropertyChanged += OnApplicantOptionPropertyChanged;
                ApplicantOptions.Add(option);
            }

            OnPropertyChanged(nameof(IsAllApplicantsSelected));
            OnPropertyChanged(nameof(SelectedApplicantSummary));
        }

        private void OnApplicantOptionPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName != nameof(ArchiveRegisterFilterOptionViewModel.IsSelected))
            {
                return;
            }

            OnPropertyChanged(nameof(IsAllApplicantsSelected));
            OnPropertyChanged(nameof(SelectedApplicantSummary));

            if (_isInitialized && !_isUpdatingFilters)
            {
                ApplyFilters();
            }
        }

        private void SetAllApplicantSelections(bool isSelected)
        {
            _isUpdatingFilters = true;
            foreach (var option in ApplicantOptions)
            {
                option.IsSelected = isSelected;
            }

            _isUpdatingFilters = false;

            OnPropertyChanged(nameof(IsAllApplicantsSelected));
            OnPropertyChanged(nameof(SelectedApplicantSummary));

            if (_isInitialized)
            {
                ApplyFilters();
            }
        }

        private async Task AddAsync()
        {
            var draft = new NetworkInboundRecord
            {
                ApplyTime = DateTime.Now,
                ApplicantName = _userContextService.CurrentUser?.RealName?.Trim() ?? string.Empty,
                ApplicantDept = _userContextService.CurrentUser?.Department?.Trim() ?? string.Empty,
                SourceKind = NetworkTransferDomainValues.SourceKindExternalOfflineInternal,
                Status = NetworkInboundRecord.StatusDraft
            };

            if (_dialogService.ShowNetworkInboundEditDialog(draft, _mode))
            {
                await RefreshAsync();
            }
        }

        private async Task OpenAsync()
        {
            if (SelectedRecord == null)
            {
                return;
            }

            var latest = await _service.GetInboundByIdAsync(SelectedRecord.Id);
            if (latest == null)
            {
                _dialogService.ShowError("未找到入网申请单。");
                await RefreshAsync();
                return;
            }

            if (_dialogService.ShowNetworkInboundEditDialog(latest, _mode))
            {
                await RefreshAsync();
            }
        }

        private async Task WithdrawAsync()
        {
            if (SelectedRecord == null)
            {
                return;
            }

            try
            {
                if (!_dialogService.ShowConfirm($"确认撤回作废入网单【{SelectedRecord.InboundNo}】？"))
                {
                    return;
                }

                await _service.WithdrawInboundAsync(
                    SelectedRecord.Id,
                    null,
                    _userContextService.CurrentUser
                        ?? throw new InvalidOperationException("当前用户无效。"));
                await RefreshAsync();
                _dialogService.ShowMessage("已撤回作废。");
            }
            catch (Exception ex)
            {
                _dialogService.ShowError(ex.Message);
            }
        }
    }
}
