using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Windows;
using DocMgr.Models.Shared;
using DocMgr.Models.SystemSettings;
using DocMgr.Services.Interfaces;
using DocMgr.ViewModels.Base;
using DocMgr.Views.Shared;

namespace DocMgr.ViewModels.HardDiskMedia
{
    /// <summary>
    /// 硬盘介质审批办理页 ViewModel。
    /// </summary>
    public class HardDiskMediaApprovalPageViewModel : ViewModelBase
    {
        private const string AllStatusesText = "全部";
        private const string AllApplicantsText = "全部申请人";

        private readonly IHardDiskMediaService _hardDiskMediaService;
        private readonly IDialogService _dialogService;
        private readonly IUserContextService _userContextService;
        private readonly IBusinessLogicSettingsService _businessLogicSettingsService;
        private readonly List<HardDiskMediaApplication> _allApplications = new();

        private bool _isInitialized;
        private bool _isUpdatingFilters;
        private bool _isApplicantPopupOpen;
        private bool _matchAllYears;
        private bool? _signedAttachmentUploadedFilter;
        private int _applicationYear = DateTime.Today.Year;
        private string _selectedStatus = AllStatusesText;
        private int? _pendingSelectionApplicationId;
        private HardDiskMediaApplication? _selectedApplication;
        private string _applicationOverdueSettingCode = ApplicationOverdueDomainValues.Default;

        public HardDiskMediaApprovalPageViewModel(
            IHardDiskMediaService hardDiskMediaService,
            IDialogService dialogService,
            IUserContextService userContextService,
            IBusinessLogicSettingsService businessLogicSettingsService)
        {
            _hardDiskMediaService = hardDiskMediaService;
            _dialogService = dialogService;
            _userContextService = userContextService;
            _businessLogicSettingsService = businessLogicSettingsService;

            RefreshCommand = new RelayCommand(async _ => await RefreshAsync());
            SearchCommand = new RelayCommand(_ => ApplyApplicationFilters());
            ViewApplicationCommand = new RelayCommand(_ => ViewApplication(), _ => CanViewApplication());
            ApproveCommand = new RelayCommand(async _ => await ApproveAsync(), _ => CanApprove());
            ForceWithdrawCommand = new RelayCommand(async _ => await ForceWithdrawAsync(), _ => CanForceWithdraw());
        }

        public ObservableCollection<HardDiskMediaApplication> Applications { get; } = new();
        public ObservableCollection<string> StatusOptions { get; } = new();
        public ObservableCollection<HardDiskMediaStatusOptionViewModel> ApplicantOptions { get; } = new();
        public ObservableCollection<int> ApplicationYears { get; } = new() { DateTime.Today.Year };

        public int ApplicationYear
        {
            get => _applicationYear;
            set
            {
                if (SetProperty(ref _applicationYear, value))
                {
                    if (_isInitialized && !_isUpdatingFilters)
                    {
                        _matchAllYears = false;
                        ApplyApplicationFilters();
                    }
                }
            }
        }

        public bool IsApplicantPopupOpen
        {
            get => _isApplicantPopupOpen;
            set => SetProperty(ref _isApplicantPopupOpen, value);
        }

        public string SelectedStatus
        {
            get => _selectedStatus;
            set
            {
                if (SetProperty(ref _selectedStatus, value) && _isInitialized && !_isUpdatingFilters)
                {
                    ApplyApplicationFilters();
                }
            }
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

        public HardDiskMediaApplication? SelectedApplication
        {
            get => _selectedApplication;
            set
            {
                if (SetProperty(ref _selectedApplication, value))
                {
                    System.Windows.Input.CommandManager.InvalidateRequerySuggested();
                }
            }
        }

        public RelayCommand RefreshCommand { get; }

        public RelayCommand SearchCommand { get; }

        private string _searchKeyword = string.Empty;

        /// <summary>在已加载的本页列表中筛选单号、硬盘编号、申请人、去向。</summary>
        public string SearchKeyword
        {
            get => _searchKeyword;
            set => SetProperty(ref _searchKeyword, value);
        }

        public RelayCommand ViewApplicationCommand { get; }

        public RelayCommand ApproveCommand { get; }

        public RelayCommand ForceWithdrawCommand { get; }

        public async Task InitializeAsync(
            int? initialApplicationId = null,
            string? initialStatusLabel = null,
            bool? signedAttachmentUploadedFilter = null,
            bool matchAllYears = false)
        {
            if (initialApplicationId.HasValue)
            {
                _pendingSelectionApplicationId = initialApplicationId.Value;
            }

            _signedAttachmentUploadedFilter = signedAttachmentUploadedFilter;
            _matchAllYears = matchAllYears;

            if (_isInitialized)
            {
                ApplyInitialStatusFilter(initialStatusLabel);
                ApplyApplicationFilters(initialApplicationId);
                return;
            }

            await LoadStatusOptionsAsync();
            ApplyInitialStatusFilter(initialStatusLabel);
            await LoadApplicationsAsync();
            _isInitialized = true;
        }

        private void ApplyInitialStatusFilter(string? initialStatusLabel)
        {
            if (string.IsNullOrWhiteSpace(initialStatusLabel) || StatusOptions.Count == 0)
            {
                return;
            }

            string target = initialStatusLabel.Trim();
            if (!StatusOptions.Contains(target))
            {
                return;
            }

            _isUpdatingFilters = true;
            try
            {
                _selectedStatus = target;
            }
            finally
            {
                _isUpdatingFilters = false;
            }

            OnPropertyChanged(nameof(SelectedStatus));
        }

        private Task LoadStatusOptionsAsync()
        {
            var statuses = ApplicationWorkflowStatus.AllOptions.Select(item => item.Label).ToList();
            HardDiskMediaApplicationViewModelHelper.ResetOptions(StatusOptions, statuses);
            if (!StatusOptions.Contains(_selectedStatus))
            {
                _selectedStatus = AllStatusesText;
            }

            OnPropertyChanged(nameof(SelectedStatus));
            return Task.CompletedTask;
        }

        private async Task LoadApplicationsAsync()
        {
            try
            {
                _applicationOverdueSettingCode = await _businessLogicSettingsService.GetApplicationOverdueSettingCodeAsync();

                int? selectedId = SelectedApplication?.Id;
                var items = (await _hardDiskMediaService.SearchApplicationsAsync(null, null, null))
                    .Where(item => !IsRegistrationWithoutApprovalType(item.ApplicationType))
                    .ToList();

                _allApplications.Clear();
                _allApplications.AddRange(items);

                UpdateYearOptions();
                UpdateApplicantOptions();
                ApplyApplicationFilters(selectedId);
            }
            catch (System.InvalidOperationException ex)
            {
                _dialogService.ShowError(ex.Message);
            }
        }

        private async Task RefreshAsync()
        {
            await LoadApplicationsAsync();
        }

        private void ViewApplication()
        {
            if (SelectedApplication == null)
            {
                return;
            }

            var viewModel = HardDiskMediaApplicationViewModelHelper.CloneApplication(SelectedApplication);
            _dialogService.ShowHardDiskMediaApplicationViewDialog(viewModel);
        }

        private async Task ApproveAsync()
        {
            if (SelectedApplication == null)
            {
                return;
            }

            var editable = HardDiskMediaApplicationViewModelHelper.CloneApplication(SelectedApplication);
            await OpenAndReopenApprovalDialogAsync(editable);
        }

        private async Task OpenAndReopenApprovalDialogAsync(HardDiskMediaApplication application)
        {
            while (_dialogService.ShowHardDiskMediaApprovalEditDialog(application, _userContextService.CurrentUser, out _))
            {
                await RefreshAsync();

                if (application.Id <= 0)
                {
                    continue;
                }

                var latest = Applications.FirstOrDefault(item => item.Id == application.Id);
                if (latest == null)
                {
                    continue;
                }

                SelectedApplication = latest;
                application = HardDiskMediaApplicationViewModelHelper.CloneApplication(latest);
            }
        }

        private async Task ForceWithdrawAsync()
        {
            var result = await _hardDiskMediaService.ForceWithdrawApplicationAsync(SelectedApplication, _userContextService.CurrentUser, null);
            await HandleFlowResultAsync(result);
        }

        private async Task UploadSignedAttachmentAsync()
        {
            if (SelectedApplication == null)
            {
                return;
            }

            var filePath = _dialogService.OpenFileDialog(SystemAttachmentUploadSupport.OpenFileDialogFilter, "选择签字件附件");
            if (string.IsNullOrWhiteSpace(filePath))
            {
                return;
            }

            try
            {
                var fileInfo = new FileInfo(filePath);
                var fileContent = await File.ReadAllBytesAsync(filePath);
                var result = await _hardDiskMediaService.UploadSignedAttachmentAsync(SelectedApplication, _userContextService.CurrentUser, fileInfo.Name, fileInfo.Extension, fileInfo.Length, fileContent);
                if (!result.Success)
                {
                    _dialogService.ShowMessage(result.Message);
                    return;
                }

                await RefreshAsync();
                _dialogService.ShowMessage(result.Message);
            }
            catch (IOException ex)
            {
                _dialogService.ShowError($"读取附件失败：{ex.Message}");
            }
        }

        private async Task PrintAsync()
        {
            try
            {
                var data = await _hardDiskMediaService.BuildPrintDataAsync(SelectedApplication);
                var document = HardDiskMediaPrintDocumentFactory.Create(data);
                var previewWindow = new PrintPreviewWindow(document)
                {
                    Owner = Application.Current.MainWindow
                };

                await _hardDiskMediaService.MarkApplicationPrintedAsync(SelectedApplication);
                await RefreshAsync();
                previewWindow.ShowDialog();
            }
            catch (System.InvalidOperationException ex)
            {
                _dialogService.ShowError(ex.Message);
            }
        }

        private async Task HandleFlowResultAsync(HardDiskMediaFlowResult result)
        {
            _dialogService.ShowMessage(result.Message);
            if (!result.Success)
            {
                return;
            }

            await RefreshAsync();
        }

        private bool CanViewApplication()
        {
            return SelectedApplication != null &&
                   HardDiskMediaApplicationViewModelHelper.IsArchiveRoomMediaAdmin(_userContextService.CurrentUser);
        }

        private bool CanApprove()
        {
            return SelectedApplication != null &&
                   !IsRegistrationWithoutApprovalType(SelectedApplication.ApplicationType) &&
                   IsApprovalProcessingStatus(SelectedApplication.ApplicationStatus) &&
                   HardDiskMediaApplicationViewModelHelper.IsArchiveRoomMediaAdmin(_userContextService.CurrentUser);
        }

        private static bool IsApprovalProcessingStatus(int? applicationStatus)
        {
            return applicationStatus == HardDiskMediaApplication.StatusSubmitted ||
                   applicationStatus == HardDiskMediaApplication.StatusApproved ||
                   applicationStatus == HardDiskMediaApplication.StatusSignedUploaded;
        }

        private static bool IsRegistrationWithoutApprovalType(string? applicationType)
        {
            return applicationType == HardDiskMediaApplication.TypeReturnBlankRegistration ||
                   applicationType == HardDiskMediaApplication.TypeReturnDataRegistration ||
                   applicationType == HardDiskMediaApplication.TypeReturnDamagedRegistration ||
                   applicationType == HardDiskMediaApplication.TypeLossRegistration;
        }

        private bool CanForceWithdraw()
        {
            if (SelectedApplication == null
                || !HardDiskMediaApplicationViewModelHelper.IsArchiveRoomMediaAdmin(_userContextService.CurrentUser))
            {
                return false;
            }

            bool overdueEligible = _businessLogicSettingsService.IsEligibleForAdminForceVoid(
                SelectedApplication.ApplyTime,
                _applicationOverdueSettingCode);
            return ApplicationListActionSupport.CanForceVoid(
                SelectedApplication.ApplicationStatus,
                isArchiveAdmin: true,
                forceVoidEligible: overdueEligible);
        }

        private void OnApplicantOptionPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName != nameof(HardDiskMediaStatusOptionViewModel.IsSelected))
            {
                return;
            }

            OnPropertyChanged(nameof(IsAllApplicantsSelected));
            OnPropertyChanged(nameof(SelectedApplicantSummary));

            if (_isInitialized && !_isUpdatingFilters)
            {
                ApplyApplicationFilters();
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
                ApplyApplicationFilters();
            }
        }

        private void UpdateApplicantOptions()
        {
            var selectedApplicants = ApplicantOptions
                .Where(item => item.IsSelected)
                .Select(item => item.Label)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            foreach (var option in ApplicantOptions)
            {
                option.PropertyChanged -= OnApplicantOptionPropertyChanged;
            }

            var applicants = _allApplications
                .Where(item => !string.IsNullOrWhiteSpace(item.ApplicantName))
                .Select(item => item.ApplicantName.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(item => item, StringComparer.CurrentCulture)
                .ToList();

            bool selectAll = selectedApplicants.Count == 0 || selectedApplicants.Count == ApplicantOptions.Count;

            ApplicantOptions.Clear();
            foreach (var applicant in applicants)
            {
                var option = new HardDiskMediaStatusOptionViewModel(applicant, selectAll || selectedApplicants.Contains(applicant));
                option.PropertyChanged += OnApplicantOptionPropertyChanged;
                ApplicantOptions.Add(option);
            }

            OnPropertyChanged(nameof(IsAllApplicantsSelected));
            OnPropertyChanged(nameof(SelectedApplicantSummary));
        }

        private void UpdateYearOptions()
        {
            var years = _allApplications
                .Where(item => item.ApplyTime.Year > 2000)
                .Select(item => item.ApplyTime.Year)
                .Distinct()
                .OrderBy(item => item)
                .ToList();

            int currentYear = DateTime.Today.Year;
            if (years.Count == 0)
            {
                years.Add(currentYear);
            }
            else if (!years.Contains(currentYear))
            {
                years.Add(currentYear);
                years.Sort();
            }

            ApplicationYears.Clear();
            foreach (int year in years)
            {
                ApplicationYears.Add(year);
            }

            if (_applicationYear < 2000 || !ApplicationYears.Contains(_applicationYear))
            {
                _applicationYear = ApplicationYears[^1];
            }

            // ItemsSource 重建后须强制刷新 SelectedItem 绑定，否则 ComboBox 会短暂处于校验失败（红边、文本空白）。
            OnPropertyChanged(nameof(ApplicationYear));
        }

        private void ApplyApplicationFilters(int? selectedId = null)
        {
            selectedId ??= _pendingSelectionApplicationId ?? SelectedApplication?.Id;

            var selectedApplicants = ApplicantOptions
                .Where(item => item.IsSelected)
                .Select(item => item.Label)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            var filteredItems = _allApplications
                .Where(item => (string.Equals(SelectedStatus, AllStatusesText, StringComparison.Ordinal)
                                || string.IsNullOrWhiteSpace(SelectedStatus)
                                || string.Equals(item.StatusStr, SelectedStatus, StringComparison.Ordinal)) &&
                               (selectedApplicants.Count == 0 || selectedApplicants.Contains(item.ApplicantName?.Trim() ?? string.Empty)) &&
                               (_matchAllYears || item.ApplyTime.Year == _applicationYear) &&
                               ApprovalRecordMatchesKeyword(item, SearchKeyword.Trim()) &&
                               (!_signedAttachmentUploadedFilter.HasValue
                                || item.ApplicationStatus != HardDiskMediaApplication.StatusSignedUploaded
                                || item.SignedAttachmentUploaded == _signedAttachmentUploadedFilter.Value))
                .ToList();

            Applications.Clear();
            foreach (var item in filteredItems)
            {
                Applications.Add(item);
            }

            SelectedApplication = selectedId.HasValue
                ? Applications.FirstOrDefault(item => item.Id == selectedId.Value)
                : Applications.FirstOrDefault();

            if (SelectedApplication?.Id == _pendingSelectionApplicationId)
            {
                _pendingSelectionApplicationId = null;
            }
        }

        private static bool ApprovalRecordMatchesKeyword(HardDiskMediaApplication item, string keyword)
        {
            if (string.IsNullOrEmpty(keyword))
            {
                return true;
            }

            return Contains(item.ApplicationNo)
                || Contains(item.Medium?.DiskCode)
                || Contains(item.Medium?.AssetNumber)
                || Contains(item.Medium?.SerialNumber)
                || Contains(item.ApplicantName)
                || Contains(item.ApplicantDept)
                || Contains(item.ApplicationType)
                || Contains(item.TargetPersonOrUnit)
                || Contains(item.TargetLocation)
                || Contains(item.StatusStr);

            bool Contains(string? value) =>
                !string.IsNullOrEmpty(value)
                && value.Contains(keyword, StringComparison.OrdinalIgnoreCase);
        }

    }

    public sealed class HardDiskMediaStatusOptionViewModel : ViewModelBase
    {
        private bool _isSelected;

        public HardDiskMediaStatusOptionViewModel(string label, bool isSelected)
        {
            Label = label;
            _isSelected = isSelected;
        }

        public string Label { get; }

        public bool IsSelected
        {
            get => _isSelected;
            set => SetProperty(ref _isSelected, value);
        }
    }
}
