using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using DocMgr.Models.Shared;
using DocMgr.Services.HardDiskMedia;
using DocMgr.Services.Interfaces;
using DocMgr.ViewModels.Base;
using DocMgr.Views.Shared;
using DocMgr.ViewModels.Shared;

namespace DocMgr.ViewModels.HardDiskMedia
{
    /// <summary>
    /// 介质出库申请编辑弹窗 ViewModel。
    /// </summary>
    public class HardDiskMediaOutboundApplicationEditDialogViewModel : ViewModelBase
    {
        private readonly IHardDiskMediaService _hardDiskMediaService;
        private readonly PageDbOperationQueue _pageDb = new();
        private readonly IDialogService _dialogService;
        private readonly IUserContextService _userContextService;
        private readonly IUserService _userService;
        private readonly HardDiskMediaApplication _sourceApplication;
        private readonly List<string> _instituteDepartmentNames = new();
        private readonly List<HardDiskMediaOutboundMediumOption> _allMediumOptions = new();
        private bool _isInitialized;
        private bool _isApplyingFilters;
        private string _filterCapacity = HardDiskInStockSelectionFilter.AllText;
        private string _filterDiskType = HardDiskInStockSelectionFilter.AllText;
        private string _filterInterfaceType = HardDiskInStockSelectionFilter.AllText;
        private string _filterAsset = HardDiskInStockSelectionFilter.AllText;
        private bool _isUpdatingMediumSelection;
        private string _applicationNo = string.Empty;
        private HardDiskMediaApplicantOption? _selectedApplicant;
        private string _applicationType = HardDiskMediaApplication.TypeOutboundTemporary;
        private string _applicantDept = string.Empty;
        private DateTime _applyTime;
        private string _reason = string.Empty;
        private string _currentLocation = string.Empty;
        private string _targetLocation = string.Empty;
        private string _destinationKind = HardDiskMediaOutboundReturnSupport.DestinationKindInternal;
        private DateTime? _expectedReturnDate;
        private bool _hasProofMaterial;
        private string _proofMaterialName = string.Empty;
        private bool _hasCommittedChanges;

        public HardDiskMediaOutboundApplicationEditDialogViewModel(
            IHardDiskMediaService hardDiskMediaService,
            IDialogService dialogService,
            IUserContextService userContextService,
            IUserService userService,
            HardDiskMediaApplication applicationToEdit)
        {
            ArgumentNullException.ThrowIfNull(applicationToEdit);

            _hardDiskMediaService = hardDiskMediaService;
            _dialogService = dialogService;
            _userContextService = userContextService;
            _userService = userService;
            _sourceApplication = applicationToEdit;

            SaveDraftCommand = new RelayCommand(async _ => await _pageDb.RunAsync(() => SaveAsync(HardDiskMediaApplication.StatusDraft)), _ => CanSaveApplicationDraft);
            SubmitCommand = new RelayCommand(async _ => await _pageDb.RunAsync(() => SaveAsync(HardDiskMediaApplication.StatusSubmitted)), _ => CanSubmitApplication);
            PrintCommand = new RelayCommand(async _ => await _pageDb.RunAsync(PrintAsync), _ => CanPrintApplication);
            CancelCommand = new RelayCommand(_ => RequestClose?.Invoke(false));
        }

        public string WindowTitle =>
            $"出库申请 · {(string.IsNullOrWhiteSpace(ApplicationNo) ? "待编单" : ApplicationNo)} · {StatusDisplay}";

        public string StatusDisplay => _sourceApplication.StatusStr;

        public string HeaderGuidanceText =>
            $"{ApplicationTypeGuidanceText} {MediumSelectionGuidanceText}";

        public ObservableCollection<HardDiskMediaOutboundMediumOption> MediumOptions { get; } = new();

        public ObservableCollection<string> CapacityFilterOptions { get; } = new();

        public ObservableCollection<string> DiskTypeFilterOptions { get; } = new();

        public ObservableCollection<string> InterfaceTypeFilterOptions { get; } = new();

        public IReadOnlyList<string> AssetFilterOptions => HardDiskInStockSelectionFilter.AssetFilterOptions;

        public string FilterCapacity
        {
            get => _filterCapacity;
            set
            {
                if (SetProperty(ref _filterCapacity, value))
                {
                    ApplyMediumFilter();
                }
            }
        }

        public string FilterDiskType
        {
            get => _filterDiskType;
            set
            {
                if (SetProperty(ref _filterDiskType, value))
                {
                    ApplyMediumFilter();
                }
            }
        }

        public string FilterInterfaceType
        {
            get => _filterInterfaceType;
            set
            {
                if (SetProperty(ref _filterInterfaceType, value))
                {
                    ApplyMediumFilter();
                }
            }
        }

        public string FilterAsset
        {
            get => _filterAsset;
            set
            {
                if (SetProperty(ref _filterAsset, value))
                {
                    ApplyMediumFilter();
                }
            }
        }

        public ObservableCollection<HardDiskMediaApplicantOption> ApplicantOptions { get; } = new();

        public ObservableCollection<string> ApplicationTypeOptions { get; } = new();

        public ObservableCollection<string> DestinationKindOptions { get; } = new(
            HardDiskMediaOutboundReturnSupport.PermanentDestinationKindOptions);

        public string SaveButtonText => "保存草稿";

        public string SubmitButtonText => "提交申请";

        public string PrintButtonText => "打印申请";

        public bool CanSaveApplicationDraft =>
            CanEditApplicationForm && ResolveApplicationFormActions().CanSaveDraft;

        public bool CanSubmitApplication =>
            CanEditApplicationForm && ResolveApplicationFormActions().CanSubmitApplication;

        public bool CanPrintApplication => ResolveApplicationFormActions().CanPrintApplication;

        /// <summary>仅部门资料员本人草稿可编辑；已提交后只读（可打印/浏览）。</summary>
        public bool CanEditApplicationForm =>
            HardDiskMediaApplicationViewModelHelper.CanSubmitApplication(_userContextService.CurrentUser)
            && (_sourceApplication.Id == 0
                || (_sourceApplication.ApplicationStatus == HardDiskMediaApplication.StatusDraft
                    && string.Equals(
                        _sourceApplication.ApplicantName?.Trim(),
                        _userContextService.CurrentUser?.RealName?.Trim(),
                        StringComparison.OrdinalIgnoreCase)));

        public string ApplicationTypeGuidanceText =>
            "临时出库归还期限为1个月，可提前填写预计归还日期；长期出库不设归还期限；永久出库默认无需归还，事后仍可走归还申请收回（入档档口按当时库容重新指定）。";

        public bool CanEditExpectedReturnDate =>
            CanEditApplicationForm
            && HardDiskMediaOutboundReturnSupport.RequiresExpectedReturnDate(ApplicationType);

        public bool ShowExpectedReturnDateAsDash =>
            HardDiskMediaOutboundReturnSupport.IsNonReturnableOutboundType(ApplicationType)
            || (!CanEditApplicationForm
                && HardDiskMediaOutboundReturnSupport.RequiresExpectedReturnDate(ApplicationType));

        public string ExpectedReturnDateDisplay =>
            HardDiskMediaOutboundReturnSupport.FormatExpectedReturnDateDisplay(ApplicationType, ExpectedReturnDate);

        public string ExpectedReturnDateHint
        {
            get
            {
                if (!CanEditExpectedReturnDate)
                {
                    return string.Empty;
                }

                DateTime deadline = HardDiskMediaOutboundReturnSupport.CalculateReturnDeadline(ApplyTime);
                return $"归还期限至 {deadline:yyyy-MM-dd}，可填写不晚于该日期的预计归还日期。";
            }
        }

        /// <summary>永久出库时显示目标去向类别切换。</summary>
        public bool ShowDestinationKind =>
            HardDiskMediaOutboundReturnSupport.RequiresDestinationKind(ApplicationType);

        /// <summary>仅永久出库且选外单位时可编辑「目标位置/去向」。</summary>
        public bool IsTargetLocationReadOnly =>
            !CanEditApplicationForm
            || !ShowDestinationKind
            || HardDiskMediaOutboundReturnSupport.IsInternalDestination(DestinationKind);

        public string TargetLocationFieldLabel =>
            ShowDestinationKind
            && HardDiskMediaOutboundReturnSupport.IsExternalDestination(DestinationKind)
                ? "目标位置/去向 *："
                : "目标位置/去向：";

        public string TargetLocationToolTip =>
            ShowDestinationKind
            && HardDiskMediaOutboundReturnSupport.IsExternalDestination(DestinationKind)
                ? "请填写外单位名称，不能填写本院部门名称"
                : string.Empty;

        public string MediumSelectionGuidanceText =>
            "一单仅关联一块硬盘（单选）；需借出多块请分别新建申请，归还时亦可分别办理。";

        public string MediumSelectionSummary
        {
            get
            {
                var selected = GetSelectedMedium();
                return selected == null
                    ? "未选择"
                    : string.IsNullOrWhiteSpace(selected.DiskCode)
                        ? "已选 1 块"
                        : $"已选：{selected.DiskCode.Trim()}";
            }
        }

        public string ApplicationNo
        {
            get => _applicationNo;
            set
            {
                if (SetProperty(ref _applicationNo, value))
                {
                    OnPropertyChanged(nameof(WindowTitle));
                }
            }
        }

        public HardDiskMediaApplicantOption? SelectedApplicant
        {
            get => _selectedApplicant;
            set
            {
                if (SetProperty(ref _selectedApplicant, value))
                {
                    ApplicantDept = value?.ApplicantDept ?? string.Empty;
                    SyncTargetLocationFromDestination();
                }
            }
        }

        public string ApplicationType
        {
            get => _applicationType;
            set
            {
                if (SetProperty(ref _applicationType, value))
                {
                    SyncExpectedReturnDate(preferExistingValue: false);
                    NotifyExpectedReturnDatePresentationChanged();
                    NotifyDestinationPresentationChanged();
                    SyncTargetLocationFromDestination();
                }
            }
        }

        public string ApplicantDept
        {
            get => _applicantDept;
            set
            {
                if (SetProperty(ref _applicantDept, value))
                {
                    SyncTargetLocationFromDestination();
                }
            }
        }

        public DateTime ApplyTime
        {
            get => _applyTime;
            set
            {
                if (SetProperty(ref _applyTime, value))
                {
                    SyncExpectedReturnDate(preferExistingValue: true);
                    NotifyExpectedReturnDatePresentationChanged();
                }
            }
        }

        public string Reason
        {
            get => _reason;
            set => SetProperty(ref _reason, value);
        }

        public string CurrentLocation
        {
            get => _currentLocation;
            set => SetProperty(ref _currentLocation, value);
        }

        public string TargetLocation
        {
            get => _targetLocation;
            set => SetProperty(ref _targetLocation, value);
        }

        public string DestinationKind
        {
            get => _destinationKind;
            set
            {
                string normalized = string.IsNullOrWhiteSpace(value)
                    ? HardDiskMediaOutboundReturnSupport.DestinationKindInternal
                    : value.Trim();
                if (SetProperty(ref _destinationKind, normalized))
                {
                    NotifyDestinationPresentationChanged();
                    SyncTargetLocationFromDestination(clearExternalWhenSwitching: true);
                }
            }
        }

        public DateTime? ExpectedReturnDate
        {
            get => _expectedReturnDate;
            set
            {
                if (SetProperty(ref _expectedReturnDate, value))
                {
                    OnPropertyChanged(nameof(ExpectedReturnDateDisplay));
                }
            }
        }

        /// <summary>申请时是否声明附有证明材料。</summary>
        public bool HasProofMaterial
        {
            get => _hasProofMaterial;
            set
            {
                if (_hasProofMaterial == value)
                {
                    return;
                }

                _hasProofMaterial = value;
                if (!_hasProofMaterial)
                {
                    ProofMaterialName = string.Empty;
                }

                OnPropertyChanged(nameof(HasProofMaterial));
                OnPropertyChanged(nameof(ProofMaterialName));
            }
        }

        /// <summary>证明材料名称（仅 HasProofMaterial 为 true 时有效）。</summary>
        public string ProofMaterialName
        {
            get => _hasProofMaterial ? _proofMaterialName : string.Empty;
            set
            {
                string normalized = value?.Trim() ?? string.Empty;
                if (string.Equals(_proofMaterialName, normalized, StringComparison.Ordinal))
                {
                    return;
                }

                _proofMaterialName = normalized;
                OnPropertyChanged(nameof(ProofMaterialName));
            }
        }

        public string ReasonFieldLabel => "申请原因 *：";

        public bool HasCommittedChanges
        {
            get => _hasCommittedChanges;
            private set => SetProperty(ref _hasCommittedChanges, value);
        }

        public ICommand SaveDraftCommand { get; }

        public ICommand SubmitCommand { get; }

        public ICommand PrintCommand { get; }

        public ICommand CancelCommand { get; }

        public event Action<bool?>? RequestClose;

        public async Task InitializeAsync()
        {
            if (_isInitialized)
            {
                return;
            }

            await LoadOptionsAsync();
            await LoadApplicationAsync();
            RefreshApplicationActionCommandStates();
            _isInitialized = true;
        }

        private async Task LoadOptionsAsync()
        {
            var media = await _hardDiskMediaService.GetSelectableMediaAsync();
            var applications = await _hardDiskMediaService.SearchApplicationsAsync(null, null, null);

            _instituteDepartmentNames.Clear();
            _instituteDepartmentNames.AddRange(
                _userService.GetAllDepartments()
                    .Select(item => item.Name?.Trim() ?? string.Empty)
                    .Where(name => !string.IsNullOrWhiteSpace(name))
                    .Distinct(StringComparer.Ordinal));

            var lockedMediumIds = applications
                .Where(item => item.Id != _sourceApplication.Id)
                .Where(item => item.ApplicationStatus == HardDiskMediaApplication.StatusDraft ||
                               item.ApplicationStatus == HardDiskMediaApplication.StatusSubmitted ||
                               item.ApplicationStatus == HardDiskMediaApplication.StatusPendingUpload ||
                               item.ApplicationStatus == HardDiskMediaApplication.StatusPendingProcess)
                .Where(item => HardDiskMediaApplicationViewModelHelper.IsSelectableOutboundApplicationType(item.ApplicationType))
                .Select(item => item.MediumId)
                .ToHashSet();

            foreach (var option in _allMediumOptions)
            {
                option.PropertyChanged -= OnMediumOptionPropertyChanged;
            }

            _allMediumOptions.Clear();
            MediumOptions.Clear();
            foreach (var item in media
                         .Where(m => string.Equals(m.Ledger?.MediaStatus, HardDiskMedium.StatusInStockBlank, StringComparison.Ordinal))
                         .Where(m => m.RegisterLock == null
                                     || (string.Equals(m.RegisterLock.BusinessType, HardDiskRegisterLock.BusinessTypeOutboundApplication, StringComparison.Ordinal)
                                         && m.RegisterLock.BusinessRecordId == _sourceApplication.Id))
                         .Where(m => !lockedMediumIds.Contains(m.Id) || m.Id == _sourceApplication.MediumId)
                         .OrderBy(m => m.DiskCode))
            {
                string storageLocation = item.Ledger?.StorageLocation?.Trim() ?? string.Empty;
                string slotCode = ArchiveSlotLocationSupport.BuildSlotKey(storageLocation);
                if (string.IsNullOrWhiteSpace(slotCode))
                {
                    slotCode = storageLocation;
                }

                var option = new HardDiskMediaOutboundMediumOption
                {
                    Id = item.Id,
                    DiskCode = item.DiskCode?.Trim() ?? string.Empty,
                    SerialNumber = item.SerialNumber?.Trim() ?? string.Empty,
                    AssetNumber = item.AssetNumber?.Trim() ?? string.Empty,
                    DiskType = item.DiskType?.Trim() ?? string.Empty,
                    Brand = item.Brand?.Trim() ?? string.Empty,
                    Capacity = item.Capacity?.Trim() ?? string.Empty,
                    InterfaceType = item.InterfaceType?.Trim() ?? string.Empty,
                    RegisterPerson = item.RegisterPerson?.Trim() ?? string.Empty,
                    RegisterDate = item.RegisterDate,
                    FactoryDate = item.FactoryDate,
                    RegistrationMethod = item.RegistrationMethod?.Trim() ?? string.Empty,
                    Remark = item.Remark?.Trim() ?? string.Empty,
                    CurrentLocation = storageLocation,
                    SlotCode = slotCode
                };
                option.PropertyChanged += OnMediumOptionPropertyChanged;
                _allMediumOptions.Add(option);
            }

            RebuildMediumFilterOptions();
            ApplyMediumFilter();

            ApplicationTypeOptions.Clear();
            ApplicationTypeOptions.Add(HardDiskMediaApplication.TypeOutboundTemporary);
            ApplicationTypeOptions.Add(HardDiskMediaApplication.TypeOutboundLongTerm);
            ApplicationTypeOptions.Add(HardDiskMediaApplication.TypeOutboundPermanent);

            ApplicantOptions.Clear();
            ApplicantOptions.Add(new HardDiskMediaApplicantOption
            {
                ApplicantName = string.IsNullOrWhiteSpace(_sourceApplication.ApplicantName)
                    ? _userContextService.CurrentUser?.RealName ?? string.Empty
                    : _sourceApplication.ApplicantName,
                ApplicantDept = string.IsNullOrWhiteSpace(_sourceApplication.ApplicantDept)
                    ? _userContextService.CurrentUser?.Department ?? string.Empty
                    : _sourceApplication.ApplicantDept
            });
        }

        private void RebuildMediumFilterOptions()
        {
            _isApplyingFilters = true;
            try
            {
                HardDiskInStockSelectionFilter.FillDistinctOptions(
                    CapacityFilterOptions,
                    _allMediumOptions.Select(item => item.Capacity),
                    _filterCapacity,
                    out _filterCapacity);
                HardDiskInStockSelectionFilter.FillDistinctOptions(
                    DiskTypeFilterOptions,
                    _allMediumOptions.Select(item => item.DiskType),
                    _filterDiskType,
                    out _filterDiskType);
                HardDiskInStockSelectionFilter.FillDistinctOptions(
                    InterfaceTypeFilterOptions,
                    _allMediumOptions.Select(item => item.InterfaceType),
                    _filterInterfaceType,
                    out _filterInterfaceType);
                OnPropertyChanged(nameof(FilterCapacity));
                OnPropertyChanged(nameof(FilterDiskType));
                OnPropertyChanged(nameof(FilterInterfaceType));
            }
            finally
            {
                _isApplyingFilters = false;
            }
        }

        private void ApplyMediumFilter()
        {
            if (_isApplyingFilters)
            {
                return;
            }

            MediumOptions.Clear();
            foreach (HardDiskMediaOutboundMediumOption option in _allMediumOptions)
            {
                bool matches = option.IsSelected
                    || (HardDiskInStockSelectionFilter.MatchesOption(FilterCapacity, option.Capacity)
                        && HardDiskInStockSelectionFilter.MatchesOption(FilterDiskType, option.DiskType)
                        && HardDiskInStockSelectionFilter.MatchesOption(FilterInterfaceType, option.InterfaceType)
                        && HardDiskInStockSelectionFilter.MatchesAsset(FilterAsset, option.AssetNumber));
                if (matches)
                {
                    MediumOptions.Add(option);
                }
            }
        }

        private async Task LoadApplicationAsync()
        {
            ApplicationNo = _sourceApplication.Id == 0
                ? await _hardDiskMediaService.GenerateNextApplicationNoAsync()
                : _sourceApplication.ApplicationNo;
            ApplicationType = _sourceApplication.ApplicationType == HardDiskMediaApplication.TypeOutboundLongTerm ||
                              _sourceApplication.ApplicationType == HardDiskMediaApplication.TypeOutboundPermanent
                ? _sourceApplication.ApplicationType
                : HardDiskMediaApplication.TypeOutboundTemporary;

            SelectedApplicant = ApplicantOptions.FirstOrDefault();

            foreach (var option in MediumOptions)
            {
                option.IsSelected = option.Id == _sourceApplication.MediumId;
            }

            ApplicantDept = !string.IsNullOrWhiteSpace(_sourceApplication.ApplicantDept)
                ? _sourceApplication.ApplicantDept
                : SelectedApplicant?.ApplicantDept ?? string.Empty;
            ApplyTime = _sourceApplication.ApplyTime == default ? DateTime.Today : _sourceApplication.ApplyTime;
            Reason = _sourceApplication.Reason;
            RestoreProofMaterialFromSource();
            RestoreDestinationFromSource();
            UpdateSelectedMediumPresentation();
            ExpectedReturnDate = _sourceApplication.ExpectedReturnDate;
            SyncExpectedReturnDate(preferExistingValue: _sourceApplication.ExpectedReturnDate.HasValue);
            NotifyExpectedReturnDatePresentationChanged();
            NotifyDestinationPresentationChanged();
        }

        private void RestoreProofMaterialFromSource()
        {
            _hasProofMaterial = HardDiskOutboundDomainValues.HasProofMaterial(_sourceApplication.ProofMaterialNote);
            _proofMaterialName = _hasProofMaterial
                ? (_sourceApplication.ProofMaterialNote?.Trim() ?? string.Empty)
                : string.Empty;
            OnPropertyChanged(nameof(HasProofMaterial));
            OnPropertyChanged(nameof(ProofMaterialName));
        }

        private async Task SaveAsync(int targetStatus)
        {
            if (!TryValidateForm(targetStatus, out var selectedMedium))
            {
                return;
            }

            try
            {
                var application = BuildApplicationForSave(targetStatus, selectedMedium!);
                await _hardDiskMediaService.SaveApplicationAsync(application, _userContextService.CurrentUser);
                SynchronizeSourceApplication(application);
                HasCommittedChanges = true;
                _dialogService.ShowMessage("申请已保存。");
                RequestClose?.Invoke(true);
            }
            catch (InvalidOperationException ex)
            {
                _dialogService.ShowError(ex.Message);
            }
            catch (ArgumentException ex)
            {
                _dialogService.ShowError(ex.Message);
            }
        }

        private async Task PrintAsync()
        {
            // 打印仅在已提交后可用（ApplicationFormActionSupport）；不得再走 SaveApplicationAsync（仅草稿可保存）。
            if (_sourceApplication.Id <= 0
                || _sourceApplication.ApplicationStatus == HardDiskMediaApplication.StatusDraft)
            {
                _dialogService.ShowMessage("请先提交申请后再打印。");
                return;
            }

            try
            {
                var data = await _hardDiskMediaService.BuildPrintDataAsync(_sourceApplication);
                var document = HardDiskMediaPrintDocumentFactory.Create(data);
                var previewWindow = new PrintPreviewWindow(document)
                {
                    Owner = Application.Current.MainWindow
                };

                await _hardDiskMediaService.MarkApplicationPrintedAsync(_sourceApplication);
                previewWindow.ShowDialog();
            }
            catch (InvalidOperationException ex)
            {
                _dialogService.ShowError(ex.Message);
            }
            catch (ArgumentException ex)
            {
                _dialogService.ShowError(ex.Message);
            }
        }

        private bool TryValidateForm(
            int targetStatus,
            out HardDiskMediaOutboundMediumOption? selectedMedium)
        {
            selectedMedium = GetSelectedMedium();

            if (selectedMedium == null)
            {
                _dialogService.ShowMessage("请选择一块关联介质。");
                return false;
            }

            if (string.IsNullOrWhiteSpace(ApplicationType))
            {
                _dialogService.ShowMessage("请选择申请类型。");
                return false;
            }

            if (string.IsNullOrWhiteSpace(Reason))
            {
                _dialogService.ShowMessage("请输入申请原因。");
                return false;
            }

            if (HasProofMaterial && string.IsNullOrWhiteSpace(ProofMaterialName))
            {
                _dialogService.ShowMessage("请填写证明材料名称。");
                return false;
            }

            try
            {
                HardDiskMediaOutboundReturnSupport.ValidateExpectedReturnDate(ApplicationType, ApplyTime, ExpectedReturnDate);
            }
            catch (ArgumentException ex)
            {
                _dialogService.ShowMessage(ex.Message);
                return false;
            }

            // 提交（及打印）时强制校验永久出库目标去向；草稿仅在已选永久类型时同步校验，避免脏数据入库。
            if (targetStatus == HardDiskMediaApplication.StatusSubmitted
                && HardDiskMediaOutboundReturnSupport.RequiresDestinationKind(ApplicationType))
            {
                try
                {
                    HardDiskMediaOutboundReturnSupport.ValidatePermanentDestination(
                        ApplicationType,
                        DestinationKind,
                        ApplicantDept,
                        ResolveTargetLocationForSave(),
                        _instituteDepartmentNames);
                }
                catch (ArgumentException ex)
                {
                    _dialogService.ShowMessage(ex.Message);
                    return false;
                }
            }

            return true;
        }

        private HardDiskMediaApplication BuildApplicationForSave(int targetStatus, HardDiskMediaOutboundMediumOption medium)
        {
            string destinationKind = HardDiskMediaOutboundReturnSupport.RequiresDestinationKind(ApplicationType)
                ? DestinationKind.Trim()
                : string.Empty;
            // 目标位置/去向与打印「目标去向」、台账持有单位共用同一文本（TargetLocation）。
            string targetLocation = ResolveTargetLocationForSave();

            return new HardDiskMediaApplication
            {
                Id = _sourceApplication.Id,
                ApplicationNo = ApplicationNo.Trim(),
                MediumId = medium.Id,
                SourceApplicationId = _sourceApplication.SourceApplicationId,
                ApplicationType = ApplicationType.Trim(),
                ApplicationStatus = targetStatus,
                ApplicantUserId = _sourceApplication.ApplicantUserId,
                ApplicantName = SelectedApplicant?.ApplicantName?.Trim() ?? string.Empty,
                ApplicantDept = ApplicantDept.Trim(),
                ApplyTime = ApplyTime,
                Reason = Reason.Trim(),
                ProofMaterialNote = HardDiskOutboundDomainValues.NormalizeProofMaterialNote(HasProofMaterial, ProofMaterialName),
                DestinationKind = destinationKind,
                TargetPersonOrUnit = targetLocation,
                CurrentLocation = string.IsNullOrWhiteSpace(medium.CurrentLocation) ? CurrentLocation.Trim() : medium.CurrentLocation.Trim(),
                TargetLocation = targetLocation,
                ExpectedReturnDate = HardDiskMediaOutboundReturnSupport.ResolveExpectedReturnDateForSave(
                    ApplicationType,
                    ApplyTime,
                    ExpectedReturnDate),
                RelatedBatch = _sourceApplication.RelatedBatch,
                RelatedArchiveTitle = string.Empty,
                Remark = _sourceApplication.Remark,
                PrintCount = _sourceApplication.PrintCount,
                PrintedTime = _sourceApplication.PrintedTime,
                SignedAttachmentUploaded = _sourceApplication.SignedAttachmentUploaded,
                SignedAttachmentUploadedTime = _sourceApplication.SignedAttachmentUploadedTime,
                SignedAttachmentUploader = _sourceApplication.SignedAttachmentUploader,
                ArchiveRoomHead = _sourceApplication.ArchiveRoomHead,
                ArchiveRoomHeadDate = _sourceApplication.ArchiveRoomHeadDate,
                ArchiveDeputyPresident = _sourceApplication.ArchiveDeputyPresident,
                ArchiveDeputyPresidentDate = _sourceApplication.ArchiveDeputyPresidentDate,
                ApprovalOpinion = _sourceApplication.ApprovalOpinion,
                ExecutedBy = _sourceApplication.ExecutedBy,
                ExecutedTime = _sourceApplication.ExecutedTime
            };
        }

        private void SynchronizeSourceApplication(HardDiskMediaApplication savedApplication)
        {
            _sourceApplication.Id = savedApplication.Id;
            _sourceApplication.ApplicationNo = savedApplication.ApplicationNo;
            _sourceApplication.MediumId = savedApplication.MediumId;
            _sourceApplication.SourceApplicationId = savedApplication.SourceApplicationId;
            _sourceApplication.ApplicationType = savedApplication.ApplicationType;
            _sourceApplication.ApplicationStatus = savedApplication.ApplicationStatus;
            _sourceApplication.ApplicantName = savedApplication.ApplicantName;
            _sourceApplication.ApplicantDept = savedApplication.ApplicantDept;
            _sourceApplication.ApplyTime = savedApplication.ApplyTime;
            _sourceApplication.Reason = savedApplication.Reason;
            _sourceApplication.ProofMaterialNote = savedApplication.ProofMaterialNote;
            _sourceApplication.DestinationKind = savedApplication.DestinationKind;
            _sourceApplication.TargetPersonOrUnit = savedApplication.TargetPersonOrUnit;
            _sourceApplication.CurrentLocation = savedApplication.CurrentLocation;
            _sourceApplication.TargetLocation = savedApplication.TargetLocation;
            _sourceApplication.ExpectedReturnDate = savedApplication.ExpectedReturnDate;
            _sourceApplication.RelatedBatch = savedApplication.RelatedBatch;
        }

        private string ResolveTargetLocationForSave() =>
            HardDiskMediaOutboundReturnSupport.ResolveTargetPersonOrUnitForSave(
                ApplicationType,
                DestinationKind,
                ApplicantDept,
                TargetLocation);

        private void RestoreDestinationFromSource()
        {
            if (!HardDiskMediaOutboundReturnSupport.RequiresDestinationKind(_sourceApplication.ApplicationType)
                && !HardDiskMediaOutboundReturnSupport.RequiresDestinationKind(ApplicationType))
            {
                DestinationKind = HardDiskMediaOutboundReturnSupport.DestinationKindInternal;
                TargetLocation = !string.IsNullOrWhiteSpace(_sourceApplication.TargetLocation)
                    ? _sourceApplication.TargetLocation
                    : ApplicantDept;
                return;
            }

            string storedKind = _sourceApplication.DestinationKind?.Trim() ?? string.Empty;
            string storedTarget = !string.IsNullOrWhiteSpace(_sourceApplication.TargetLocation)
                ? _sourceApplication.TargetLocation.Trim()
                : (_sourceApplication.TargetPersonOrUnit?.Trim() ?? string.Empty);
            if (string.IsNullOrWhiteSpace(storedKind))
            {
                if (!string.IsNullOrWhiteSpace(storedTarget)
                    && !string.Equals(storedTarget, ApplicantDept.Trim(), StringComparison.Ordinal))
                {
                    storedKind = HardDiskMediaOutboundReturnSupport.DestinationKindExternal;
                }
                else
                {
                    storedKind = HardDiskMediaOutboundReturnSupport.DestinationKindInternal;
                }
            }

            DestinationKind = storedKind;
            if (HardDiskMediaOutboundReturnSupport.IsExternalDestination(storedKind))
            {
                TargetLocation = storedTarget;
            }
            else
            {
                SyncTargetLocationFromDestination(clearExternalWhenSwitching: false);
            }
        }

        private void SyncTargetLocationFromDestination(bool clearExternalWhenSwitching = false)
        {
            if (!HardDiskMediaOutboundReturnSupport.RequiresDestinationKind(ApplicationType))
            {
                TargetLocation = ApplicantDept;
                return;
            }

            if (HardDiskMediaOutboundReturnSupport.IsInternalDestination(DestinationKind))
            {
                TargetLocation = ApplicantDept;
                return;
            }

            if (clearExternalWhenSwitching
                && string.Equals(TargetLocation.Trim(), ApplicantDept.Trim(), StringComparison.Ordinal))
            {
                TargetLocation = string.Empty;
            }
        }

        private void SyncExpectedReturnDate(bool preferExistingValue)
        {
            if (HardDiskMediaOutboundReturnSupport.IsNonReturnableOutboundType(ApplicationType))
            {
                ExpectedReturnDate = null;
                return;
            }

            if (preferExistingValue && _expectedReturnDate.HasValue)
            {
                ExpectedReturnDate = HardDiskMediaOutboundReturnSupport.ClampExpectedReturnDate(ApplyTime, _expectedReturnDate);
                return;
            }

            ExpectedReturnDate = HardDiskMediaOutboundReturnSupport.CalculateDefaultExpectedReturnDate(ApplyTime, ApplicationType);
        }

        private void NotifyExpectedReturnDatePresentationChanged()
        {
            OnPropertyChanged(nameof(CanEditExpectedReturnDate));
            OnPropertyChanged(nameof(ShowExpectedReturnDateAsDash));
            OnPropertyChanged(nameof(ExpectedReturnDateDisplay));
            OnPropertyChanged(nameof(ExpectedReturnDateHint));
        }

        private void NotifyDestinationPresentationChanged()
        {
            OnPropertyChanged(nameof(ShowDestinationKind));
            OnPropertyChanged(nameof(IsTargetLocationReadOnly));
            OnPropertyChanged(nameof(TargetLocationFieldLabel));
            OnPropertyChanged(nameof(TargetLocationToolTip));
        }

        private HardDiskMediaOutboundMediumOption? GetSelectedMedium() =>
            MediumOptions.FirstOrDefault(item => item.IsSelected);

        private void OnMediumOptionPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName != nameof(HardDiskMediaOutboundMediumOption.IsSelected) || _isUpdatingMediumSelection)
            {
                return;
            }

            if (sender is HardDiskMediaOutboundMediumOption changedOption && changedOption.IsSelected)
            {
                _isUpdatingMediumSelection = true;
                foreach (var option in MediumOptions.Where(item => item != changedOption && item.IsSelected))
                {
                    option.IsSelected = false;
                }

                _isUpdatingMediumSelection = false;
            }

            UpdateSelectedMediumPresentation();
        }

        private void UpdateSelectedMediumPresentation()
        {
            var selected = GetSelectedMedium();
            CurrentLocation = selected?.CurrentLocation?.Trim() ?? string.Empty;
            OnPropertyChanged(nameof(MediumSelectionSummary));
        }

        private ApplicationFormActionSupport.ActionState ResolveApplicationFormActions()
        {
            bool isDraft = _sourceApplication.ApplicationStatus == HardDiskMediaApplication.StatusDraft;
            return ApplicationFormActionSupport.Resolve(_sourceApplication.Id, isDraft);
        }

        private void RefreshApplicationActionCommandStates()
        {
            OnPropertyChanged(nameof(CanEditApplicationForm));
            OnPropertyChanged(nameof(CanSaveApplicationDraft));
            OnPropertyChanged(nameof(CanSubmitApplication));
            OnPropertyChanged(nameof(CanPrintApplication));
            OnPropertyChanged(nameof(CanEditExpectedReturnDate));
            OnPropertyChanged(nameof(ShowExpectedReturnDateAsDash));
            OnPropertyChanged(nameof(ExpectedReturnDateDisplay));
            OnPropertyChanged(nameof(ExpectedReturnDateHint));
            NotifyDestinationPresentationChanged();
            CommandManager.InvalidateRequerySuggested();
        }
    }
}
