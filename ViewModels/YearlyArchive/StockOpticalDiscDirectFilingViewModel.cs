using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using DocMgr.Models.Cabinets;
using DocMgr.Models.OpticalDiscMedia;
using DocMgr.Models.Shared;
using DocMgr.Models.Projects;
using DocMgr.Models.SystemSettings;
using DocMgr.Models.YearlyArchive;
using DocMgr.Services.Interfaces;
using DocMgr.Services.Shared;
using DocMgr.ViewModels.Base;
using DocMgr.ViewModels.Shared;

namespace DocMgr.ViewModels.YearlyArchive
{
    /// <summary>
    /// 存量光盘直办立档向导。
    /// </summary>
    public sealed class StockOpticalDiscDirectFilingViewModel : ViewModelBase
    {
        private readonly IStockOpticalDiscDirectFilingService _filingService;
        private readonly IArchiveRegisterService _archiveRegisterService;
        private readonly ICabinetService _cabinetService;
        private readonly IDialogService _dialogService;
        private readonly IUserContextService _userContextService;
        private readonly IUserService _userService;
        private readonly PageDbOperationQueue _pageDb = new();
        private ArchiveRegisterPageDomainOptions? _pageDomainOptions;
        private StockOpticalDiscDirectoryScanResult? _scan;
        private bool _suppressModeRebuild;
        private bool _suppressSourceProvidePropagate;
        private bool _suppressSlotResolve;

        private string _rootPath = string.Empty;
        private string _driveRootItemName = string.Empty;
        private string _driveRootMaterialName = string.Empty;
        private bool _hideExcludedPreviewRows;
        private readonly ICollectionView _previewRowView;
        private string _year = string.Empty;
        private string _projectName = string.Empty;
        private string _projectCode = string.Empty;
        private string _projectHint = "请先填写年度和项目，或扫描光盘后再填写。";
        private string _yearProjectHint = "填写年度后，可查看该年已有项目。确认立档只接受项目信息中已登记的项目。";
        private string _existingBagHint = string.Empty;
        private string _businessNumberHint = "确认立档后：同一项目生成一条建档单号，整张光盘生成一个电子袋号。光盘编号与介质袋编号相同。";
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
        private string _assignMode = AssignModeWholeDisc;
        private bool _canAssignByFolder;
        private bool _canAssignByProject;
        private bool _canAssignByYear;
        private bool _canAssignByExtension;
        private bool _ignoredContentAcknowledged;
        private HardDiskMediaReturnTargetLocationOption? _selectedSlotOption;
        private string _storageLocation = string.Empty;
        private string _scanWarningText = string.Empty;
        private bool _isBusy;
        private string _batchSourceType = string.Empty;
        private string _batchProvideUnit = string.Empty;
        private string _batchMaterialCategory = string.Empty;
        private string _batchSubCategory = string.Empty;
        private string _batchConfidentialLevel = string.Empty;
        private bool _suppressBatchProvide;

        public StockOpticalDiscDirectFilingViewModel(
            IStockOpticalDiscDirectFilingService filingService,
            IArchiveRegisterService archiveRegisterService,
            ICabinetService cabinetService,
            IDialogService dialogService,
            IUserContextService userContextService,
            IUserService userService)
        {
            _filingService = filingService;
            _archiveRegisterService = archiveRegisterService;
            _cabinetService = cabinetService;
            _dialogService = dialogService;
            _userContextService = userContextService;
            _userService = userService;

            PickRootCommand = new RelayCommand(_ => PickRoot(), _ => !IsBusy);
            ScanCommand = new RelayCommand(async _ => await _pageDb.RunAsync(ScanAsync), _ => !IsBusy && !string.IsNullOrWhiteSpace(RootPath));
            ViewYearProjectsCommand = new RelayCommand(_ => ViewYearProjects(), _ => !IsBusy);
            RecommendSlotCommand = new RelayCommand(async _ => await _pageDb.RunAsync(RecommendSlotAsync), _ => !IsBusy);
            ShowSlotSnapshotCommand = new RelayCommand(async _ => await _pageDb.RunAsync(ShowSlotSnapshotAsync), _ => !IsBusy && CanShowSlotSnapshot);
            ConfirmCommand = new RelayCommand(async _ => await _pageDb.RunAsync(ConfirmAsync), _ => !IsBusy);
            SelectAllExtensionsCommand = new RelayCommand(_ => SetIncluded(ExtensionRows, true), _ => !IsBusy && ExtensionRows.Count > 0);
            ClearExtensionsCommand = new RelayCommand(_ => SetIncluded(ExtensionRows, false), _ => !IsBusy && ExtensionRows.Count > 0);
            InvertExtensionsCommand = new RelayCommand(_ => InvertIncluded(ExtensionRows), _ => !IsBusy && ExtensionRows.Count > 0);
            SelectAllPreviewCommand = new RelayCommand(_ => SetIncluded(PreviewRows, true), _ => !IsBusy && PreviewRows.Count > 0);
            ClearPreviewCommand = new RelayCommand(_ => SetIncluded(PreviewRows, false), _ => !IsBusy && PreviewRows.Count > 0);
            InvertPreviewCommand = new RelayCommand(_ => InvertIncluded(PreviewRows), _ => !IsBusy && PreviewRows.Count > 0);
            ApplyPreviewBatchCommand = new RelayCommand(_ => ApplyPreviewBatch(), _ => !IsBusy && PreviewRows.Count > 0);

            _previewRowView = CollectionViewSource.GetDefaultView(PreviewRows);
            _previewRowView.Filter = FilterPreviewRow;
        }

        /// <summary>扫描预览。勾选「隐去不纳入」时不显示未纳入行。</summary>
        public ICollectionView PreviewRowsView => _previewRowView;

        /// <summary>为 true 时，扫描预览不显示未纳入的行。行仍保留，取消勾选后重新显示。</summary>
        public bool HideExcludedPreviewRows
        {
            get => _hideExcludedPreviewRows;
            set
            {
                if (SetProperty(ref _hideExcludedPreviewRows, value))
                {
                    _previewRowView.Refresh();
                }
            }
        }

        /// <summary>根目录可编辑下拉的初始盘符：D:\ 至 K:\。</summary>
        public ObservableCollection<string> RootPathOptions { get; } = new(
            Enumerable.Range('D', 'K' - 'D' + 1).Select(letter => $"{(char)letter}:\\"));

        public ObservableCollection<string> YearOptions { get; } = new();

        /// <summary>项目下拉。未写入项目信息的名称 <see cref="StockOpticalDiscProjectNameOption.IsRegistered"/> 为 false，列表中用中划线区分。</summary>
        public ObservableCollection<StockOpticalDiscProjectNameOption> ProjectNameOptions { get; } = new();
        public ObservableCollection<string> ArchivePurposeOptions { get; } = new();
        public ObservableCollection<string> SourceTypeOptions { get; } = new();
        public ObservableCollection<string> ConfidentialLevelOptions { get; } = new();
        public ObservableCollection<string> MaterialCategoryOptions { get; } = new();
        /// <summary>部门列表，供内部「提供单位」可编辑下拉绑定。</summary>
        public ObservableCollection<Department> Departments { get; } = new();
        public ObservableCollection<HardDiskMediaReturnTargetLocationOption> SlotOptions { get; } = new();
        public ObservableCollection<StockOpticalDiscPreviewRow> PreviewRows { get; } = new();

        /// <summary>按文件后缀指派资料子项时的过滤与组织行。子项名是后缀，资料名称用于把多个后缀归成一份资料。</summary>
        public ObservableCollection<StockOpticalDiscPreviewRow> ExtensionRows { get; } = new();

        /// <summary>把资料所属目录整体登记为一个子项。</summary>
        public const string AssignModeWholeDisc = "WholeDisc";

        /// <summary>所属目录一类资料：所选目录是资料名称，一级子目录是资料子项。</summary>
        public const string AssignModeFolder = "Folder";

        /// <summary>所属目录一个项目：一级子目录是资料名称，二级子目录是资料子项。</summary>
        public const string AssignModeProject = "Project";

        /// <summary>所属目录一个年度：一级子目录是项目，二级是资料名称，三级是资料子项。</summary>
        public const string AssignModeYear = "Year";

        /// <summary>按文件后缀指派资料子项。</summary>
        public const string AssignModeExtension = "Extension";

        public ICommand PickRootCommand { get; }
        public ICommand ScanCommand { get; }
        public ICommand ViewYearProjectsCommand { get; }
        public ICommand RecommendSlotCommand { get; }
        public ICommand ShowSlotSnapshotCommand { get; }
        public ICommand ConfirmCommand { get; }
        public ICommand SelectAllExtensionsCommand { get; }
        public ICommand ClearExtensionsCommand { get; }
        public ICommand InvertExtensionsCommand { get; }
        public ICommand SelectAllPreviewCommand { get; }
        public ICommand ClearPreviewCommand { get; }
        public ICommand InvertPreviewCommand { get; }
        public ICommand ApplyPreviewBatchCommand { get; }

        /// <summary>扫描预览批量赋值可选子类，随批量资料类型变化。</summary>
        public ObservableCollection<string> BatchSubCategoryOptions { get; } = new();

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

        /// <summary>登记方式。存量光盘直办固定为资料存档登记。</summary>
        public string RegistrationMethod => OpticalDiscMedium.RegistrationMethodArchive;

        public string RootPath
        {
            get => _rootPath;
            set
            {
                if (SetProperty(ref _rootPath, value))
                {
                    OnPropertyChanged(nameof(IsDriveRoot));
                    NotifyDriveRootInputVisibility();
                }
            }
        }

        /// <summary>当前目录是盘符根目录（如 D:\）时，没有末级文件夹名。</summary>
        public bool IsDriveRoot => ElectronicMediaItemSupport.IsDriveRoot(RootPath);

        /// <summary>盘符根目录且目录为子项级别时，子项名无法从文件夹解析，才显示输入框。</summary>
        public bool ShowDriveRootItemNameInput =>
            IsDriveRoot && string.Equals(AssignMode, AssignModeWholeDisc, StringComparison.Ordinal);

        /// <summary>盘符根目录且目录为子项级别或资料级别时，资料名无法从当前目录解析，才显示输入框。</summary>
        public bool ShowDriveRootMaterialNameInput =>
            IsDriveRoot
            && (string.Equals(AssignMode, AssignModeWholeDisc, StringComparison.Ordinal)
                || string.Equals(AssignMode, AssignModeFolder, StringComparison.Ordinal));

        /// <summary>盘符根目录下，目录为子项级别时由用户填写的子项名。</summary>
        public string DriveRootItemName
        {
            get => _driveRootItemName;
            set
            {
                if (SetProperty(ref _driveRootItemName, value))
                {
                    ApplyDriveRootNames();
                }
            }
        }

        /// <summary>盘符根目录下，目录为资料级别或子项级别时由用户填写的资料名。</summary>
        public string DriveRootMaterialName
        {
            get => _driveRootMaterialName;
            set
            {
                if (SetProperty(ref _driveRootMaterialName, value))
                {
                    ApplyDriveRootNames();
                }
            }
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
                    RefreshCatalogPaths();
                    foreach (StockOpticalDiscPreviewRow row in PreviewRows)
                    {
                        row.NotifyImplementYearChanged();
                    }
                    _pageDb.RunInBackground(RefreshPreviewElectronicArchiveNoAsync);
                    _pageDb.RunInBackground(RefreshExistingBagHintAsync);
                }
            }
        }

        public string ProjectName
        {
            get => _projectName;
            set
            {
                if (SetProperty(ref _projectName, value))
                {
                    EnsureProjectNameOption(value);
                    TryFillProjectCodeFromRegistered(value);
                    RefreshProjectHint();
                    RefreshCatalogPaths();
                    _pageDb.RunInBackground(RefreshExistingBagHintAsync);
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
        /// 介质袋编号预览。年度取办理当时的日历年，确认写入前不占用号段。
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

        /// <summary>页面标题：功能名 · 申请单号。</summary>
        public string PageTitle
        {
            get
            {
                string formNo = string.IsNullOrWhiteSpace(PreviewFormNoText)
                    ? "待生成申请单号"
                    : PreviewFormNoText.Trim();
                return $"存量光盘资料直办立档 · {formNo}";
            }
        }

        /// <summary>指派方式：所属目录一个子项、一类资料、一个项目、一个年度、按文件后缀指派资料子项。</summary>
        public string AssignMode
        {
            get => _assignMode;
            set
            {
                string normalized = string.IsNullOrWhiteSpace(value) ? AssignModeWholeDisc : value.Trim();
                if (!SetProperty(ref _assignMode, normalized))
                {
                    return;
                }

                IgnoredContentAcknowledged = false;
                ApplyDirectoryIdentityForMode(normalized);
                OnPropertyChanged(nameof(IsExtensionAssignMode));
                OnPropertyChanged(nameof(IsProjectAssignMode));
                OnPropertyChanged(nameof(IsYearAssignMode));
                OnPropertyChanged(nameof(IsProjectFormEnabled));
                NotifyDriveRootInputVisibility();
                OnPropertyChanged(nameof(IgnoreConfirmText));
                OnPropertyChanged(nameof(PreviewSummary));
                if (!_suppressModeRebuild)
                {
                    RebuildPreviewFromScan();
                    RefreshProjectHint();
                    _pageDb.RunInBackground(RefreshExistingBagHintAsync);
                }
                else
                {
                    OnPropertyChanged(nameof(HasUnassignedContent));
                }
            }
        }

        /// <summary>当前是否按文件后缀指派资料子项。</summary>
        public bool IsExtensionAssignMode =>
            string.Equals(AssignMode, AssignModeExtension, StringComparison.Ordinal);

        /// <summary>当前是否所属目录一个项目。</summary>
        public bool IsProjectAssignMode =>
            string.Equals(AssignMode, AssignModeProject, StringComparison.Ordinal);

        /// <summary>当前是否所属目录一个年度。</summary>
        public bool IsYearAssignMode =>
            string.Equals(AssignMode, AssignModeYear, StringComparison.Ordinal);

        /// <summary>年度指派时项目来自子目录，页面上的项目框不再填写。</summary>
        public bool IsProjectFormEnabled => !IsYearAssignMode;

        /// <summary>扫描结果含一级业务文件夹时，才可按所属目录一类资料指派。</summary>
        public bool CanAssignByFolder
        {
            get => _canAssignByFolder;
            private set => SetProperty(ref _canAssignByFolder, value);
        }

        /// <summary>存在资料子项级子目录时，才可按所属目录一个项目指派。</summary>
        public bool CanAssignByProject
        {
            get => _canAssignByProject;
            private set => SetProperty(ref _canAssignByProject, value);
        }

        /// <summary>存在项目、资料名称、资料子项三级子目录时，才可按所属目录一个年度指派。</summary>
        public bool CanAssignByYear
        {
            get => _canAssignByYear;
            private set => SetProperty(ref _canAssignByYear, value);
        }

        /// <summary>资料所属目录及其子目录存在带后缀的文件时，才可按文件后缀指派资料子项。</summary>
        public bool CanAssignByExtension
        {
            get => _canAssignByExtension;
            private set => SetProperty(ref _canAssignByExtension, value);
        }

        /// <summary>当前指派方式下，还有未纳入内容，确认前必须勾选忽略。</summary>
        public bool HasUnassignedContent
        {
            get
            {
                if (_scan == null)
                {
                    return false;
                }

                if (string.Equals(AssignMode, AssignModeFolder, StringComparison.Ordinal))
                {
                    return PreviewRows.Any(row => !row.Include) || _scan.LooseFileCount > 0;
                }

                if (IsProjectAssignMode)
                {
                    return PreviewRows.Any(row => !row.Include) || _scan.ProjectLooseFileCount > 0;
                }

                if (IsYearAssignMode)
                {
                    return PreviewRows.Any(row => !row.Include) || _scan.YearLooseFileCount > 0;
                }

                if (IsExtensionAssignMode)
                {
                    return ExtensionRows.Any(row => !row.Include)
                        || _scan.ExtensionlessFileCount > 0;
                }

                return false;
            }
        }

        /// <summary>忽略确认勾选的文案，随指派方式变化。</summary>
        public string IgnoreConfirmText => IsExtensionAssignMode
            ? "已确认忽略未纳入的后缀和无后缀文件"
            : IsYearAssignMode
                ? "已确认忽略未纳入的子项，以及年度、项目、资料目录中的散文件"
                : IsProjectAssignMode
                    ? "已确认忽略未纳入的子项，以及项目目录和资料目录中的散文件"
                    : "已确认忽略未纳入的文件夹和资料所属目录散文件";

        public bool IgnoredContentAcknowledged
        {
            get => _ignoredContentAcknowledged;
            set => SetProperty(ref _ignoredContentAcknowledged, value);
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
                var included = PreviewRows.Where(row => row.Include).ToList();
                int materials = CountRegisterMaterials(included);
                if (IsYearAssignMode)
                {
                    int projects = included
                        .Select(row => row.ProjectName.Trim())
                        .Where(name => !string.IsNullOrWhiteSpace(name))
                        .Distinct(StringComparer.Ordinal)
                        .Count();
                    return $"本次纳入 {projects} 个项目、{materials} 份资料、{included.Count} 个子项。编目路径按年度/项目/资料/子项生成，不改写光盘目录。";
                }

                return $"本次纳入 {materials} 份资料、{included.Count} 个子项。编目路径按年度/项目/资料/子项生成，不改写光盘目录。";
            }
        }

        /// <summary>加载域值与推荐档口。</summary>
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

            await LoadSlotOptionsAsync();
            await RecommendSlotAsync();
            await RefreshPreviewFormNosAsync(CountPreviewFormNos());
            await RefreshPreviewFilingFactNoAsync();
        }

        /// <summary>预览行的资料名称、子项或纳入状态变化后刷新摘要。</summary>
        internal void NotifyPreviewChanged()
        {
            OnPropertyChanged(nameof(PreviewSummary));
            OnPropertyChanged(nameof(HasUnassignedContent));
            AssignProposedFilingFactNos();
            CommandManager.InvalidateRequerySuggested();
            RefreshExcludedPreviewFilter();
            _pageDb.RunInBackground(RefreshBusinessNumberHintAsync);
            if (IsYearAssignMode)
            {
                RefreshProjectHint();
                _pageDb.RunInBackground(RefreshExistingBagHintAsync);
            }
        }

        /// <summary>扫描预览批量赋值的来源。</summary>
        public string BatchSourceType
        {
            get => _batchSourceType;
            set
            {
                string trimmed = value?.Trim() ?? string.Empty;
                if (!SetProperty(ref _batchSourceType, trimmed))
                {
                    return;
                }

                OnPropertyChanged(nameof(IsBatchExternalSource));
                ApplyBatchProvideUnitForSourceType();
            }
        }

        /// <summary>批量来源是否为「外来」。</summary>
        public bool IsBatchExternalSource =>
            string.Equals(BatchSourceType, ArchiveRegisterDomainValues.SourceTypeExternal, StringComparison.Ordinal);

        /// <summary>扫描预览批量赋值的提供单位。</summary>
        public string BatchProvideUnit
        {
            get => _batchProvideUnit;
            set => SetProperty(ref _batchProvideUnit, value ?? string.Empty);
        }

        /// <summary>扫描预览批量赋值的资料类型。</summary>
        public string BatchMaterialCategory
        {
            get => _batchMaterialCategory;
            set
            {
                string trimmed = value?.Trim() ?? string.Empty;
                if (!SetProperty(ref _batchMaterialCategory, trimmed))
                {
                    return;
                }

                RefreshBatchSubCategoryOptions();
            }
        }

        /// <summary>扫描预览批量赋值的子类。</summary>
        public string BatchSubCategory
        {
            get => _batchSubCategory;
            set => SetProperty(ref _batchSubCategory, value?.Trim() ?? string.Empty);
        }

        /// <summary>扫描预览批量赋值的密级。</summary>
        public string BatchConfidentialLevel
        {
            get => _batchConfidentialLevel;
            set => SetProperty(ref _batchConfidentialLevel, value?.Trim() ?? string.Empty);
        }

        /// <summary>把已填写的批量字段写入当前扫描预览行。留空的字段保持各行原值。</summary>
        private void ApplyPreviewBatch()
        {
            bool hasSource = !string.IsNullOrWhiteSpace(BatchSourceType);
            bool hasProvideUnit = !string.IsNullOrWhiteSpace(BatchProvideUnit);
            bool hasCategory = !string.IsNullOrWhiteSpace(BatchMaterialCategory);
            bool hasSubCategory = !string.IsNullOrWhiteSpace(BatchSubCategory);
            bool hasConfidential = !string.IsNullOrWhiteSpace(BatchConfidentialLevel);
            if (!hasSource && !hasProvideUnit && !hasCategory && !hasSubCategory && !hasConfidential)
            {
                _dialogService.ShowMessage("请先填写要批量赋值的来源、提供单位、资料类型、子类或密级。");
                return;
            }

            foreach (StockOpticalDiscPreviewRow row in PreviewRows.ToList())
            {
                if (hasSource)
                {
                    row.SourceType = BatchSourceType;
                }

                if (hasProvideUnit)
                {
                    row.ProvideUnit = BatchProvideUnit;
                }

                if (hasCategory)
                {
                    row.MaterialCategory = BatchMaterialCategory;
                }

                if (hasSubCategory)
                {
                    row.SubCategory = BatchSubCategory;
                }

                if (hasConfidential)
                {
                    row.ConfidentialLevel = BatchConfidentialLevel;
                }
            }
        }

        private void ApplyBatchProvideUnitForSourceType()
        {
            if (_suppressBatchProvide || string.IsNullOrWhiteSpace(BatchSourceType))
            {
                return;
            }

            if (IsBatchExternalSource)
            {
                string internalDefault = ResolveDefaultInternalProvideUnit();
                if (string.Equals(BatchProvideUnit, internalDefault, StringComparison.Ordinal)
                    || string.Equals(BatchProvideUnit, ArchiveRegisterDomainValues.ProvideUnitArchiveRoom, StringComparison.Ordinal))
                {
                    BatchProvideUnit = string.Empty;
                }

                return;
            }

            if (string.IsNullOrWhiteSpace(BatchProvideUnit))
            {
                BatchProvideUnit = ResolveDefaultInternalProvideUnit();
            }
        }

        private void RefreshBatchSubCategoryOptions()
        {
            IReadOnlyList<string> options = ResolveSubCategoryOptions(BatchMaterialCategory);
            string captured = BatchSubCategory;
            BatchSubCategoryOptions.Clear();
            foreach (string option in options.Where(item => !string.IsNullOrWhiteSpace(item)).Select(item => item.Trim()).Distinct(StringComparer.Ordinal))
            {
                BatchSubCategoryOptions.Add(option);
            }

            if (!string.IsNullOrWhiteSpace(captured) && !BatchSubCategoryOptions.Contains(captured))
            {
                BatchSubCategory = string.Empty;
            }
        }

        private void SetIncluded(IEnumerable<StockOpticalDiscPreviewRow> rows, bool include)
        {
            foreach (StockOpticalDiscPreviewRow row in rows.ToList())
            {
                row.SetIncludeWithoutNotify(include);
            }

            NotifyPreviewChanged();
        }

        private void InvertIncluded(IEnumerable<StockOpticalDiscPreviewRow> rows)
        {
            foreach (StockOpticalDiscPreviewRow row in rows.ToList())
            {
                row.SetIncludeWithoutNotify(!row.Include);
            }

            NotifyPreviewChanged();
        }

        /// <summary>按资料类型解析所属子类域值。</summary>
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

        /// <summary>扫描预览行的默认密级。</summary>
        internal string ResolveDefaultConfidentialLevel()
        {
            return ConfidentialLevelOptions.Contains(ArchiveRegisterDomainValues.ConfidentialLevelDefault)
                ? ArchiveRegisterDomainValues.ConfidentialLevelDefault
                : ConfidentialLevelOptions.FirstOrDefault() ?? ArchiveRegisterDomainValues.ConfidentialLevelDefault;
        }

        /// <summary>内部来源默认提供单位：当前用户部门，缺省「资料室」。</summary>
        internal string ResolveDefaultInternalProvideUnit()
        {
            string dept = _userContextService.CurrentUser?.Department?.Trim() ?? string.Empty;
            return string.IsNullOrWhiteSpace(dept)
                ? ArchiveRegisterDomainValues.ProvideUnitArchiveRoom
                : dept;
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
            ProjectNameOptions.Clear();
            foreach (ProjectInfo project in _filingService.ListProjectsByYear(Year))
            {
                string name = project.ProjectName?.Trim() ?? string.Empty;
                if (string.IsNullOrWhiteSpace(name)
                    || ProjectNameOptions.Any(item => string.Equals(item.Name, name, StringComparison.Ordinal)))
                {
                    continue;
                }

                ProjectNameOptions.Add(new StockOpticalDiscProjectNameOption(name, project.Id > 0));
            }

            EnsureProjectNameOption(current);
        }

        /// <summary>
        /// 把手输或目录带入的项目名放进下拉。已在项目信息中的保持正常文字，其余在列表里用中划线。
        /// </summary>
        private void EnsureProjectNameOption(string? value)
        {
            string trimmed = value?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(trimmed)
                || ProjectNameOptions.Any(item => string.Equals(item.Name, trimmed, StringComparison.Ordinal)))
            {
                return;
            }

            bool registered = _filingService.FindProject(Year, trimmed) != null;
            ProjectNameOptions.Insert(0, new StockOpticalDiscProjectNameOption(trimmed, registered));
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

        private void PickRoot()
        {
            string? folder = _dialogService.PickFolder("选择资料所属目录");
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
                StockOpticalDiscDirectoryScanResult result;
                using (_dialogService.ShowOperationProgress("扫描光盘", "正在读取光盘目录。光盘较慢时请稍候，窗口仍可移动。"))
                {
                    string rootPath = RootPath;
                    result = await Task.Run(() => _filingService.ScanDirectory(rootPath));
                }

                if (!result.Succeeded)
                {
                _scan = null;
                PreviewRows.Clear();
                ExtensionRows.Clear();
                ScanWarningText = string.Empty;
                CanAssignByFolder = false;
                CanAssignByProject = false;
                CanAssignByYear = false;
                CanAssignByExtension = false;
                _dialogService.ShowMessage(result.ErrorMessage, "目录扫描");
                    NotifyPreviewChanged();
                    return;
                }

                _scan = result;
                IgnoredContentAcknowledged = false;
                BuildExtensionRows(result);
                _suppressModeRebuild = true;
                try
                {
                    CanAssignByFolder = result.Folders.Count > 0;
                    CanAssignByProject = result.ProjectItems.Count > 0;
                    CanAssignByYear = result.YearItems.Count > 0;
                    CanAssignByExtension = result.Extensions.Count > 0;
                    AssignMode = result.Folders.Count == 0 ? AssignModeWholeDisc : AssignModeFolder;
                }
                finally
                {
                    _suppressModeRebuild = false;
                }

                ScanWarningText = result.Warnings.Count == 0
                    ? string.Empty
                    : string.Join(Environment.NewLine, result.Warnings);
                ApplyDirectoryIdentityForMode(AssignMode);
                ApplyDriveRootNames();
                RebuildPreviewFromScan();
                RefreshProjectHint();
                RefreshYearProjectHint();
                await RefreshExistingBagHintAsync();
                await RefreshPreviewElectronicArchiveNoAsync();
                await RefreshBusinessNumberHintAsync();
            }
            catch (Exception ex)
            {
                _scan = null;
                PreviewRows.Clear();
                ExtensionRows.Clear();
                ScanWarningText = string.Empty;
                CanAssignByFolder = false;
                CanAssignByProject = false;
                CanAssignByYear = false;
                CanAssignByExtension = false;
                NotifyPreviewChanged();
                _dialogService.ShowError("扫描光盘失败：" + ex.Message);
            }
            finally
            {
                _dialogService.SetBusyState(false);
                IsBusy = false;
            }
        }

        private void RebuildPreviewFromScan()
        {
            PreviewRows.Clear();
            if (_scan?.WholeDisc == null)
            {
                NotifyPreviewChanged();
                return;
            }

            RefreshCatalogPaths();
            if (IsExtensionAssignMode)
            {
                foreach (var row in ExtensionRows)
                {
                    PreviewRows.Add(row);
                }
            }
            else if (IsYearAssignMode && _scan.YearItems.Count > 0)
            {
                foreach (var item in _scan.YearItems)
                {
                    PreviewRows.Add(new StockOpticalDiscPreviewRow(this, item));
                }
            }
            else if (IsProjectAssignMode && _scan.ProjectItems.Count > 0)
            {
                foreach (var item in _scan.ProjectItems)
                {
                    PreviewRows.Add(new StockOpticalDiscPreviewRow(this, item));
                }
            }
            else if (string.Equals(AssignMode, AssignModeFolder, StringComparison.Ordinal) && _scan.Folders.Count > 0)
            {
                foreach (var folder in _scan.Folders)
                {
                    PreviewRows.Add(new StockOpticalDiscPreviewRow(this, folder));
                }
            }
            else
            {
                PreviewRows.Add(new StockOpticalDiscPreviewRow(this, _scan.WholeDisc));
            }

            NotifyPreviewChanged();
        }

        private bool FilterPreviewRow(object item)
        {
            if (!_hideExcludedPreviewRows)
            {
                return true;
            }

            return item is StockOpticalDiscPreviewRow row && row.Include;
        }

        /// <summary>
        /// 纳入勾选常发生在表格单元格编辑中，延后刷新，避免编辑事务尚未结束时刷新视图。
        /// </summary>
        private void RefreshExcludedPreviewFilter()
        {
            if (!_hideExcludedPreviewRows)
            {
                return;
            }

            Dispatcher? dispatcher = Application.Current?.Dispatcher;
            if (dispatcher == null)
            {
                return;
            }

            dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
            {
                if (_hideExcludedPreviewRows)
                {
                    _previewRowView.Refresh();
                }
            });
        }

        private void BuildExtensionRows(StockOpticalDiscDirectoryScanResult result)
        {
            ExtensionRows.Clear();
            foreach (var draft in result.Extensions)
            {
                var row = new StockOpticalDiscPreviewRow(this, draft);
                row.EnsureDefaultsFromOwner();
                ExtensionRows.Add(row);
            }
        }

        private void RefreshCatalogPaths()
        {
            if (_scan == null)
            {
                return;
            }

            ApplyCatalogPath(_scan.WholeDisc);
            foreach (var folder in _scan.Folders)
            {
                ApplyCatalogPath(folder);
            }

            foreach (var item in _scan.ProjectItems)
            {
                ApplyCatalogPath(item);
            }

            foreach (var item in _scan.YearItems)
            {
                ApplyCatalogPath(item);
            }

            foreach (var extension in _scan.Extensions)
            {
                ApplyCatalogPath(extension);
            }

            foreach (var row in PreviewRows)
            {
                row.NotifyCatalogPath();
            }
        }

        private void ApplyCatalogPath(StockOpticalDiscItemDraft? draft)
        {
            if (draft == null)
            {
                return;
            }

            string projectName = string.IsNullOrWhiteSpace(draft.CatalogProjectName)
                ? ProjectName
                : draft.CatalogProjectName;
            draft.FilingStoragePath = StockOpticalDiscDirectFilingDirectorySupport.BuildCatalogPath(
                Year,
                projectName,
                draft.MaterialName,
                draft.ItemName);
        }

        private async Task RecommendSlotAsync()
        {
            await LoadSlotOptionsAsync();
            string? recommended = await _filingService.RecommendDataSlotLocationAsync();
            if (string.IsNullOrWhiteSpace(recommended))
            {
                _dialogService.ShowMessage("未找到仍有容量的年度数据光盘专用档口，请先在磁盘柜开柜界面完成设置。");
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
            if (IsYearAssignMode)
            {
                _dialogService.ShowMessage("所属目录一个年度时，项目来自子目录，请在扫描预览中修改。", "年度已有项目");
                return;
            }

            if (string.IsNullOrWhiteSpace(Year))
            {
                _dialogService.ShowMessage("请先填写年度，再查看该年已有项目。", "年度已有项目");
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
            EnsureProjectNameOption(ProjectName);
            RefreshProjectHint();
            _pageDb.RunInBackground(RefreshExistingBagHintAsync);
        }

        private void ApplyDirectoryIdentityForMode(string mode)
        {
            if (_scan == null)
            {
                return;
            }

            string leafName = StockOpticalDiscDirectFilingDirectorySupport.ResolveLeafFolderName(_scan.RootPath);
            if (string.IsNullOrWhiteSpace(leafName))
            {
                return;
            }

            if (string.Equals(mode, AssignModeProject, StringComparison.Ordinal))
            {
                if (!string.Equals(ProjectName, leafName, StringComparison.Ordinal))
                {
                    ProjectName = leafName;
                }

                return;
            }

            if (string.Equals(mode, AssignModeYear, StringComparison.Ordinal)
                && !string.Equals(Year, leafName, StringComparison.Ordinal))
            {
                Year = leafName;
            }
        }

        private void NotifyDriveRootInputVisibility()
        {
            OnPropertyChanged(nameof(ShowDriveRootItemNameInput));
            OnPropertyChanged(nameof(ShowDriveRootMaterialNameInput));
        }

        /// <summary>
        /// 盘符根目录没有末级文件夹名。子项名、资料名用仍显示的输入框写入对应草稿。
        /// </summary>
        private void ApplyDriveRootNames()
        {
            if (_scan == null || !ElectronicMediaItemSupport.IsDriveRoot(_scan.RootPath))
            {
                return;
            }

            string itemName = DriveRootItemName?.Trim() ?? string.Empty;
            string materialName = DriveRootMaterialName?.Trim() ?? string.Empty;
            if (_scan.WholeDisc != null)
            {
                _scan.WholeDisc.ItemName = itemName;
                _scan.WholeDisc.MaterialName = materialName;
            }

            foreach (StockOpticalDiscItemDraft folder in _scan.Folders)
            {
                folder.MaterialName = materialName;
            }

            foreach (StockOpticalDiscItemDraft extension in _scan.Extensions)
            {
                extension.MaterialName = materialName;
            }

            RefreshCatalogPaths();
            foreach (StockOpticalDiscPreviewRow row in PreviewRows)
            {
                row.NotifyIdentityChanged();
            }

            foreach (StockOpticalDiscPreviewRow row in ExtensionRows)
            {
                row.NotifyIdentityChanged();
            }

            NotifyPreviewChanged();
        }

        private static int CountRegisterMaterials(IEnumerable<StockOpticalDiscPreviewRow> included)
        {
            return included
                .Select(row => row.Item.CatalogProjectName.Trim() + "\u001f" + row.MaterialName.Trim())
                .Distinct(StringComparer.Ordinal)
                .Count();
        }

        private void RefreshProjectHint()
        {
            if (IsYearAssignMode)
            {
                var missing = ListUnregisteredProjectNames();
                ProjectHint = missing.Count == 0
                    ? "项目名称取自所属目录的下一级文件夹，可在扫描预览中修改。这些项目须已在项目信息中登记，确认立档不会新建项目。"
                    : $"下列项目尚未写入项目信息，确认立档将被拒绝：{string.Join("、", missing)}。请先在「项目信息」中登记。";
                return;
            }

            if (string.IsNullOrWhiteSpace(Year) || string.IsNullOrWhiteSpace(ProjectName))
            {
                ProjectHint = IsProjectAssignMode
                    ? "年度仍在上方填写。项目名称须已在项目信息中登记，可改成编目用的已有项目名。本页不会新建项目。"
                    : "请填写年度，并选用项目信息中已有的项目。光盘目录不要求包含年度、项目文件夹。";
                return;
            }

            var project = _filingService.FindProject(Year, ProjectName);
            ProjectHint = project == null
                ? $"项目信息中没有实施年度 {Year.Trim()}、项目名称「{ProjectName.Trim()}」。请先登记，或改用已有名称。本页确认立档不会新建项目。"
                : $"已匹配项目：{project.ProjectName}（{project.ImplementYear}）";
        }

        private void RefreshYearProjectHint(IReadOnlyList<ProjectInfo>? projects = null)
        {
            if (string.IsNullOrWhiteSpace(Year))
            {
                YearProjectHint = "填写年度后，可查看该年已有项目。确认立档只接受项目信息中已登记的项目。";
                return;
            }

            IReadOnlyList<ProjectInfo> yearProjects = projects ?? _filingService.ListProjectsByYear(Year);
            int projectInfoCount = yearProjects.Count(item => item.Id > 0);
            YearProjectHint = projectInfoCount == 0
                ? $"项目信息中尚无 {Year.Trim()} 年度项目。请先在「项目信息」中登记，本页确认立档不会新建项目。"
                : $"{Year.Trim()} 年度项目信息已有 {projectInfoCount} 个项目。请采用已有名称；未登记的名称不能在本页立档。";
        }

        private IReadOnlyList<string> ListUnregisteredProjectNames()
        {
            string year = Year?.Trim() ?? string.Empty;
            if (year.Length != 4 || !year.All(char.IsDigit))
            {
                return Array.Empty<string>();
            }

            return PreviewRows
                .Where(row => row.Include)
                .Select(row => row.ProjectName.Trim())
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .Distinct(StringComparer.Ordinal)
                .Where(name => _filingService.FindProject(year, name) == null)
                .ToList();
        }

        private async Task RefreshExistingBagHintAsync()
        {
            if (IsYearAssignMode)
            {
                if (string.IsNullOrWhiteSpace(Year))
                {
                    ExistingBagHint = "填写四位年度后，这里显示各项目已有的电子光盘袋。";
                    return;
                }

                var names = PreviewRows
                    .Where(row => row.Include)
                    .Select(row => row.ProjectName.Trim())
                    .Where(name => !string.IsNullOrWhiteSpace(name))
                    .Distinct(StringComparer.Ordinal)
                    .OrderBy(name => name, StringComparer.Ordinal)
                    .ToList();
                if (names.Count == 0)
                {
                    ExistingBagHint = "纳入子项后，这里显示各项目已有的电子光盘袋。";
                    return;
                }

                var parts = new List<string>(names.Count);
                foreach (string name in names)
                {
                    int bagCount = await _filingService.CountExistingOpticalDiscBagsAsync(name, Year);
                    parts.Add(bagCount <= 0 ? $"{name}尚无光盘袋" : $"{name}已有 {bagCount} 袋");
                }

                ExistingBagHint = "各项目写入同一张光盘。" + string.Join("；", parts) + "。";
                return;
            }

            if (string.IsNullOrWhiteSpace(Year) || string.IsNullOrWhiteSpace(ProjectName))
            {
                ExistingBagHint = string.Empty;
                return;
            }

            int count = await _filingService.CountExistingOpticalDiscBagsAsync(ProjectName, Year);
            ExistingBagHint = count <= 0
                ? "该年度/项目尚无电子光盘袋，本次将建立第一袋。"
                : $"该年度/项目已有 {count} 个电子光盘袋，本次将新建立第 {count + 1} 袋。";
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
        /// 预览本次各纳入子项将占用的电子立档编号。不写库。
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
        /// 按确认写入时的项目、资料、子项顺序，为已纳入的预览行预排立档编号。未纳入的行留空。
        /// </summary>
        private void AssignProposedFilingFactNos()
        {
            string placeholder = $"立档-电子-{DateTime.Now.Year}-??????";
            List<StockOpticalDiscPreviewRow> ordered = OrderIncludedPreviewRowsForFiling();
            if (string.IsNullOrWhiteSpace(_peekedFirstFilingFactNo) || ordered.Count == 0)
            {
                foreach (StockOpticalDiscPreviewRow row in PreviewRows)
                {
                    row.ProposedFilingFactNo = ordered.Contains(row) ? placeholder : string.Empty;
                }

                return;
            }

            IReadOnlyList<string> numbers = BusinessNoSequenceSupport.ExpandConsecutive(
                _peekedFirstFilingFactNo,
                ordered.Count);
            var numberByRow = new Dictionary<StockOpticalDiscPreviewRow, string>();
            for (int index = 0; index < ordered.Count; index++)
            {
                numberByRow[ordered[index]] = index < numbers.Count ? numbers[index] : placeholder;
            }

            foreach (StockOpticalDiscPreviewRow row in PreviewRows)
            {
                row.ProposedFilingFactNo = numberByRow.TryGetValue(row, out string? number)
                    ? number
                    : string.Empty;
            }
        }

        /// <summary>
        /// 与建档写入相同：先按项目与资料名称归组，再按项目首次出现顺序展开已纳入子项。
        /// </summary>
        private List<StockOpticalDiscPreviewRow> OrderIncludedPreviewRowsForFiling()
        {
            bool yearMode = IsYearAssignMode;
            var materials = PreviewRows
                .Where(row => row.Include)
                .GroupBy(row => (
                    Project: yearMode ? row.ProjectName.Trim() : string.Empty,
                    Material: row.MaterialName.Trim()))
                .Select(group => group.ToList())
                .ToList();
            var projectOrder = new List<string>();
            var rowsByProject = new Dictionary<string, List<StockOpticalDiscPreviewRow>>(StringComparer.Ordinal);
            foreach (List<StockOpticalDiscPreviewRow> materialRows in materials)
            {
                string projectName = yearMode
                    ? materialRows[0].ProjectName.Trim()
                    : ProjectName?.Trim() ?? string.Empty;
                if (!rowsByProject.TryGetValue(projectName, out List<StockOpticalDiscPreviewRow>? projectRows))
                {
                    projectRows = new List<StockOpticalDiscPreviewRow>();
                    rowsByProject[projectName] = projectRows;
                    projectOrder.Add(projectName);
                }

                projectRows.AddRange(materialRows);
            }

            var ordered = new List<StockOpticalDiscPreviewRow>();
            foreach (string projectName in projectOrder)
            {
                ordered.AddRange(rowsByProject[projectName]);
            }

            return ordered;
        }

        private int CountPreviewFormNos()
        {
            return PreviewRows
                .Where(row => row.Include)
                .Select(row => row.ProjectName.Trim())
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .Distinct(StringComparer.Ordinal)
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
                BusinessNumberHint = "确认立档后：同一项目生成一条建档单号，整张光盘生成一个电子袋号。光盘编号与介质袋编号相同。";
                return;
            }

            if (string.IsNullOrWhiteSpace(PreviewElectronicArchiveNo))
            {
                await RefreshPreviewElectronicArchiveNoAsync();
            }

            BusinessNumberHint =
                $"确认立档后将生成 {formCount} 条建档单号（同一项目一张），电子袋号预计为 [{PreviewElectronicArchiveNo}]（确认写入时按当时库内最大号顺延）。光盘编号与介质袋编号相同。";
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
                _dialogService.ShowMessage("仅资料管理员可执行存量光盘直办立档。");
                return;
            }

            if (_scan == null)
            {
                _dialogService.ShowMessage("请先扫描光盘目录。");
                return;
            }

            if (!PreviewRows.Any(row => row.Include))
            {
                _dialogService.ShowMessage(IsExtensionAssignMode
                    ? "请至少纳入一个后缀作为资料子项。"
                    : "请至少纳入一个子项。");
                return;
            }

            var request = BuildRequest();
            var errors = await _filingService.CollectCommitErrorsAsync(request, _userContextService.CurrentUser);
            if (errors.Count > 0)
            {
                _dialogService.ShowMessage(string.Join(Environment.NewLine, errors), "请先完善立档信息");
                return;
            }

            string projectText = IsYearAssignMode
                ? string.Join(
                    "、",
                    PreviewRows.Where(row => row.Include)
                        .Select(row => row.ProjectName.Trim())
                        .Where(name => !string.IsNullOrWhiteSpace(name))
                        .Distinct(StringComparer.Ordinal))
                : ProjectName;
            string confirmText =
                $"即将把这张光盘登记为数据光盘，并按指派结果直接立档。光盘编号与介质袋编号相同，系统不改写光盘目录。\n"
                + $"年度/项目：{Year} / {projectText}\n"
                + $"来源：{SourceType}　提供单位：{ProvideUnit}\n"
                + $"介质袋编号：{PreviewElectronicArchiveNo}\n"
                + $"物理位置编号：{StorageLocation}\n"
                + $"{PreviewSummary}\n"
                + $"{ExistingBagHint}\n"
                + $"{BusinessNumberHint}\n\n是否继续？";
            if (!_dialogService.ShowConfirm(confirmText, "确认存量光盘直办立档"))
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

        private async Task ResetForNextFilingAsync()
        {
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
            ClearUserInputsForNextRound();
            ForceNotifyEditableComboTexts();
        }

        private void ClearUserInputsForNextRound()
        {
            RootPath = string.Empty;
            DriveRootItemName = string.Empty;
            DriveRootMaterialName = string.Empty;
            Year = string.Empty;
            ProjectName = string.Empty;
            ProjectCode = string.Empty;
            ScanWarningText = string.Empty;
            ExistingBagHint = string.Empty;
            _scan = null;
            HideExcludedPreviewRows = false;
            PreviewRows.Clear();
            ExtensionRows.Clear();
            CanAssignByFolder = false;
            CanAssignByProject = false;
            CanAssignByYear = false;
            CanAssignByExtension = false;
            _suppressModeRebuild = true;
            try
            {
                AssignMode = AssignModeWholeDisc;
            }
            finally
            {
                _suppressModeRebuild = false;
            }

            IgnoredContentAcknowledged = false;
            ProjectHint = "请先填写年度和项目，或扫描光盘后再填写。";
            YearProjectHint = "填写年度后，可查看该年已有项目。确认立档只接受项目信息中已登记的项目。";
            BusinessNumberHint = "确认立档后：同一项目生成一条建档单号，整张光盘生成一个电子袋号。光盘编号与介质袋编号相同。";
            PreviewElectronicArchiveNo = string.Empty;
            _suppressBatchProvide = true;
            try
            {
                BatchSourceType = string.Empty;
                BatchProvideUnit = string.Empty;
                BatchMaterialCategory = string.Empty;
                BatchSubCategory = string.Empty;
                BatchConfidentialLevel = string.Empty;
            }
            finally
            {
                _suppressBatchProvide = false;
            }

            OnPropertyChanged(nameof(PreviewSummary));
            OnPropertyChanged(nameof(HasUnassignedContent));
            OnPropertyChanged(nameof(PageTitle));
            CommandManager.InvalidateRequerySuggested();
        }

        private void ForceNotifyEditableComboTexts()
        {
            OnPropertyChanged(nameof(RootPath));
            OnPropertyChanged(nameof(Year));
            OnPropertyChanged(nameof(ProjectName));
        }

        private StockOpticalDiscDirectFilingRequest BuildRequest()
        {
            var included = PreviewRows.Where(row => row.Include).ToList();
            bool yearMode = IsYearAssignMode;
            var materials = included
                .GroupBy(row => (
                    Project: yearMode ? row.ProjectName.Trim() : string.Empty,
                    Material: row.MaterialName.Trim()))
                .Select(group => new StockOpticalDiscMaterialDraft
                {
                    MaterialName = group.Key.Material,
                    ProjectName = group.Key.Project,
                    Items = group.Select(row => row.Item).ToList()
                })
                .ToList();

            return new StockOpticalDiscDirectFilingRequest
            {
                RootPath = RootPath,
                Year = Year,
                ProjectName = ProjectName,
                ProjectCode = ProjectCode,
                StorageLocation = StorageLocation,
                SourceType = SourceType?.Trim() ?? string.Empty,
                ArchivePurpose = ArchivePurpose?.Trim() ?? string.Empty,
                ProvideUnit = ProvideUnit?.Trim() ?? string.Empty,
                AssignByFolder = string.Equals(AssignMode, AssignModeFolder, StringComparison.Ordinal),
                AssignByProject = IsProjectAssignMode,
                AssignByYear = yearMode,
                AssignByExtension = IsExtensionAssignMode,
                IgnoredContentAcknowledged = IgnoredContentAcknowledged,
                LooseFileCount = string.Equals(AssignMode, AssignModeFolder, StringComparison.Ordinal)
                    ? _scan?.LooseFileCount ?? 0
                    : IsProjectAssignMode
                        ? _scan?.ProjectLooseFileCount ?? 0
                        : yearMode
                            ? _scan?.YearLooseFileCount ?? 0
                            : 0,
                ExcludedFolderCount = string.Equals(AssignMode, AssignModeFolder, StringComparison.Ordinal)
                    || IsProjectAssignMode
                    || yearMode
                    ? PreviewRows.Count(row => !row.Include)
                    : 0,
                ExcludedExtensionCount = IsExtensionAssignMode
                    ? ExtensionRows.Count(row => !row.Include)
                    : 0,
                IgnoredFolderCount = 0,
                ExtensionlessFileCount = IsExtensionAssignMode ? _scan?.ExtensionlessFileCount ?? 0 : 0,
                Materials = materials
            };
        }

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

        private void PropagateDefaultSourceProvideUnit(string previousSource, string previousProvide)
        {
            if (_suppressSourceProvidePropagate)
            {
                return;
            }

            foreach (var row in EnumerateAssignmentRows())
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

            foreach (var row in EnumerateAssignmentRows())
            {
                if (string.Equals(row.ProvideUnit, previousProvide, StringComparison.Ordinal))
                {
                    row.ProvideUnit = ProvideUnit;
                }
            }
        }

        /// <summary>
        /// 预览行与后缀组织行。同一行只出现一次。
        /// </summary>
        private IEnumerable<StockOpticalDiscPreviewRow> EnumerateAssignmentRows()
        {
            var seen = new HashSet<StockOpticalDiscPreviewRow>();
            foreach (var row in ExtensionRows)
            {
                if (seen.Add(row))
                {
                    yield return row;
                }
            }

            foreach (var row in PreviewRows)
            {
                if (seen.Add(row))
                {
                    yield return row;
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
    /// 存量光盘直办的项目下拉项。未写入项目信息时，展开列表用中划线标出。
    /// </summary>
    public sealed class StockOpticalDiscProjectNameOption
    {
        public StockOpticalDiscProjectNameOption(string name, bool isRegistered)
        {
            Name = name;
            IsRegistered = isRegistered;
        }

        /// <summary>项目名称。</summary>
        public string Name { get; }

        /// <summary>实施年度与项目名称已在项目信息中。</summary>
        public bool IsRegistered { get; }

        /// <inheritdoc/>
        public override string ToString() => Name;
    }

    /// <summary>
    /// 存量光盘扫描预览行。资料名称、子项名称可改；来源、单位、类型、子类、密级按子项填写。
    /// </summary>
    public sealed class StockOpticalDiscPreviewRow : ViewModelBase
    {
        private readonly StockOpticalDiscDirectFilingViewModel _owner;
        private bool _suppressProvideUnitApply;
        private bool _suppressSubCategoryWrite;
        private string _proposedFilingFactNo = string.Empty;
        private ObservableCollection<string> _availableSubCategories = new();

        public StockOpticalDiscPreviewRow(StockOpticalDiscDirectFilingViewModel owner, StockOpticalDiscItemDraft item)
        {
            _owner = owner ?? throw new ArgumentNullException(nameof(owner));
            Item = item ?? throw new ArgumentNullException(nameof(item));
            EnsureDefaultsFromOwner();
        }

        public StockOpticalDiscItemDraft Item { get; }

        public ObservableCollection<string> AvailableSubCategories
        {
            get => _availableSubCategories;
            private set => SetProperty(ref _availableSubCategories, value);
        }

        public bool Include
        {
            get => Item.Include;
            set
            {
                if (Item.Include == value)
                {
                    return;
                }

                Item.Include = value;
                OnPropertyChanged();
                _owner.NotifyPreviewChanged();
            }
        }

        /// <summary>批量改纳入状态，由调用方统一刷新预览。只改勾选，不移除行。</summary>
        internal void SetIncludeWithoutNotify(bool include)
        {
            if (Item.Include == include)
            {
                return;
            }

            Item.Include = include;
            OnPropertyChanged(nameof(Include));
        }

        public string MaterialName
        {
            get => Item.MaterialName;
            set
            {
                string trimmed = value?.Trim() ?? string.Empty;
                if (string.Equals(Item.MaterialName, trimmed, StringComparison.Ordinal))
                {
                    return;
                }

                Item.MaterialName = trimmed;
                RefreshCatalogPath();
                OnPropertyChanged();
                _owner.NotifyPreviewChanged();
            }
        }

        public string ItemName
        {
            get => Item.ItemName;
            set
            {
                string trimmed = value?.Trim() ?? string.Empty;
                if (string.Equals(Item.ItemName, trimmed, StringComparison.Ordinal))
                {
                    return;
                }

                Item.ItemName = trimmed;
                RefreshCatalogPath();
                OnPropertyChanged();
                _owner.NotifyPreviewChanged();
            }
        }

        /// <summary>本资料子项的拟立档编号预览。未纳入时为空。确认写入前不占用号段。</summary>
        public string ProposedFilingFactNo
        {
            get => _proposedFilingFactNo;
            internal set => SetProperty(ref _proposedFilingFactNo, value);
        }

        /// <summary>本行所属项目的实施年度，与页面年度框相同。</summary>
        public string ImplementYear => _owner.Year?.Trim() ?? string.Empty;

        internal void NotifyImplementYearChanged() => OnPropertyChanged(nameof(ImplementYear));

        /// <summary>所属目录一个年度时，子项所属项目。其余指派方式沿用页面上的项目。</summary>
        public string ProjectName
        {
            get => string.IsNullOrWhiteSpace(Item.CatalogProjectName) ? _owner.ProjectName : Item.CatalogProjectName;
            set
            {
                if (!_owner.IsYearAssignMode)
                {
                    return;
                }

                string trimmed = value?.Trim() ?? string.Empty;
                if (string.Equals(Item.CatalogProjectName, trimmed, StringComparison.Ordinal))
                {
                    return;
                }

                Item.CatalogProjectName = trimmed;
                RefreshCatalogPath();
                OnPropertyChanged();
                _owner.NotifyPreviewChanged();
            }
        }

        public string PhysicalPath => Item.StoragePath;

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

        /// <summary>刷新编目路径显示。</summary>
        public void NotifyCatalogPath()
        {
            OnPropertyChanged(nameof(FilingStoragePath));
        }

        /// <summary>盘符根目录的子项名、资料名写入草稿后，刷新预览格。</summary>
        public void NotifyIdentityChanged()
        {
            OnPropertyChanged(nameof(MaterialName));
            OnPropertyChanged(nameof(ItemName));
            OnPropertyChanged(nameof(FilingStoragePath));
        }

        /// <summary>按页面域值补齐默认来源、单位、密级、资料类型和子类。</summary>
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

        /// <summary>写入来源和提供单位。</summary>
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

        private void RefreshCatalogPath()
        {
            string projectName = string.IsNullOrWhiteSpace(Item.CatalogProjectName)
                ? _owner.ProjectName
                : Item.CatalogProjectName;
            Item.FilingStoragePath = StockOpticalDiscDirectFilingDirectorySupport.BuildCatalogPath(
                _owner.Year,
                projectName,
                Item.MaterialName,
                Item.ItemName);
            OnPropertyChanged(nameof(FilingStoragePath));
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
