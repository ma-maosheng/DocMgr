using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using DocMgr.Models.Cabinets;
using DocMgr.Models.HardDiskMedia;
using DocMgr.Models.Shared;
using DocMgr.Models.SystemSettings;
using DocMgr.Models.YearlyArchive;
using DocMgr.Services.Interfaces;
using DocMgr.Services.Shared;
using DocMgr.Services.YearlyArchive;
using DocMgr.ViewModels.Base;
using DocMgr.ViewModels.Shared;

namespace DocMgr.ViewModels.YearlyArchive
{
    /// <summary>
    /// 存量硬盘直办立档向导。
    /// </summary>
    public sealed class StockHardDiskDirectFilingViewModel : ViewModelBase
    {
        private readonly IStockHardDiskDirectFilingService _filingService;
        private readonly IHardDiskMediaService _hardDiskMediaService;
        private readonly IArchiveRegisterService _archiveRegisterService;
        private readonly ICabinetService _cabinetService;
        private readonly IDialogService _dialogService;
        private readonly IUserContextService _userContextService;
        private readonly IUserService _userService;
        private readonly PageDbOperationQueue _pageDb = new();
        private ArchiveRegisterPageDomainOptions? _pageDomainOptions;

        private string _diskCode = string.Empty;
        private string _serialNumber = string.Empty;
        private string _assetNumber = string.Empty;
        private string _diskType = string.Empty;
        private string _brand = string.Empty;
        private string _capacityValue = string.Empty;
        private string _capacityUnit = ElectronicMediaCapacitySupport.DefaultCapacityUnit;
        private string _interfaceType = string.Empty;
        private DateTime? _factoryDate;
        private string _registrationMethod = HardDiskMedium.RegistrationMethodArchive;
        private string _rootPath = string.Empty;
        private string _year = string.Empty;
        private string _projectName = string.Empty;
        private string _projectCode = string.Empty;
        private string _projectHint = "请先扫描目录。";
        private string _yearProjectHint = "填写年度或扫描目录后，可查看该年已有项目。";
        private string _existingBagHint = string.Empty;
        private string _businessNumberHint = "确认立档后：同一项目生成一条建档单号，整盘生成一个电子袋号。";
        private string _previewElectronicArchiveNo = string.Empty;
        private int _archiveNoPreviewToken;
        private string _previewFormNoText = string.Empty;
        private string _peekedFirstFormNo = string.Empty;
        private int _formNoPreviewToken;
        private string _peekedFirstFilingFactNo = string.Empty;
        private int _filingFactNoPreviewToken;
        private string _sourceType = ArchiveRegisterDomainValues.SourceTypeInternal;
        private string _archivePurpose = ArchiveOutboundDomainValues.ArchivePurposeLongTermStorage;
        private string _provideUnit = ArchiveRegisterDomainValues.ProvideUnitArchiveRoom;
        private bool _suppressSourceProvidePropagate;
        private bool _suppressProjectNameOptionsRefresh;
        private int _projectNameOptionsRefreshVersion;
        private HardDiskMediaReturnTargetLocationOption? _selectedSlotOption;
        private string _storageLocation = string.Empty;
        private string _scanWarningText = string.Empty;
        private bool _isBusy;
        private bool _suppressSlotResolve;

        public StockHardDiskDirectFilingViewModel(
            IStockHardDiskDirectFilingService filingService,
            IHardDiskMediaService hardDiskMediaService,
            IArchiveRegisterService archiveRegisterService,
            ICabinetService cabinetService,
            IDialogService dialogService,
            IUserContextService userContextService,
            IUserService userService)
        {
            _filingService = filingService;
            _hardDiskMediaService = hardDiskMediaService;
            _archiveRegisterService = archiveRegisterService;
            _cabinetService = cabinetService;
            _dialogService = dialogService;
            _userContextService = userContextService;
            _userService = userService;

            PickDiskCommand = new RelayCommand(async _ => await _pageDb.RunAsync(PickDiskAsync), _ => !IsBusy);
            GenerateDiskCodeCommand = new RelayCommand(async _ => await _pageDb.RunAsync(GenerateDiskCodeFromButtonAsync), _ => !IsBusy);
            PickRootCommand = new RelayCommand(_ => PickRoot(), _ => !IsBusy);
            ScanCommand = new RelayCommand(async _ => await _pageDb.RunAsync(ScanAsync), _ => !IsBusy && !string.IsNullOrWhiteSpace(RootPath));
            ViewYearProjectsCommand = new RelayCommand(_ => ViewYearProjects(), _ => !IsBusy);
            RecommendSlotCommand = new RelayCommand(async _ => await _pageDb.RunAsync(RecommendSlotAsync), _ => !IsBusy);
            ShowSlotSnapshotCommand = new RelayCommand(async _ => await _pageDb.RunAsync(ShowSlotSnapshotAsync), _ => !IsBusy && CanShowSlotSnapshot);
            ConfirmCommand = new RelayCommand(async _ => await _pageDb.RunAsync(ConfirmAsync), _ => !IsBusy);
        }

        /// <summary>根目录可编辑下拉的初始盘符：D:\ 至 K:\。</summary>
        public ObservableCollection<string> RootPathOptions { get; } = new(
            Enumerable.Range('D', 'K' - 'D' + 1).Select(letter => $"{(char)letter}:\\"));

        public ObservableCollection<string> DiskTypeOptions { get; } = new();
        public ObservableCollection<string> BrandOptions { get; } = new();
        public ObservableCollection<string> InterfaceTypeOptions { get; } = new();
        public ObservableCollection<string> CapacityUnitOptions { get; } = new(ElectronicMediaCapacitySupport.CapacityUnits);
        public ObservableCollection<string> YearOptions { get; } = new();
        public ObservableCollection<string> ProjectNameOptions { get; } = new();
        public ObservableCollection<string> ArchivePurposeOptions { get; } = new();
        public ObservableCollection<string> SourceTypeOptions { get; } = new();
        public ObservableCollection<string> ConfidentialLevelOptions { get; } = new();
        public ObservableCollection<string> MaterialCategoryOptions { get; } = new();
        /// <summary>部门列表，供内部「提供单位」可编辑下拉绑定。</summary>
        public ObservableCollection<Department> Departments { get; } = new();
        public ObservableCollection<HardDiskMediaReturnTargetLocationOption> SlotOptions { get; } = new();
        public ObservableCollection<StockHardDiskPreviewRow> PreviewRows { get; } = new();

        public ICommand PickDiskCommand { get; }
        public ICommand GenerateDiskCodeCommand { get; }
        public ICommand PickRootCommand { get; }
        public ICommand ScanCommand { get; }
        public ICommand ViewYearProjectsCommand { get; }
        public ICommand RecommendSlotCommand { get; }
        public ICommand ShowSlotSnapshotCommand { get; }
        public ICommand ConfirmCommand { get; }

        public bool IsBusy
        {
            get => _isBusy;
            private set
            {
                if (SetProperty(ref _isBusy, value))
                {
                    CommandManager.InvalidateRequerySuggested();
                }
            }
        }

        public string DiskCode
        {
            get => _diskCode;
            set => SetProperty(ref _diskCode, value);
        }

        public string SerialNumber
        {
            get => _serialNumber;
            set => SetProperty(ref _serialNumber, value);
        }

        /// <summary>资产编号，可空。</summary>
        public string AssetNumber
        {
            get => _assetNumber;
            set => SetProperty(ref _assetNumber, value);
        }

        public string DiskType
        {
            get => _diskType;
            set => SetProperty(ref _diskType, value);
        }

        public string Brand
        {
            get => _brand;
            set => SetProperty(ref _brand, value);
        }

        public string CapacityValue
        {
            get => _capacityValue;
            set => SetProperty(ref _capacityValue, value);
        }

        public string CapacityUnit
        {
            get => _capacityUnit;
            set => SetProperty(ref _capacityUnit, value);
        }

        public string CapacityText => ElectronicMediaCapacitySupport.CombineCapacityText(CapacityValue, CapacityUnit);

        public string InterfaceType
        {
            get => _interfaceType;
            set => SetProperty(ref _interfaceType, value);
        }

        public DateTime? FactoryDate
        {
            get => _factoryDate;
            set => SetProperty(ref _factoryDate, value);
        }

        public string RegistrationMethod
        {
            get => _registrationMethod;
            private set => SetProperty(ref _registrationMethod, value);
        }

        public string RootPath
        {
            get => _rootPath;
            set => SetProperty(ref _rootPath, value);
        }

        public string Year
        {
            get => _year;
            set
            {
                if (SetProperty(ref _year, value))
                {
                    EnsureOption(YearOptions, value);
                    RefreshProjectNameOptions();
                    RefreshProjectHint();
                    RefreshYearProjectHint();
                    _pageDb.RunInBackground(RefreshPreviewElectronicArchiveNoAsync);
                }
            }
        }

        public string ProjectName
        {
            get => _projectName;
            set
            {
                // 重建下拉时，可编辑 ComboBox 会把 Text 写成空并回写绑定。这次空写入丢掉。
                if (_suppressProjectNameOptionsRefresh && string.IsNullOrWhiteSpace(value))
                {
                    return;
                }

                if (SetProperty(ref _projectName, value))
                {
                    EnsureOption(ProjectNameOptions, value);
                    TryFillProjectCodeFromRegistered(value);
                    RefreshProjectHint();
                }
            }
        }

        public string ProjectCode
        {
            get => _projectCode;
            set => SetProperty(ref _projectCode, value);
        }

        public string ProjectHint
        {
            get => _projectHint;
            private set => SetProperty(ref _projectHint, value);
        }

        public string YearProjectHint
        {
            get => _yearProjectHint;
            private set => SetProperty(ref _yearProjectHint, value);
        }

        public string ExistingBagHint
        {
            get => _existingBagHint;
            private set => SetProperty(ref _existingBagHint, value);
        }

        public string BusinessNumberHint
        {
            get => _businessNumberHint;
            private set => SetProperty(ref _businessNumberHint, value);
        }

        /// <summary>
        /// 介质袋编号预览。年度取办理当时的日历年，不占用号段。
        /// </summary>
        public string PreviewElectronicArchiveNo
        {
            get => _previewElectronicArchiveNo;
            private set => SetProperty(ref _previewElectronicArchiveNo, value);
        }

        /// <summary>
        /// 建档申请单号预览（页头）。同一项目一张；多个项目连续顺延。确认写入前不占用号段。
        /// </summary>
        public string PreviewFormNoText
        {
            get => _previewFormNoText;
            private set
            {
                if (SetProperty(ref _previewFormNoText, value))
                {
                    OnPropertyChanged(nameof(PageTitle));
                }
            }
        }

        /// <summary>
        /// 页面标题：功能名 · 申请单号。
        /// </summary>
        public string PageTitle
        {
            get
            {
                string formNo = string.IsNullOrWhiteSpace(PreviewFormNoText)
                    ? "待生成申请单号"
                    : PreviewFormNoText.Trim();
                return $"存量硬盘资料直办立档 · {formNo}";
            }
        }

        public string SourceType
        {
            get => _sourceType;
            set
            {
                string normalized = value?.Trim() ?? string.Empty;
                string previousSource = _sourceType;
                string previousProvide = _provideUnit;
                if (!SetProperty(ref _sourceType, normalized))
                {
                    return;
                }

                OnPropertyChanged(nameof(IsExternalSource));
                ApplyProvideUnitForSourceType();
                PropagateDefaultSourceProvideUnit(previousSource, previousProvide);
            }
        }

        /// <summary>资料来源是否为「外来」。</summary>
        public bool IsExternalSource =>
            string.Equals(SourceType, ArchiveRegisterDomainValues.SourceTypeExternal, StringComparison.Ordinal);

        public string ArchivePurpose
        {
            get => _archivePurpose;
            set => SetProperty(ref _archivePurpose, value);
        }

        public string ProvideUnit
        {
            get => _provideUnit;
            set
            {
                string previous = _provideUnit;
                string normalized = value ?? string.Empty;
                if (!SetProperty(ref _provideUnit, normalized))
                {
                    return;
                }

                PropagateDefaultProvideUnit(previous);
            }
        }

        public HardDiskMediaReturnTargetLocationOption? SelectedSlotOption
        {
            get => _selectedSlotOption;
            set
            {
                if (SetProperty(ref _selectedSlotOption, value) && value != null && !_suppressSlotResolve)
                {
                    _pageDb.RunInBackground(() => ResolveSelectedSlotAsync(value.Location));
                }
            }
        }

        public string StorageLocation
        {
            get => _storageLocation;
            set
            {
                if (SetProperty(ref _storageLocation, value))
                {
                    OnPropertyChanged(nameof(CanShowSlotSnapshot));
                    CommandManager.InvalidateRequerySuggested();
                }
            }
        }

        public bool CanShowSlotSnapshot =>
            ArchiveSlotLocationSupport.TryParseSlotLocation(StorageLocation, out _, out _, out _, out _);

        public string ScanWarningText
        {
            get => _scanWarningText;
            private set => SetProperty(ref _scanWarningText, value);
        }

        public string PreviewSummary
        {
            get
            {
                int materials = PreviewRows.Select(row => row.MaterialName).Distinct(StringComparer.Ordinal).Count();
                return $"共 {materials} 份资料、{PreviewRows.Count} 个子项";
            }
        }

        /// <summary>
        /// 加载域值与推荐档口。
        /// </summary>
        public async Task InitializeAsync()
        {
            _pageDomainOptions = await _archiveRegisterService.GetPageDomainOptionsAsync();
            var options = _pageDomainOptions;
            Replace(
                ArchivePurposeOptions,
                ArchiveRegisterDomainValues.FilterDirectFilingArchivePurposes(options.ArchivePurposes),
                ArchiveOutboundDomainValues.ArchivePurposeLongTermStorage);
            Replace(
                SourceTypeOptions,
                options.SourceTypes.Count > 0
                    ? options.SourceTypes
                    : new[]
                    {
                        ArchiveRegisterDomainValues.SourceTypeInternal,
                        ArchiveRegisterDomainValues.SourceTypeExternal
                    },
                ArchiveRegisterDomainValues.SourceTypeInternal);
            Replace(ConfidentialLevelOptions, options.ConfidentialLevels, ArchiveRegisterDomainValues.ConfidentialLevelDefault);
            Replace(MaterialCategoryOptions, options.ElectronicMaterialCategories, ArchiveRegisterDomainValues.ElectronicMaterialCategoryData);
            LoadDepartments();
            RefreshYearOptions();
            RefreshProjectNameOptions();

            var diskTypes = await _hardDiskMediaService.GetDomainOptionLabelsAsync(nameof(HardDiskMedium), nameof(HardDiskMedium.DiskType));
            var interfaceTypes = await _hardDiskMediaService.GetDomainOptionLabelsAsync(nameof(HardDiskMedium), nameof(HardDiskMedium.InterfaceType));
            var brands = await _hardDiskMediaService.GetDomainOptionLabelsAsync(nameof(HardDiskMedium), nameof(HardDiskMedium.Brand));
            Replace(DiskTypeOptions, diskTypes, DiskType);
            Replace(InterfaceTypeOptions, interfaceTypes, InterfaceType);
            Replace(BrandOptions, brands, Brand);

            if (string.IsNullOrWhiteSpace(ArchivePurpose) || !ArchivePurposeOptions.Contains(ArchivePurpose))
            {
                ArchivePurpose = ArchiveOutboundDomainValues.ArchivePurposeLongTermStorage;
            }

            _suppressSourceProvidePropagate = true;
            try
            {
                if (string.IsNullOrWhiteSpace(SourceType) || !SourceTypeOptions.Contains(SourceType))
                {
                    SourceType = SourceTypeOptions.FirstOrDefault()
                        ?? ArchiveRegisterDomainValues.SourceTypeInternal;
                }
                else
                {
                    ApplyProvideUnitForSourceType();
                }

                if (string.IsNullOrWhiteSpace(ProvideUnit) && !IsExternalSource)
                {
                    ProvideUnit = ResolveDefaultInternalProvideUnit();
                }
            }
            finally
            {
                _suppressSourceProvidePropagate = false;
            }

            foreach (var row in PreviewRows)
            {
                row.EnsureDefaultsFromOwner();
            }

            RegistrationMethod = HardDiskMedium.RegistrationMethodArchive;
            await LoadSlotOptionsAsync();
            await RecommendSlotAsync();
            await RefreshPreviewFormNosAsync(CountPreviewFormNos());
            await RefreshPreviewFilingFactNoAsync();
        }

        private void RefreshYearOptions()
        {
            string current = Year?.Trim() ?? string.Empty;
            YearOptions.Clear();
            foreach (string year in _filingService.ListRegisteredYears())
            {
                YearOptions.Add(year);
            }

            EnsureOption(YearOptions, current);
        }

        private void RefreshProjectNameOptions()
        {
            string current = ProjectName?.Trim() ?? string.Empty;
            int version = ++_projectNameOptionsRefreshVersion;
            _suppressProjectNameOptionsRefresh = true;
            try
            {
                ProjectNameOptions.Clear();
                foreach (string name in _filingService.ListRegisteredProjectNames(Year))
                {
                    ProjectNameOptions.Add(name);
                }

                EnsureOption(ProjectNameOptions, current);
            }
            finally
            {
                _suppressProjectNameOptionsRefresh = false;
            }

            ReapplyProjectName(current);

            Dispatcher? dispatcher = Application.Current?.Dispatcher;
            if (dispatcher == null || dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished)
            {
                return;
            }

            // 用户改过可编辑框后，Clear 的空文本有时晚于本次赋值才写回。只接受最后一次刷新。
            dispatcher.BeginInvoke(() =>
            {
                if (version != _projectNameOptionsRefreshVersion)
                {
                    return;
                }

                ReapplyProjectName(current);
            }, DispatcherPriority.ContextIdle);
        }

        /// <summary>
        /// 把项目名写回绑定。值未变时仍通知，避免框里已经空了但源没变。
        /// </summary>
        private void ReapplyProjectName(string projectName)
        {
            if (!string.Equals(ProjectName?.Trim() ?? string.Empty, projectName, StringComparison.Ordinal))
            {
                ProjectName = projectName;
                return;
            }

            OnPropertyChanged(nameof(ProjectName));
        }

        private void TryFillProjectCodeFromRegistered(string? projectName)
        {
            string normalizedName = projectName?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(normalizedName) || string.IsNullOrWhiteSpace(Year))
            {
                return;
            }

            var match = _filingService.ListProjectsByYear(Year)
                .FirstOrDefault(item =>
                    string.Equals(item.ProjectName?.Trim(), normalizedName, StringComparison.Ordinal)
                    && item.Id > 0
                    && !string.IsNullOrWhiteSpace(item.ProjectCode));
            if (match != null)
            {
                ProjectCode = match.ProjectCode.Trim();
            }
        }

        private async Task PickDiskAsync()
        {
            var disk = _dialogService.ShowLocalPhysicalDiskPickerDialog();
            if (disk == null)
            {
                return;
            }

            SerialNumber = disk.SerialNumber?.Trim() ?? string.Empty;
            DiskType = LocalPhysicalDiskHardwareSupport.MatchDomainOption(DiskTypeOptions, disk.DiskType);
            EnsureOption(DiskTypeOptions, DiskType);
            Brand = disk.Brand?.Trim() ?? string.Empty;
            EnsureOption(BrandOptions, Brand);
            if (ElectronicMediaCapacitySupport.TrySplitCapacityText(disk.CapacityText, out string capacityValue, out string capacityUnit)
                || (!string.IsNullOrWhiteSpace(disk.CapacityValue) && !string.IsNullOrWhiteSpace(disk.CapacityUnit)))
            {
                CapacityValue = string.IsNullOrWhiteSpace(capacityValue) ? disk.CapacityValue : capacityValue;
                CapacityUnit = string.IsNullOrWhiteSpace(capacityUnit) ? disk.CapacityUnit : capacityUnit;
            }
            else if (!string.IsNullOrWhiteSpace(disk.CapacityValue))
            {
                CapacityValue = disk.CapacityValue;
                CapacityUnit = string.IsNullOrWhiteSpace(disk.CapacityUnit)
                    ? ElectronicMediaCapacitySupport.DefaultCapacityUnit
                    : disk.CapacityUnit;
            }

            InterfaceType = LocalPhysicalDiskHardwareSupport.MatchDomainOption(InterfaceTypeOptions, disk.InterfaceType);
            EnsureOption(InterfaceTypeOptions, InterfaceType);
            FactoryDate = disk.FactoryDate;
            RegistrationMethod = HardDiskMedium.RegistrationMethodArchive;

            string firstLetter = (disk.DriveLetters ?? string.Empty)
                .Split('、', ',', ';', ' ')
                .Select(part => part.Trim())
                .FirstOrDefault(part => part.Length >= 2 && part[1] == ':')
                ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(firstLetter))
            {
                RootPath = firstLetter.EndsWith("\\", StringComparison.Ordinal) ? firstLetter : firstLetter + "\\";
            }

            var existing = await _filingService.FindMediumBySerialNumberAsync(SerialNumber);
            if (existing != null)
            {
                DiskCode = existing.DiskCode;
                _dialogService.ShowMessage($"序列号已在库：硬盘编号 [{existing.DiskCode}]，状态 [{existing.Ledger?.MediaStatus}]。若为空白盘，提交时将转为数据盘入袋。");
            }
            else if (string.IsNullOrWhiteSpace(DiskCode))
            {
                await GenerateDiskCodeAsync();
            }
        }

        /// <summary>
        /// 用户点击「生成编号」：生成硬盘编号，并为仍为空的容量、类型、品牌、接口填入初始值。
        /// </summary>
        private async Task GenerateDiskCodeFromButtonAsync()
        {
            ApplyEmptyHardDiskParameterDefaults();
            await GenerateDiskCodeAsync();
        }

        /// <summary>
        /// 硬盘参数仍为空时写入初始值：容量 8TB、类型机械硬盘、品牌 Seagate、接口 SATA。已填写的项保持不变。
        /// </summary>
        private void ApplyEmptyHardDiskParameterDefaults()
        {
            if (string.IsNullOrWhiteSpace(CapacityValue))
            {
                CapacityValue = "8";
                CapacityUnit = "TB";
            }

            if (string.IsNullOrWhiteSpace(DiskType))
            {
                DiskType = LocalPhysicalDiskHardwareSupport.DiskTypeHdd;
                EnsureOption(DiskTypeOptions, DiskType);
            }

            if (string.IsNullOrWhiteSpace(Brand))
            {
                Brand = "Seagate";
                EnsureOption(BrandOptions, Brand);
            }

            if (string.IsNullOrWhiteSpace(InterfaceType))
            {
                InterfaceType = LocalPhysicalDiskHardwareSupport.InterfaceSata;
                EnsureOption(InterfaceTypeOptions, InterfaceType);
            }
        }

        private async Task GenerateDiskCodeAsync()
        {
            DiskCode = await _hardDiskMediaService.GenerateNextDiskCodeAsync();
        }

        private void PickRoot()
        {
            string? folder = _dialogService.PickFolder("选择硬盘根目录（年度文件夹所在位置）");
            if (!string.IsNullOrWhiteSpace(folder))
            {
                RootPath = folder;
            }
        }

        private async Task ScanAsync()
        {
            IsBusy = true;
            _dialogService.SetBusyState(true);
            try
            {
                var result = _filingService.ScanDirectory(RootPath);
                if (!result.Succeeded)
                {
                    PreviewRows.Clear();
                    AssignProposedFilingFactNos();
                    ScanWarningText = string.Empty;
                    _dialogService.ShowMessage(result.ErrorMessage, "目录扫描");
                    OnPropertyChanged(nameof(PreviewSummary));
                    return;
                }

                if (!TryRegisterUnregisteredScannedProjects(result))
                {
                    return;
                }

                Year = result.Year;
                ProjectName = result.ProjectName;
                EnsureOption(YearOptions, Year);
                RefreshProjectNameOptions();
                EnsureOption(ProjectNameOptions, ProjectName);
                PreviewRows.Clear();
                foreach (var material in result.Materials)
                {
                    foreach (var item in material.Items)
                    {
                        PreviewRows.Add(new StockHardDiskPreviewRow(this, material, item));
                    }
                }

                ScanWarningText = result.Warnings.Count == 0
                    ? string.Empty
                    : string.Join(Environment.NewLine, result.Warnings);
                AssignProposedFilingFactNos();
                RefreshProjectHint();
                RefreshYearProjectHint();
                await RefreshExistingBagHintAsync();
                await RefreshPreviewElectronicArchiveNoAsync();
                await RefreshBusinessNumberHintAsync();
                OnPropertyChanged(nameof(PreviewSummary));
            }
            finally
            {
                _dialogService.SetBusyState(false);
                IsBusy = false;
            }
        }

        /// <summary>
        /// 扫描出的项目不在项目信息表中时，询问是否直接登记。
        /// 用户拒绝则终止本次扫描，不改当前预览。
        /// </summary>
        private bool TryRegisterUnregisteredScannedProjects(StockHardDiskDirectoryScanResult result)
        {
            var missing = new List<(string Year, string ProjectName)>();
            foreach (StockHardDiskMaterialDraft material in result.Materials)
            {
                string year = material.Year?.Trim() ?? string.Empty;
                string name = material.ProjectName?.Trim() ?? string.Empty;
                if (string.IsNullOrWhiteSpace(year) || string.IsNullOrWhiteSpace(name))
                {
                    continue;
                }

                if (missing.Any(item =>
                        string.Equals(item.Year, year, StringComparison.Ordinal)
                        && string.Equals(item.ProjectName, name, StringComparison.Ordinal)))
                {
                    continue;
                }

                if (_filingService.FindProject(year, name) != null)
                {
                    continue;
                }

                missing.Add((year, name));
            }

            if (missing.Count == 0)
            {
                return true;
            }

            string lines = string.Join(
                Environment.NewLine,
                missing.Select(item => $"{item.Year} / {item.ProjectName}"));
            string prompt =
                "下列项目尚未写入项目信息表："
                + Environment.NewLine
                + lines
                + Environment.NewLine
                + Environment.NewLine
                + "是否按扫描到的年度和项目名称直接登记？项目编号留空，可稍后补。"
                + Environment.NewLine
                + "选「否」将终止本次扫描，不更新扫描预览。请先调整硬盘目录后再重新扫描。";

            _dialogService.SetBusyState(false);
            if (!_dialogService.ShowConfirm(prompt, "登记扫描项目"))
            {
                _dialogService.ShowMessage("已终止本次扫描，未登记项目，扫描预览保持原样。请调整硬盘目录后重新扫描。", "目录扫描");
                return false;
            }

            try
            {
                foreach ((string year, string projectName) in missing)
                {
                    _filingService.RegisterScannedProject(year, projectName);
                }
            }
            catch (InvalidOperationException ex)
            {
                _dialogService.ShowError(ex.Message);
                return false;
            }

            _dialogService.SetBusyState(true);
            return true;
        }

        private async Task RecommendSlotAsync()
        {
            await LoadSlotOptionsAsync();
            string? recommended = await _filingService.RecommendDataSlotLocationAsync();
            if (string.IsNullOrWhiteSpace(recommended))
            {
                _dialogService.ShowMessage("未找到仍有容量的年度数据硬盘专用档口，请先在磁盘柜开柜界面完成设置。");
                return;
            }

            StorageLocation = recommended;
            _suppressSlotResolve = true;
            try
            {
                SelectedSlotOption = SlotOptions.FirstOrDefault(item =>
                    recommended.StartsWith(item.Location, StringComparison.OrdinalIgnoreCase));
            }
            finally
            {
                _suppressSlotResolve = false;
            }
        }

        private async Task LoadSlotOptionsAsync()
        {
            var options = await _filingService.GetDataSlotOptionsAsync();
            SlotOptions.Clear();
            foreach (var option in options)
            {
                SlotOptions.Add(option);
            }
        }

        private async Task ResolveSelectedSlotAsync(string slotLocation)
        {
            try
            {
                StorageLocation = await _filingService.ResolveDataFullLocationAsync(slotLocation);
            }
            catch (Exception ex)
            {
                _dialogService.ShowError(ex.Message);
            }
        }

        private void ViewYearProjects()
        {
            if (string.IsNullOrWhiteSpace(Year))
            {
                _dialogService.ShowMessage("请先填写年度或扫描目录，再查看该年已有项目。", "年度已有项目");
                return;
            }

            var projects = _filingService.ListProjectsByYear(Year);
            RefreshYearProjectHint(projects);
            var selected = _dialogService.ShowYearProjectPickDialog(Year, projects);
            if (selected == null)
            {
                return;
            }

            ProjectName = selected.ProjectName?.Trim() ?? string.Empty;
            ProjectCode = selected.ProjectCode?.Trim() ?? string.Empty;
            EnsureOption(ProjectNameOptions, ProjectName);
            RefreshProjectHint();
            _pageDb.RunInBackground(RefreshExistingBagHintAsync);
        }

        private void RefreshProjectHint()
        {
            if (string.IsNullOrWhiteSpace(Year) || string.IsNullOrWhiteSpace(ProjectName))
            {
                ProjectHint = "请先扫描目录。";
                return;
            }

            var project = _filingService.FindProject(Year, ProjectName);
            ProjectHint = project == null
                ? "库中无此年度/项目，提交时将自动新建（项目编号非必填）。若实为已有项目，请先查看年度已有项目并采用其名称。"
                : $"已匹配项目：{project.ProjectName}（{project.ImplementYear}）";
        }

        private void RefreshYearProjectHint(IReadOnlyList<ProjectInfo>? projects = null)
        {
            if (string.IsNullOrWhiteSpace(Year))
            {
                YearProjectHint = "填写年度或扫描目录后，可查看该年已有项目。";
                return;
            }

            IReadOnlyList<ProjectInfo> yearProjects = projects ?? _filingService.ListProjectsByYear(Year);
            YearProjectHint = yearProjects.Count == 0
                ? $"库中尚无 {Year.Trim()} 年度项目（含模拟盒/电子袋），提交时将按当前名称新建。"
                : $"{Year.Trim()} 年度已登记 {yearProjects.Count} 个项目（项目信息 ∪ 模拟盒 ∪ 电子袋）。同一项目请采用已有名称，勿另起别名。";
        }

        private async Task RefreshExistingBagHintAsync()
        {
            if (string.IsNullOrWhiteSpace(Year) || string.IsNullOrWhiteSpace(ProjectName))
            {
                ExistingBagHint = string.Empty;
                return;
            }

            int count = await _filingService.CountExistingHardDiskBagsAsync(ProjectName, Year);
            ExistingBagHint = count <= 0
                ? "该年度/项目尚无电子硬盘袋，本次将建立第一袋。"
                : $"该年度/项目已有 {count} 个电子硬盘袋，本次将新建立第 {count + 1} 袋。";
        }

        private async Task RefreshPreviewElectronicArchiveNoAsync()
        {
            int token = ++_archiveNoPreviewToken;
            string year = DateTime.Now.Year.ToString();
            if (string.IsNullOrWhiteSpace(year))
            {
                PreviewElectronicArchiveNo = string.Empty;
                return;
            }

            try
            {
                string preview = await _filingService.PeekNextElectronicArchiveNoAsync(year);
                if (token != _archiveNoPreviewToken)
                {
                    return;
                }

                PreviewElectronicArchiveNo = preview;
            }
            catch
            {
                if (token != _archiveNoPreviewToken)
                {
                    return;
                }

                PreviewElectronicArchiveNo = $"年度电子-{year}-???";
            }
        }

        /// <summary>
        /// 预览本次各资料子项将占用的电子立档编号。不写库。
        /// </summary>
        private async Task RefreshPreviewFilingFactNoAsync()
        {
            int token = ++_filingFactNoPreviewToken;
            try
            {
                string first = await _filingService.PeekNextFilingFactNoAsync();
                if (token != _filingFactNoPreviewToken)
                {
                    return;
                }

                _peekedFirstFilingFactNo = first?.Trim() ?? string.Empty;
                AssignProposedFilingFactNos();
            }
            catch
            {
                if (token != _filingFactNoPreviewToken)
                {
                    return;
                }

                _peekedFirstFilingFactNo = string.Empty;
                AssignProposedFilingFactNos();
            }
        }

        /// <summary>
        /// 按确认写入时的项目、资料、子项顺序，为每条扫描行预排立档编号。
        /// </summary>
        private void AssignProposedFilingFactNos()
        {
            string placeholder = $"立档-电子-{DateTime.Now.Year}-??????";
            List<StockHardDiskPreviewRow> ordered = OrderPreviewRowsForFiling();
            if (string.IsNullOrWhiteSpace(_peekedFirstFilingFactNo) || ordered.Count == 0)
            {
                foreach (StockHardDiskPreviewRow row in PreviewRows)
                {
                    row.ProposedFilingFactNo = ordered.Contains(row) ? placeholder : string.Empty;
                }

                return;
            }

            IReadOnlyList<string> numbers = BusinessNoSequenceSupport.ExpandConsecutive(
                _peekedFirstFilingFactNo,
                ordered.Count);
            var numberByRow = new Dictionary<StockHardDiskPreviewRow, string>();
            for (int index = 0; index < ordered.Count; index++)
            {
                numberByRow[ordered[index]] = index < numbers.Count ? numbers[index] : placeholder;
            }

            foreach (StockHardDiskPreviewRow row in PreviewRows)
            {
                row.ProposedFilingFactNo = numberByRow.TryGetValue(row, out string? number)
                    ? number
                    : string.Empty;
            }
        }

        /// <summary>
        /// 与建档写入相同：先按年度+项目+资料名称归组，再按项目首次出现顺序展开子项。
        /// </summary>
        private List<StockHardDiskPreviewRow> OrderPreviewRowsForFiling()
        {
            var materials = PreviewRows
                .GroupBy(row => $"{row.Year}\u001f{row.ProjectName}\u001f{row.MaterialName}", StringComparer.Ordinal)
                .Select(group => group.ToList())
                .ToList();
            var projectOrder = new List<string>();
            var rowsByProject = new Dictionary<string, List<StockHardDiskPreviewRow>>(StringComparer.Ordinal);
            foreach (List<StockHardDiskPreviewRow> materialRows in materials)
            {
                StockHardDiskPreviewRow first = materialRows[0];
                string projectKey = $"{first.Year}\u001f{first.ProjectName}";
                if (!rowsByProject.TryGetValue(projectKey, out List<StockHardDiskPreviewRow>? projectRows))
                {
                    projectRows = new List<StockHardDiskPreviewRow>();
                    rowsByProject[projectKey] = projectRows;
                    projectOrder.Add(projectKey);
                }

                projectRows.AddRange(materialRows);
            }

            var ordered = new List<StockHardDiskPreviewRow>();
            foreach (string projectKey in projectOrder)
            {
                ordered.AddRange(rowsByProject[projectKey]);
            }

            return ordered;
        }

        private int CountPreviewFormNos()
        {
            return PreviewRows
                .Select(row => (Year: row.Year.Trim(), Project: row.ProjectName.Trim()))
                .Where(item => item.Year.Length > 0 && item.Project.Length > 0)
                .Distinct()
                .Count();
        }

        /// <summary>
        /// 预览本次将占用的建档申请单号。尚无项目时显示下一张；多个项目按当前号段连续顺延。不写库。
        /// </summary>
        private async Task RefreshPreviewFormNosAsync(int formCount)
        {
            int count = formCount <= 0 ? 1 : formCount;
            if (string.IsNullOrWhiteSpace(_peekedFirstFormNo))
            {
                int token = ++_formNoPreviewToken;
                try
                {
                    string first = await _archiveRegisterService.GenerateNextFormNoAsync();
                    if (token != _formNoPreviewToken)
                    {
                        return;
                    }

                    _peekedFirstFormNo = first?.Trim() ?? string.Empty;
                }
                catch
                {
                    if (token != _formNoPreviewToken)
                    {
                        return;
                    }

                    PreviewFormNoText = $"资-入-申-{DateTime.Now.Year}-????";
                    return;
                }
            }

            PreviewFormNoText = string.Join(
                "、",
                BusinessNoSequenceSupport.ExpandConsecutive(_peekedFirstFormNo, count));
        }

        private async Task RefreshBusinessNumberHintAsync()
        {
            int formCount = CountPreviewFormNos();
            await RefreshPreviewFormNosAsync(formCount);
            if (formCount <= 0 || string.IsNullOrWhiteSpace(Year))
            {
                BusinessNumberHint = "确认立档后：同一项目生成一条建档单号，整盘生成一个电子袋号。";
                return;
            }

            if (string.IsNullOrWhiteSpace(PreviewElectronicArchiveNo))
            {
                await RefreshPreviewElectronicArchiveNoAsync();
            }

            string previewBagNo = PreviewElectronicArchiveNo;
            BusinessNumberHint =
                $"确认立档后将生成 {formCount} 条建档单号（同一项目一张），电子袋号预计为 [{previewBagNo}]（确认写入时按当时库内最大号顺延；建档单号、电子袋号、立档编号的年度均取办理当时的日历年）。";
        }

        private async Task ShowSlotSnapshotAsync()
        {
            if (!ArchiveSlotLocationSupport.TryParseSlotLocation(
                    StorageLocation,
                    out string cabinetName,
                    out string side,
                    out int row,
                    out int column))
            {
                _dialogService.ShowMessage("当前档口无法解析，请先推荐空位或从列表选择后再查看快照。");
                return;
            }

            var cabinet = (await _cabinetService.GetAllCabinetsAsync())
                .FirstOrDefault(item => item.Type == CabinetType.MagneticDisk
                    && string.Equals(item.Name, cabinetName, StringComparison.OrdinalIgnoreCase));
            if (cabinet == null)
            {
                _dialogService.ShowMessage($"未找到柜号 [{cabinetName}] 对应的防磁磁盘柜。");
                return;
            }

            CabinetFace face = string.Equals(side, "B", StringComparison.OrdinalIgnoreCase)
                ? CabinetFace.B
                : CabinetFace.A;
            _dialogService.ShowCabinetOpenDialog(new CabinetOpenRequest
            {
                CabinetId = cabinet.Id,
                CabinetName = cabinet.Name,
                CabinetType = cabinet.Type,
                Face = face,
                LayerCount = cabinet.LayerCount,
                ColumnCount = cabinet.ColumnCount,
                TargetSlotCode = $"{row}-{column}",
                WidthCm = cabinet.Width,
                HeightCm = cabinet.Height,
                DepthCm = cabinet.Depth
            });
        }

        private async Task ConfirmAsync()
        {
            if (!_archiveRegisterService.IsArchiveAdminUser(_userContextService.CurrentUser))
            {
                _dialogService.ShowMessage("仅资料管理员可执行存量硬盘直办立档。");
                return;
            }

            if (PreviewRows.Count == 0)
            {
                _dialogService.ShowMessage("请先扫描硬盘目录。");
                return;
            }

            var request = BuildRequest();
            var errors = await _filingService.CollectCommitErrorsAsync(request, _userContextService.CurrentUser);
            if (errors.Count > 0)
            {
                _dialogService.ShowMessage(string.Join(Environment.NewLine, errors), "请先完善立档信息");
                return;
            }

            if (!HardDiskCapacityUnitConfirmationSupport.Confirm(_dialogService, CapacityText, DiskCode))
            {
                return;
            }

            string confirmText =
                $"即将把硬盘 [{DiskCode}] 作为数据盘登记，并按扫描结果直接立档。\n"
                + $"年度/项目：{Year} / {ProjectName}\n"
                + $"来源：{SourceType}　提供单位：{ProvideUnit}\n"
                + $"介质袋编号：{PreviewElectronicArchiveNo}\n"
                + $"物理位置编号：{StorageLocation}\n"
                + $"{PreviewSummary}\n"
                + $"{ExistingBagHint}\n"
                + $"{BusinessNumberHint}\n\n是否继续？";
            if (!_dialogService.ShowConfirm(confirmText, "确认存量直办立档"))
            {
                return;
            }

            IsBusy = true;
            _dialogService.SetBusyState(true);
            try
            {
                var result = await _filingService.CommitAsync(request, _userContextService.CurrentUser);

                if (!result.Succeeded)
                {
                    _dialogService.ShowError(result.Message);
                    return;
                }

                _dialogService.ShowMessage(result.Message + (result.FormNos.Count == 0
                    ? string.Empty
                    : Environment.NewLine + "建档单号：" + string.Join("、", result.FormNos)));
                await ResetForNextFilingAsync();
            }
            finally
            {
                _dialogService.SetBusyState(false);
                IsBusy = false;
            }
        }

        /// <summary>
        /// 立档成功后清空表单并恢复初始状态，便于连续办理下一盘。
        /// </summary>
        private async Task ResetForNextFilingAsync()
        {
            // 取消进行中的编号预览，避免异步回调把上一盘编号写回。
            _archiveNoPreviewToken++;
            _formNoPreviewToken++;
            _peekedFirstFormNo = string.Empty;
            _filingFactNoPreviewToken++;
            _peekedFirstFilingFactNo = string.Empty;

            ClearUserInputsForNextRound();
            SourceType = ArchiveRegisterDomainValues.SourceTypeInternal;
            ProvideUnit = ResolveDefaultInternalProvideUnit();
            ArchivePurpose = string.Empty;

            _suppressSlotResolve = true;
            try
            {
                SelectedSlotOption = null;
            }
            finally
            {
                _suppressSlotResolve = false;
            }

            StorageLocation = string.Empty;
            SlotOptions.Clear();

            await InitializeAsync();

            // WPF 可编辑 ComboBox：ItemsSource Clear/Replace 时常把旧 Text 写回绑定，
            // 导致年度/项目/类型等在初始化后仍残留上一盘内容，须再清一次。
            ClearUserInputsForNextRound();
            ForceNotifyEditableComboTexts();

            await GenerateDiskCodeAsync();
        }

        /// <summary>
        /// 清空本轮用户录入与扫描结果（保留/交由 Initialize 恢复的库管默认值与推荐档口）。
        /// </summary>
        private void ClearUserInputsForNextRound()
        {
            DiskCode = string.Empty;
            SerialNumber = string.Empty;
            AssetNumber = string.Empty;
            DiskType = string.Empty;
            Brand = string.Empty;
            CapacityValue = string.Empty;
            CapacityUnit = ElectronicMediaCapacitySupport.DefaultCapacityUnit;
            InterfaceType = string.Empty;
            FactoryDate = null;
            RootPath = string.Empty;
            Year = string.Empty;
            ProjectName = string.Empty;
            ProjectCode = string.Empty;
            ScanWarningText = string.Empty;
            ExistingBagHint = string.Empty;
            PreviewRows.Clear();
            ProjectHint = "请先扫描目录。";
            YearProjectHint = "填写年度或扫描目录后，可查看该年已有项目。";
            BusinessNumberHint = "确认立档后：同一项目生成一条建档单号，整盘生成一个电子袋号。";
            PreviewElectronicArchiveNo = string.Empty;
            OnPropertyChanged(nameof(PreviewSummary));
            OnPropertyChanged(nameof(PageTitle));
        }

        /// <summary>
        /// 强制刷新可编辑 ComboBox 的 Text 绑定（绕过 SetProperty 相等短路）。
        /// </summary>
        private void ForceNotifyEditableComboTexts()
        {
            OnPropertyChanged(nameof(DiskType));
            OnPropertyChanged(nameof(Brand));
            OnPropertyChanged(nameof(InterfaceType));
            OnPropertyChanged(nameof(RootPath));
            OnPropertyChanged(nameof(Year));
            OnPropertyChanged(nameof(ProjectName));
        }

        private static void Replace(ObservableCollection<string> target, IReadOnlyList<string> values, string preferred)
        {
            target.Clear();
            foreach (string value in values.Where(item => !string.IsNullOrWhiteSpace(item)).Select(item => item.Trim()).Distinct(StringComparer.Ordinal))
            {
                target.Add(value);
            }

            if (!string.IsNullOrWhiteSpace(preferred) && !target.Contains(preferred))
            {
                target.Insert(0, preferred);
            }
        }

        private StockHardDiskDirectFilingRequest BuildRequest()
        {
            var materials = PreviewRows
                .GroupBy(row => $"{row.Year}\u001f{row.ProjectName}\u001f{row.MaterialName}", StringComparer.Ordinal)
                .Select(group =>
                {
                    StockHardDiskPreviewRow first = group.First();
                    return new StockHardDiskMaterialDraft
                    {
                        Year = first.Year,
                        ProjectName = first.ProjectName,
                        MaterialName = first.MaterialName,
                        Items = group.Select(row => row.Item).ToList()
                    };
                })
                .ToList();

            return new StockHardDiskDirectFilingRequest
            {
                RootPath = RootPath,
                Year = Year,
                ProjectName = ProjectName,
                ProjectCode = ProjectCode,
                DiskCode = DiskCode,
                SerialNumber = SerialNumber,
                AssetNumber = AssetNumber?.Trim() ?? string.Empty,
                DiskType = DiskType,
                Brand = Brand,
                Capacity = CapacityText,
                InterfaceType = InterfaceType,
                FactoryDate = FactoryDate,
                StorageLocation = StorageLocation,
                SourceType = SourceType?.Trim() ?? string.Empty,
                ArchivePurpose = ArchivePurpose?.Trim() ?? string.Empty,
                ProvideUnit = ProvideUnit?.Trim() ?? string.Empty,
                Materials = materials
            };
        }

        /// <summary>
        /// 内部：提供单位默认为操作人部门（缺省资料室）；外来：若仍为内部默认值则清空以便填写。
        /// </summary>
        private void ApplyProvideUnitForSourceType()
        {
            string internalDefault = ResolveDefaultInternalProvideUnit();
            string next = _provideUnit;
            if (IsExternalSource)
            {
                if (string.Equals(next, internalDefault, StringComparison.Ordinal)
                    || string.Equals(next, ArchiveRegisterDomainValues.ProvideUnitArchiveRoom, StringComparison.Ordinal))
                {
                    next = string.Empty;
                }
            }
            else if (string.IsNullOrWhiteSpace(next))
            {
                next = internalDefault;
            }

            if (string.Equals(_provideUnit, next, StringComparison.Ordinal))
            {
                return;
            }

            _provideUnit = next;
            OnPropertyChanged(nameof(ProvideUnit));
        }

        /// <summary>内部来源默认提供单位：当前用户部门，缺省「资料室」。</summary>
        internal string ResolveDefaultInternalProvideUnit()
        {
            string dept = _userContextService.CurrentUser?.Department?.Trim() ?? string.Empty;
            return string.IsNullOrWhiteSpace(dept)
                ? ArchiveRegisterDomainValues.ProvideUnitArchiveRoom
                : dept;
        }

        private void PropagateDefaultSourceProvideUnit(string previousSource, string previousProvide)
        {
            if (_suppressSourceProvidePropagate)
            {
                return;
            }

            foreach (var row in PreviewRows)
            {
                bool sourceMatches = string.Equals(row.SourceType, previousSource, StringComparison.Ordinal);
                bool provideMatches = string.Equals(row.ProvideUnit, previousProvide, StringComparison.Ordinal);
                if (!sourceMatches && !provideMatches)
                {
                    continue;
                }

                row.ApplyPageDefaults(
                    sourceMatches ? SourceType : row.SourceType,
                    provideMatches || sourceMatches ? ProvideUnit : row.ProvideUnit);
            }
        }

        private void PropagateDefaultProvideUnit(string previousProvide)
        {
            if (_suppressSourceProvidePropagate)
            {
                return;
            }

            foreach (var row in PreviewRows)
            {
                if (string.Equals(row.ProvideUnit, previousProvide, StringComparison.Ordinal))
                {
                    row.ProvideUnit = ProvideUnit;
                }
            }
        }

        private void LoadDepartments()
        {
            try
            {
                Departments.Clear();
                foreach (Department department in _userService.GetAllDepartments())
                {
                    Departments.Add(department);
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine(ex.Message);
            }
        }

        /// <summary>
        /// 按资料类型解析所属子类域值。
        /// </summary>
        internal IReadOnlyList<string> ResolveSubCategoryOptions(string? materialCategory)
        {
            if (_pageDomainOptions == null)
            {
                return Array.Empty<string>();
            }

            if (string.Equals(materialCategory, ArchiveRegisterDomainValues.ElectronicMaterialCategoryDocument, StringComparison.Ordinal))
            {
                return _pageDomainOptions.ElectronicDocumentSubCategories;
            }

            if (string.Equals(materialCategory, ArchiveRegisterDomainValues.ElectronicMaterialCategoryData, StringComparison.Ordinal))
            {
                return _pageDomainOptions.ElectronicDataSubCategories;
            }

            if (string.Equals(materialCategory, ArchiveRegisterDomainValues.ElectronicMaterialCategorySoftware, StringComparison.Ordinal))
            {
                return _pageDomainOptions.ElectronicSoftwareSubCategories;
            }

            return Array.Empty<string>();
        }

        /// <summary>
        /// 扫描预览行的默认密级。
        /// </summary>
        internal string ResolveDefaultConfidentialLevel()
        {
            return ConfidentialLevelOptions.Contains(ArchiveRegisterDomainValues.ConfidentialLevelDefault)
                ? ArchiveRegisterDomainValues.ConfidentialLevelDefault
                : ConfidentialLevelOptions.FirstOrDefault() ?? ArchiveRegisterDomainValues.ConfidentialLevelDefault;
        }

        private static void EnsureOption(ObservableCollection<string> target, string? value)
        {
            string trimmed = value?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(trimmed)
                || target.Any(item => string.Equals(item, trimmed, StringComparison.Ordinal)))
            {
                return;
            }

            target.Insert(0, trimmed);
        }
    }

    /// <summary>
    /// 扫描预览行（来源 / 单位 / 资料类型 / 子类 / 密级可按子项编辑）。
    /// </summary>
    public sealed class StockHardDiskPreviewRow : ViewModelBase
    {
        private readonly StockHardDiskDirectFilingViewModel _owner;
        private bool _suppressProvideUnitApply;
        private bool _suppressSubCategoryWrite;
        private string _proposedFilingFactNo = string.Empty;
        private ObservableCollection<string> _availableSubCategories = new();

        public StockHardDiskPreviewRow(
            StockHardDiskDirectFilingViewModel owner,
            StockHardDiskMaterialDraft material,
            StockHardDiskItemDraft item)
        {
            _owner = owner ?? throw new ArgumentNullException(nameof(owner));
            Material = material ?? throw new ArgumentNullException(nameof(material));
            Item = item ?? throw new ArgumentNullException(nameof(item));
            EnsureDefaultsFromOwner();
        }

        public StockHardDiskMaterialDraft Material { get; }

        public StockHardDiskItemDraft Item { get; }

        public ObservableCollection<string> AvailableSubCategories
        {
            get => _availableSubCategories;
            private set => SetProperty(ref _availableSubCategories, value);
        }

        public string Year => string.IsNullOrWhiteSpace(Material.Year) ? _owner.Year : Material.Year;

        public string ProjectName => string.IsNullOrWhiteSpace(Material.ProjectName) ? _owner.ProjectName : Material.ProjectName;

        public string MaterialName => Material.MaterialName;

        public string ItemName => Item.ItemName;

        /// <summary>本资料子项的拟立档编号预览。确认写入前不占用号段。</summary>
        public string ProposedFilingFactNo
        {
            get => _proposedFilingFactNo;
            internal set => SetProperty(ref _proposedFilingFactNo, value);
        }

        public string OrganizationForm => Item.DataOrganizationForm;

        public string DataSizeText => ElectronicMediaCapacitySupport.FormatCapacityMb(Item.DataSizeMb);

        public string FileFolderCountText => Item.FileFolderCountText;

        public string FilingStoragePath => Item.FilingStoragePath;

        public string SourceType
        {
            get => Item.SourceType;
            set
            {
                string trimmed = value?.Trim() ?? string.Empty;
                if (string.Equals(Item.SourceType, trimmed, StringComparison.Ordinal))
                {
                    return;
                }

                Item.SourceType = trimmed;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsExternalSource));
                ApplyProvideUnitForSourceType();
            }
        }

        /// <summary>本子项资料来源是否为「外来」。</summary>
        public bool IsExternalSource =>
            string.Equals(SourceType, ArchiveRegisterDomainValues.SourceTypeExternal, StringComparison.Ordinal);

        public string ProvideUnit
        {
            get => Item.ProvideUnit;
            set
            {
                string trimmed = value ?? string.Empty;
                if (string.Equals(Item.ProvideUnit, trimmed, StringComparison.Ordinal))
                {
                    return;
                }

                Item.ProvideUnit = trimmed;
                OnPropertyChanged();
            }
        }

        public string MaterialCategory
        {
            get => Item.MaterialCategory;
            set
            {
                string trimmed = value?.Trim() ?? string.Empty;
                if (string.Equals(Item.MaterialCategory, trimmed, StringComparison.Ordinal))
                {
                    return;
                }

                Item.MaterialCategory = trimmed;
                OnPropertyChanged();
                RefreshSubCategoryOptions();
            }
        }

        public string SubCategory
        {
            get => Item.SubCategory;
            set
            {
                if (_suppressSubCategoryWrite)
                {
                    return;
                }

                string trimmed = value?.Trim() ?? string.Empty;
                if (string.Equals(Item.SubCategory, trimmed, StringComparison.Ordinal))
                {
                    return;
                }

                Item.SubCategory = trimmed;
                OnPropertyChanged();
            }
        }

        public string ConfidentialLevel
        {
            get => Item.ConfidentialLevel;
            set
            {
                string trimmed = value?.Trim() ?? string.Empty;
                if (string.Equals(Item.ConfidentialLevel, trimmed, StringComparison.Ordinal))
                {
                    return;
                }

                Item.ConfidentialLevel = trimmed;
                OnPropertyChanged();
            }
        }

        /// <summary>
        /// 按页面域值补齐默认来源 / 单位 / 密级 / 资料类型 / 子类，并刷新子类下拉。
        /// </summary>
        public void EnsureDefaultsFromOwner()
        {
            if (string.IsNullOrWhiteSpace(Item.SourceType)
                || (_owner.SourceTypeOptions.Count > 0 && !_owner.SourceTypeOptions.Contains(Item.SourceType)))
            {
                ApplyPageDefaults(_owner.SourceType, _owner.ProvideUnit);
            }
            else if (string.IsNullOrWhiteSpace(Item.ProvideUnit))
            {
                ApplyPageDefaults(Item.SourceType, _owner.ProvideUnit);
            }

            if (string.IsNullOrWhiteSpace(Item.ConfidentialLevel)
                || (_owner.ConfidentialLevelOptions.Count > 0
                    && !_owner.ConfidentialLevelOptions.Contains(Item.ConfidentialLevel)))
            {
                Item.ConfidentialLevel = _owner.ResolveDefaultConfidentialLevel();
                OnPropertyChanged(nameof(ConfidentialLevel));
            }

            if (string.IsNullOrWhiteSpace(Item.MaterialCategory)
                || (_owner.MaterialCategoryOptions.Count > 0
                    && !_owner.MaterialCategoryOptions.Contains(Item.MaterialCategory)))
            {
                Item.MaterialCategory = ArchiveRegisterDomainValues.ElectronicMaterialCategoryData;
                OnPropertyChanged(nameof(MaterialCategory));
            }

            RefreshSubCategoryOptions();
        }

        /// <summary>写入来源/提供单位（用于页面默认值下推）。</summary>
        public void ApplyPageDefaults(string? sourceType, string? provideUnit)
        {
            _suppressProvideUnitApply = true;
            try
            {
                string nextSource = string.IsNullOrWhiteSpace(sourceType)
                    ? ArchiveRegisterDomainValues.SourceTypeInternal
                    : sourceType.Trim();
                if (!string.Equals(Item.SourceType, nextSource, StringComparison.Ordinal))
                {
                    Item.SourceType = nextSource;
                    OnPropertyChanged(nameof(SourceType));
                    OnPropertyChanged(nameof(IsExternalSource));
                }

                string nextProvide = provideUnit ?? string.Empty;
                if (!IsExternalSource && string.IsNullOrWhiteSpace(nextProvide))
                {
                    nextProvide = _owner.ResolveDefaultInternalProvideUnit();
                }

                if (!string.Equals(Item.ProvideUnit, nextProvide, StringComparison.Ordinal))
                {
                    Item.ProvideUnit = nextProvide;
                    OnPropertyChanged(nameof(ProvideUnit));
                }
            }
            finally
            {
                _suppressProvideUnitApply = false;
            }
        }

        private void ApplyProvideUnitForSourceType()
        {
            if (_suppressProvideUnitApply)
            {
                return;
            }

            string internalDefault = _owner.ResolveDefaultInternalProvideUnit();
            if (IsExternalSource)
            {
                if (string.Equals(ProvideUnit, internalDefault, StringComparison.Ordinal)
                    || string.Equals(ProvideUnit, ArchiveRegisterDomainValues.ProvideUnitArchiveRoom, StringComparison.Ordinal))
                {
                    ProvideUnit = string.Empty;
                }

                return;
            }

            if (string.IsNullOrWhiteSpace(ProvideUnit))
            {
                ProvideUnit = internalDefault;
            }
        }

        private void RefreshSubCategoryOptions()
        {
            List<string> options = _owner.ResolveSubCategoryOptions(Item.MaterialCategory)
                .Where(item => !string.IsNullOrWhiteSpace(item))
                .Select(item => item.Trim())
                .Distinct(StringComparer.Ordinal)
                .ToList();
            string selected = ArchiveRegisterDomainValues.PickElectronicSubCategory(
                Item.MaterialCategory,
                options,
                Item.SubCategory);
            ApplySubCategoryOptions(options, selected, overwriteSelection: true);

            string category = Item.MaterialCategory?.Trim() ?? string.Empty;
            ComboBoxSelectionPreserveSupport.RebindOnUiIdle(() =>
            {
                if (!string.Equals(Item.MaterialCategory?.Trim(), category, StringComparison.Ordinal))
                {
                    return;
                }

                ApplySubCategoryOptions(options, Item.SubCategory?.Trim() ?? string.Empty, overwriteSelection: false);
            });
        }

        /// <summary>换掉子类下拉的列表实例，避免 DataGrid 里的 ComboBox 沿用旧项。</summary>
        private void ApplySubCategoryOptions(IReadOnlyList<string> options, string selected, bool overwriteSelection)
        {
            _suppressSubCategoryWrite = true;
            try
            {
                AvailableSubCategories = new ObservableCollection<string>(options);
                if (overwriteSelection && !string.Equals(Item.SubCategory, selected, StringComparison.Ordinal))
                {
                    Item.SubCategory = selected;
                }
            }
            finally
            {
                _suppressSubCategoryWrite = false;
            }

            OnPropertyChanged(nameof(SubCategory));
        }
    }
}
