using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using DocMgr.Models.Cabinets;
using DocMgr.Models.Projects;
using DocMgr.Models.Shared;
using DocMgr.Models.SystemSettings;
using DocMgr.Models.YearlyArchive;
using DocMgr.Services.Interfaces;
using DocMgr.Services.YearlyArchive;
using DocMgr.ViewModels.Base;
using DocMgr.ViewModels.Shared;
using Microsoft.Extensions.DependencyInjection;

namespace DocMgr.ViewModels.YearlyArchive
{
    /// <summary>
    /// 存档文本资料直办立档向导（一盒一提交）。
    /// </summary>
    public sealed class StockTextArchiveDirectFilingViewModel : ViewModelBase
    {
        private readonly IStockTextArchiveDirectFilingService _filingService;
        private readonly IArchiveRegisterService _archiveRegisterService;
        private readonly ICabinetService _cabinetService;
        private readonly IDialogService _dialogService;
        private readonly IUserContextService _userContextService;
        private readonly IUserService _userService;
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly SemaphoreSlim _yearSideEffectsGate = new(1, 1);
        private readonly PageDbOperationQueue _pageDb = new();

        private string _year = string.Empty;
        private string _projectName = string.Empty;
        private string _projectCode = string.Empty;
        private string _projectHint = "请填写实施年度与项目名称。";
        private string _yearProjectHint = "填写年度后，可查看该年已有项目。";
        private string _businessNumberHint = "确认立档后：生成一条建档单号，并新建一个模拟档案盒。";
        private string _previewArchiveSequenceNo = string.Empty;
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
        private string _selectedSpec = "标准(5cm)";
        private ArchiveBoxTargetLocationOption? _selectedSlotOption;
        private string _physicalLocationCode = string.Empty;
        private string _boxLocationHint = string.Empty;
        private int _physicalLocationPreviewToken;
        private string _remarks = string.Empty;
        private string _selectedSimulatedMediaType = ArchiveRegisterDomainValues.SimulatedMediaTypePrintingPaper;
        private bool _isBusy;
        private bool _suppressSlotApply;
        private bool _suspendSlotReload;
        private ArchiveBoxTargetLocationOption? _importedSlotOption;
        private int? _specifiedBoxIndex;
        private bool _syncUnsetSlotCategoryOnCommit;
        private string? _unparsedImportHint;

        private readonly List<string> _textSubCategories = new();
        private readonly List<string> _mapSubCategories = new();

        public StockTextArchiveDirectFilingViewModel(
            IStockTextArchiveDirectFilingService filingService,
            IArchiveRegisterService archiveRegisterService,
            ICabinetService cabinetService,
            IDialogService dialogService,
            IUserContextService userContextService,
            IUserService userService,
            IServiceScopeFactory scopeFactory)
        {
            _filingService = filingService;
            _archiveRegisterService = archiveRegisterService;
            _cabinetService = cabinetService;
            _dialogService = dialogService;
            _userContextService = userContextService;
            _userService = userService;
            _scopeFactory = scopeFactory;

            MediaGroups = new ObservableCollection<StockTextArchiveMediaGroupViewModel>();
            MediaGroups.CollectionChanged += OnMediaGroupsCollectionChanged;

            ViewYearProjectsCommand = new RelayCommand(_ => ViewYearProjects(), _ => !IsBusy);
            AddMediaGroupCommand = new RelayCommand(_ => AddMediaGroup(), _ => !IsBusy);
            RemoveMediaGroupCommand = new RelayCommand(
                param => RemoveMediaGroup(param as StockTextArchiveMediaGroupViewModel),
                param => !IsBusy && param is StockTextArchiveMediaGroupViewModel);
            AddMaterialCommand = new RelayCommand(
                param => AddMaterial(param as StockTextArchiveMediaGroupViewModel),
                param => !IsBusy && param is StockTextArchiveMediaGroupViewModel);
            RemoveMaterialCommand = new RelayCommand(
                param => RemoveMaterial(param as StockTextArchiveMaterialGroupViewModel),
                param => !IsBusy && param is StockTextArchiveMaterialGroupViewModel);
            AddMediaItemCommand = new RelayCommand(
                param => AddMediaItem(param as StockTextArchiveMaterialGroupViewModel),
                param => !IsBusy && param is StockTextArchiveMaterialGroupViewModel);
            RemoveMediaItemCommand = new RelayCommand(
                param => RemoveMediaItem(param as StockTextArchiveMediaItemViewModel),
                param => !IsBusy && param is StockTextArchiveMediaItemViewModel);
            RecommendSlotCommand = new RelayCommand(async _ => await _pageDb.RunAsync(RecommendSlotAsync), _ => !IsBusy);
            ShowSlotSnapshotCommand = new RelayCommand(async _ => await _pageDb.RunAsync(ShowSlotSnapshotAsync), _ => !IsBusy && CanShowSlotSnapshot);
            ConfirmCommand = new RelayCommand(async _ => await _pageDb.RunAsync(ConfirmAsync), _ => !IsBusy);
            RefreshSlotOptionsCommand = new RelayCommand(
                async _ => await _pageDb.RunAsync(() => LoadSlotOptionsAsync(preserveImportedIndex: false)),
                _ => !IsBusy);
            ImportExcelCommand = new RelayCommand(async _ => await _pageDb.RunAsync(ImportExcelAsync), _ => !IsBusy);
            ExportExcelTemplateCommand = new RelayCommand(_ => ExportExcelTemplate(), _ => !IsBusy);
        }

        public ObservableCollection<string> ArchivePurposeOptions { get; } = new();
        public ObservableCollection<string> SourceTypeOptions { get; } = new();
        public ObservableCollection<string> ConfidentialLevelOptions { get; } = new();
        public ObservableCollection<string> YearOptions { get; } = new();
        public ObservableCollection<string> ProjectNameOptions { get; } = new();
        public ObservableCollection<string> MediaTypeOptions { get; } = new();
        public ObservableCollection<string> MaterialCategoryOptions { get; } = new();
        public ObservableCollection<string> OrganizationFormOptions { get; } = new();
        /// <summary>部门列表，供内部「提供单位」可编辑下拉绑定。</summary>
        public ObservableCollection<Department> Departments { get; } = new();
        public ObservableCollection<string> Specs { get; } = new()
        {
            "标准(10cm)", "标准(5cm)", "标准(3cm)", "标准(2cm)", "非标(10cm)"
        };
        public ObservableCollection<ArchiveBoxTargetLocationOption> SlotOptions { get; } = new();
        public ObservableCollection<StockTextArchiveMediaGroupViewModel> MediaGroups { get; }

        public ICommand ViewYearProjectsCommand { get; }
        public ICommand AddMediaGroupCommand { get; }
        public ICommand RemoveMediaGroupCommand { get; }
        public ICommand AddMaterialCommand { get; }
        public ICommand RemoveMaterialCommand { get; }
        public ICommand AddMediaItemCommand { get; }
        public ICommand RemoveMediaItemCommand { get; }
        public ICommand RecommendSlotCommand { get; }
        public ICommand ShowSlotSnapshotCommand { get; }
        public ICommand ConfirmCommand { get; }
        public ICommand RefreshSlotOptionsCommand { get; }

        public ICommand ImportExcelCommand { get; }

        public ICommand ExportExcelTemplateCommand { get; }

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
                    if (!_suspendSlotReload)
                    {
                        _pageDb.RunInBackground(OnYearChangedAsync);
                    }
                }
            }
        }

        /// <summary>
        /// 年度变更时顺序刷新盒号预览与可选档口，避免并行打同一页面级 DbContext。
        /// </summary>
        private async Task OnYearChangedAsync()
        {
            await _yearSideEffectsGate.WaitAsync().ConfigureAwait(true);
            try
            {
                await RefreshPreviewArchiveSequenceNoAsync().ConfigureAwait(true);
                await LoadSlotOptionsAsync().ConfigureAwait(true);
            }
            finally
            {
                _yearSideEffectsGate.Release();
            }
        }

        public string ProjectName
        {
            get => _projectName;
            set
            {
                if (SetProperty(ref _projectName, value))
                {
                    EnsureOption(ProjectNameOptions, value);
                    ApplyMaterialNameDefaultFromProject(value);
                    TryFillProjectCodeFromRegistered(value);
                    RefreshProjectHint();
                    if (!_suspendSlotReload)
                    {
                        _pageDb.RunInBackground(() => LoadSlotOptionsAsync());
                    }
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

        public string BusinessNumberHint
        {
            get => _businessNumberHint;
            private set => SetProperty(ref _businessNumberHint, value);
        }

        public string PreviewArchiveSequenceNo
        {
            get => _previewArchiveSequenceNo;
            private set
            {
                if (SetProperty(ref _previewArchiveSequenceNo, value))
                {
                    RefreshBusinessNumberHint();
                }
            }
        }

        /// <summary>
        /// 建档申请单号预览（页头）。每次直办一张。确认写入前不占用号段。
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
                return $"存档文本资料直办立档 · {formNo}";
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

        public string SelectedSimulatedMediaType
        {
            get => _selectedSimulatedMediaType;
            set
            {
                if (SetProperty(ref _selectedSimulatedMediaType, value))
                {
                    foreach (var group in MediaGroups)
                    {
                        group.MediaType = value ?? string.Empty;
                    }
                }
            }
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

        public string SelectedSpec
        {
            get => _selectedSpec;
            set
            {
                if (SetProperty(ref _selectedSpec, value) && !_suspendSlotReload)
                {
                    _pageDb.RunInBackground(() => LoadSlotOptionsAsync());
                }
            }
        }

        public ArchiveBoxTargetLocationOption? SelectedSlotOption
        {
            get => _selectedSlotOption;
            set
            {
                if (SetProperty(ref _selectedSlotOption, value) && !_suppressSlotApply)
                {
                    _pageDb.RunInBackground(() => ApplySelectedSlotAsync(value));
                }
            }
        }

        /// <summary>
        /// 目标档案盒物理位置编号预览（含盒内序号；确认写入前不占用）。
        /// </summary>
        public string PhysicalLocationCode
        {
            get => _physicalLocationCode;
            private set => SetProperty(ref _physicalLocationCode, value);
        }

        /// <summary>
        /// 落位辅助说明（档口占用概况等）。
        /// </summary>
        public string BoxLocationHint
        {
            get => _boxLocationHint;
            private set => SetProperty(ref _boxLocationHint, value);
        }

        public string Remarks
        {
            get => _remarks;
            set => SetProperty(ref _remarks, value);
        }

        public bool CanShowSlotSnapshot => SelectedSlotOption != null
            && !string.IsNullOrWhiteSpace(SelectedSlotOption.CabinetName);

        public int DataSimulatedMediaCount => MediaGroups.Count;

        public string MediaSummary
        {
            get
            {
                int groupCount = MediaGroups.Count;
                int materialCount = MediaGroups.Sum(group => group.Materials.Count);
                int itemCount = MediaGroups.Sum(group => group.MediaCount);
                return $"共 {groupCount} 组介质、{materialCount} 份资料、{itemCount} 条子项。";
            }
        }

        public async Task InitializeAsync()
        {
            var options = await _archiveRegisterService.GetPageDomainOptionsAsync();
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
            Replace(MediaTypeOptions, options.DataSimulatedMediaTypes, ArchiveRegisterDomainValues.SimulatedMediaTypePrintingPaper);
            Replace(MaterialCategoryOptions, options.SimulatedMaterialCategories, ArchiveRegisterDomainValues.SimulatedMaterialCategoryText);
            Replace(OrganizationFormOptions, options.SimulatedOrganizationForms, ArchiveRegisterDomainValues.SimulatedOrganizationFormBound);
            _textSubCategories.Clear();
            _textSubCategories.AddRange(
                options.SimulatedTextSubCategories.Count > 0
                    ? options.SimulatedTextSubCategories
                    : ArchiveRegisterDomainValues.SimulatedTextSubCategories);
            _mapSubCategories.Clear();
            _mapSubCategories.AddRange(
                options.SimulatedMapSubCategories.Count > 0
                    ? options.SimulatedMapSubCategories
                    : ArchiveRegisterDomainValues.SimulatedMapSubCategories);
            LoadDepartments();
            if (string.IsNullOrWhiteSpace(SelectedSimulatedMediaType) || !MediaTypeOptions.Contains(SelectedSimulatedMediaType))
            {
                SelectedSimulatedMediaType = MediaTypeOptions.FirstOrDefault()
                    ?? ArchiveRegisterDomainValues.SimulatedMediaTypePrintingPaper;
            }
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

            if (MediaGroups.Count == 0)
            {
                AddMediaGroup();
            }
            else
            {
                foreach (var item in EnumerateItems())
                {
                    item.EnsureDefaultsFromPage();
                }
            }

            await RefreshPreviewArchiveSequenceNoAsync();
            await RefreshPreviewFormNoAsync();
            await RefreshPreviewFilingFactNoAsync();
            await LoadSlotOptionsAsync();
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
            foreach (string name in _filingService.ListRegisteredProjectNames(Year))
            {
                ProjectNameOptions.Add(name);
            }

            EnsureOption(ProjectNameOptions, current);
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

        /// <summary>
        /// 仍跟随项目名称的那一份资料（页面第一份，且用户未改成其他名称）随项目名称更新。
        /// 其余资料名称保持用户填写的分类，便于一次办完同一项目的多类资料。
        /// </summary>
        private void ApplyMaterialNameDefaultFromProject(string newProjectName)
        {
            string trimmedNew = newProjectName?.Trim() ?? string.Empty;
            foreach (var material in EnumerateMaterials())
            {
                if (!material.FollowsProjectNameDefault)
                {
                    continue;
                }

                material.ApplyProjectNameDefault(trimmedNew);
            }
        }

        private void AddMediaGroup()
        {
            var group = new StockTextArchiveMediaGroupViewModel(
                this,
                SelectedSimulatedMediaType,
                ConfidentialLevelOptions,
                MaterialCategoryOptions,
                OrganizationFormOptions,
                _textSubCategories,
                _mapSubCategories);
            group.AddMaterial(followsProjectNameDefault: MediaGroups.Count == 0);
            AttachMediaGroup(group);
            MediaGroups.Add(group);
            RaiseMediaSummaryChanged();
        }

        private void RemoveMediaGroup(StockTextArchiveMediaGroupViewModel? group)
        {
            if (group == null)
            {
                return;
            }

            if (MediaGroups.Count <= 1)
            {
                _dialogService.ShowMessage("至少保留一组资料介质。");
                return;
            }

            DetachMediaGroup(group);
            MediaGroups.Remove(group);
            RaiseMediaSummaryChanged();
        }

        private void AddMaterial(StockTextArchiveMediaGroupViewModel? group)
        {
            if (group == null)
            {
                return;
            }

            group.AddMaterial(followsProjectNameDefault: false);
            RaiseMediaSummaryChanged();
        }

        private void RemoveMaterial(StockTextArchiveMaterialGroupViewModel? material)
        {
            if (material?.Owner == null)
            {
                return;
            }

            if (material.Owner.Materials.Count <= 1)
            {
                _dialogService.ShowMessage("每组介质至少保留一份资料名称。");
                return;
            }

            material.Owner.Materials.Remove(material);
            material.Owner.RefreshMediaCount();
            RaiseMediaSummaryChanged();
        }

        private void AddMediaItem(StockTextArchiveMaterialGroupViewModel? material)
        {
            material?.AddItem();
            material?.Owner.RefreshMediaCount();
            RaiseMediaSummaryChanged();
        }

        private void RemoveMediaItem(StockTextArchiveMediaItemViewModel? item)
        {
            if (item?.Material == null)
            {
                return;
            }

            if (item.Material.Items.Count <= 1)
            {
                _dialogService.ShowMessage("每份资料至少保留一条资料子项。");
                return;
            }

            item.Material.Items.Remove(item);
            item.Material.Owner.RefreshMediaCount();
            RaiseMediaSummaryChanged();
        }

        private void OnMediaGroupsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            RaiseMediaSummaryChanged();
        }

        private void AttachMediaGroup(StockTextArchiveMediaGroupViewModel group)
        {
            group.PropertyChanged += OnMediaGroupPropertyChanged;
            group.Materials.CollectionChanged += OnMaterialsChanged;
            foreach (var material in group.Materials)
            {
                AttachMaterial(material);
            }
        }

        private void DetachMediaGroup(StockTextArchiveMediaGroupViewModel group)
        {
            group.PropertyChanged -= OnMediaGroupPropertyChanged;
            group.Materials.CollectionChanged -= OnMaterialsChanged;
            foreach (var material in group.Materials)
            {
                DetachMaterial(material);
            }
        }

        private void OnMaterialsChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            if (e.OldItems != null)
            {
                foreach (StockTextArchiveMaterialGroupViewModel material in e.OldItems)
                {
                    DetachMaterial(material);
                }
            }

            if (e.NewItems != null)
            {
                foreach (StockTextArchiveMaterialGroupViewModel material in e.NewItems)
                {
                    AttachMaterial(material);
                }
            }

            RaiseMediaSummaryChanged();
        }

        private void AttachMaterial(StockTextArchiveMaterialGroupViewModel material)
            => material.Items.CollectionChanged += OnMediaItemsChanged;

        private void DetachMaterial(StockTextArchiveMaterialGroupViewModel material)
            => material.Items.CollectionChanged -= OnMediaItemsChanged;

        private IEnumerable<StockTextArchiveMaterialGroupViewModel> EnumerateMaterials()
            => MediaGroups.SelectMany(group => group.Materials);

        private IEnumerable<StockTextArchiveMediaItemViewModel> EnumerateItems()
            => EnumerateMaterials().SelectMany(material => material.Items);

        private string BuildMaterialNameSummary()
        {
            var names = new List<string>();
            foreach (var material in EnumerateMaterials())
            {
                string name = material.MaterialName?.Trim() ?? string.Empty;
                if (name.Length == 0 || names.Contains(name, StringComparer.Ordinal))
                {
                    continue;
                }

                names.Add(name);
            }

            return string.Join("、", names);
        }

        private string BuildProposedFilingFactNoSummary()
        {
            var parts = new List<string>();
            foreach (var item in EnumerateItems())
            {
                string name = item.ContentDesc?.Trim() ?? string.Empty;
                if (string.IsNullOrWhiteSpace(name))
                {
                    name = "未填名称";
                }

                string number = string.IsNullOrWhiteSpace(item.ProposedFilingFactNo)
                    ? "—"
                    : item.ProposedFilingFactNo.Trim();
                parts.Add($"{name} {number}");
            }

            return parts.Count == 0 ? "—" : string.Join("；", parts);
        }

        private void OnMediaGroupPropertyChanged(object? sender, PropertyChangedEventArgs e)
            => RaiseMediaSummaryChanged();

        private void OnMediaItemsChanged(object? sender, NotifyCollectionChangedEventArgs e)
            => RaiseMediaSummaryChanged();

        private void RaiseMediaSummaryChanged()
        {
            OnPropertyChanged(nameof(MediaSummary));
            OnPropertyChanged(nameof(DataSimulatedMediaCount));
            AssignProposedFilingFactNos();
            RefreshBusinessNumberHint();
        }

        /// <param name="autoSelect">为 false 时只刷新列表，不自动选中档口。</param>
        /// <param name="preserveImportedIndex">为 false 时按当前档口重新取最小可用序号，不再锁定 Excel 盒内序号。</param>
        private async Task LoadSlotOptionsAsync(bool autoSelect = true, bool preserveImportedIndex = true)
        {
            if (string.IsNullOrWhiteSpace(Year) || string.IsNullOrWhiteSpace(SelectedSpec))
            {
                ApplySlotOptions(Array.Empty<ArchiveBoxTargetLocationOption>(), autoSelect);
                if (autoSelect && preserveImportedIndex && KeepsImportedBoxIndex(SelectedSlotOption))
                {
                    ShowImportedLocationPreview();
                }
                else if (!autoSelect)
                {
                    await ApplySelectedSlotAsync(null).ConfigureAwait(true);
                }

                return;
            }

            string projectName = ProjectName;
            string year = DateTime.Now.Year.ToString();
            string boxSpecification = SelectedSpec;
            try
            {
                IReadOnlyList<ArchiveBoxTargetLocationOption> options;
                using (IServiceScope scope = _scopeFactory.CreateScope())
                {
                    var filing = scope.ServiceProvider.GetRequiredService<IStockTextArchiveDirectFilingService>();
                    options = await filing.GetBoxSlotOptionsAsync(projectName, year, boxSpecification)
                        .ConfigureAwait(true);
                }

                ApplySlotOptions(options, autoSelect);
                if (autoSelect)
                {
                    await ApplySelectedSlotAsync(
                        SelectedSlotOption,
                        preserveImportedIndex: preserveImportedIndex).ConfigureAwait(true);
                }
                else
                {
                    await ApplySelectedSlotAsync(null).ConfigureAwait(true);
                }
            }
            catch (Exception ex)
            {
                _dialogService.ShowError("加载可选档口失败：" + ex.GetBaseException().Message);
            }
        }

        /// <summary>
        /// 写入档口下拉。Excel 读入的档口不在推荐列表中时仍插入，便于确认立档沿用表内位置。
        /// </summary>
        private void ApplySlotOptions(IReadOnlyList<ArchiveBoxTargetLocationOption> options, bool autoSelect)
        {
            string? previousLocation = _importedSlotOption?.Location ?? SelectedSlotOption?.Location;
            _suppressSlotApply = true;
            try
            {
                SlotOptions.Clear();
                foreach (ArchiveBoxTargetLocationOption option in options)
                {
                    SlotOptions.Add(option);
                }

                if (_importedSlotOption != null
                    && !SlotOptions.Any(item =>
                        string.Equals(item.Location, _importedSlotOption.Location, StringComparison.OrdinalIgnoreCase)))
                {
                    SlotOptions.Insert(0, _importedSlotOption);
                }

                if (!autoSelect)
                {
                    SelectedSlotOption = null;
                    return;
                }

                SelectedSlotOption = SlotOptions.FirstOrDefault(item =>
                        string.Equals(item.Location, previousLocation, StringComparison.OrdinalIgnoreCase))
                    ?? SlotOptions.FirstOrDefault();
            }
            finally
            {
                _suppressSlotApply = false;
            }
        }

        private async Task RecommendSlotAsync()
        {
            if (string.IsNullOrWhiteSpace(Year))
            {
                _dialogService.ShowMessage("请先填写实施年度，再推荐档口。");
                return;
            }

            if (string.IsNullOrWhiteSpace(SelectedSpec))
            {
                _dialogService.ShowMessage("请先选择档案盒规格。");
                return;
            }

            await LoadSlotOptionsAsync().ConfigureAwait(true);
            ArchiveBoxLocationSuggestion? suggestion;
            using (IServiceScope scope = _scopeFactory.CreateScope())
            {
                var filing = scope.ServiceProvider.GetRequiredService<IStockTextArchiveDirectFilingService>();
                suggestion = await filing.SuggestBoxSlotAsync(ProjectName, DateTime.Now.Year.ToString(), SelectedSpec).ConfigureAwait(true);
            }

            if (suggestion == null || string.IsNullOrWhiteSpace(suggestion.CabinetName))
            {
                _dialogService.ShowMessage("未找到可用的年度资料专用档口，请先在标准档案柜开柜界面完成用途设置。");
                return;
            }

            string slotKey = ArchiveSlotLocationSupport.BuildSlotKey(
                suggestion.CabinetName,
                suggestion.Side,
                suggestion.Row,
                suggestion.Column);

            _suppressSlotApply = true;
            try
            {
                SelectedSlotOption = SlotOptions.FirstOrDefault(item =>
                    string.Equals(item.Location, slotKey, StringComparison.OrdinalIgnoreCase));
            }
            finally
            {
                _suppressSlotApply = false;
            }

            if (SelectedSlotOption == null)
            {
                var option = new ArchiveBoxTargetLocationOption
                {
                    Location = slotKey,
                    CabinetName = suggestion.CabinetName,
                    Side = suggestion.Side,
                    Row = suggestion.Row,
                    Column = suggestion.Column,
                    ExistingBoxCount = suggestion.ExistingBoxCount,
                    Priority = 0,
                    FitsCapacity = true
                };
                SlotOptions.Insert(0, option);
                _suppressSlotApply = true;
                try
                {
                    SelectedSlotOption = option;
                }
                finally
                {
                    _suppressSlotApply = false;
                }
            }

            await ApplySelectedSlotAsync(
                SelectedSlotOption,
                suggestion.SuggestionSummary,
                preserveImportedIndex: false);
        }

        private async Task ApplySelectedSlotAsync(
            ArchiveBoxTargetLocationOption? option,
            string? suggestionSummary = null,
            bool preserveImportedIndex = true)
        {
            if (option == null)
            {
                // 列表重建期间下拉框写回的 null 可能晚于真正的推荐结果执行。
                // 此时档口已经重新选中，不能再把物理位置编号清掉，也不能作废进行中的预览。
                if (_selectedSlotOption != null)
                {
                    return;
                }

                _physicalLocationPreviewToken++;
                PhysicalLocationCode = string.Empty;
                BoxLocationHint = _unparsedImportHint ?? string.Empty;
                return;
            }

            _unparsedImportHint = null;
            if (preserveImportedIndex && KeepsImportedBoxIndex(option))
            {
                ShowImportedLocationPreview();
                return;
            }

            if (IsImportedSlot(option))
            {
                _specifiedBoxIndex = null;
            }
            else
            {
                ClearImportedBoxLocation();
            }

            int token = ++_physicalLocationPreviewToken;

            BoxLocationHint = string.IsNullOrWhiteSpace(suggestionSummary)
                ? $"目标档口当前 {option.ExistingBoxCount} 盒；确认写入时按格口最小可用序号赋码（预览不占用）。"
                : suggestionSummary.Trim();

            try
            {
                string preview;
                using (IServiceScope scope = _scopeFactory.CreateScope())
                {
                    var filing = scope.ServiceProvider.GetRequiredService<IStockTextArchiveDirectFilingService>();
                    preview = await filing.PeekNextBoxLocationCodeAsync(
                        option.CabinetName,
                        option.Side,
                        option.Row,
                        option.Column).ConfigureAwait(true);
                }

                if (token != _physicalLocationPreviewToken)
                {
                    return;
                }

                PhysicalLocationCode = preview;
                if (string.IsNullOrWhiteSpace(PhysicalLocationCode))
                {
                    BoxLocationHint = "未能解析物理位置编号，请重新选择或推荐档口。";
                }
            }
            catch (Exception ex)
            {
                if (token != _physicalLocationPreviewToken)
                {
                    return;
                }

                PhysicalLocationCode = string.Empty;
                BoxLocationHint = "物理位置编号预览失败：" + ex.GetBaseException().Message;
            }
        }

        private async Task ShowSlotSnapshotAsync()
        {
            if (SelectedSlotOption == null)
            {
                _dialogService.ShowMessage("请先推荐空位或从列表选择档口后再查看快照。");
                return;
            }

            var cabinet = (await _cabinetService.GetAllCabinetsAsync())
                .FirstOrDefault(item =>
                    string.Equals(item.Name, SelectedSlotOption.CabinetName, StringComparison.OrdinalIgnoreCase));
            if (cabinet == null)
            {
                _dialogService.ShowMessage($"未找到柜号 [{SelectedSlotOption.CabinetName}] 对应的资料柜。");
                return;
            }

            CabinetFace face = string.Equals(SelectedSlotOption.Side, "B", StringComparison.OrdinalIgnoreCase)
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
                TargetSlotCode = $"{SelectedSlotOption.Row}-{SelectedSlotOption.Column}",
                WidthCm = cabinet.Width,
                HeightCm = cabinet.Height,
                DepthCm = cabinet.Depth
            });
        }

        private void ViewYearProjects()
        {
            if (string.IsNullOrWhiteSpace(Year))
            {
                _dialogService.ShowMessage("请先填写实施年度，再查看该年已有项目。", "年度已有项目");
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
        }

        private void RefreshProjectHint()
        {
            if (string.IsNullOrWhiteSpace(Year) || string.IsNullOrWhiteSpace(ProjectName))
            {
                ProjectHint = "请填写实施年度与项目名称。";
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
                YearProjectHint = "填写年度后，可查看该年已有项目。";
                return;
            }

            IReadOnlyList<ProjectInfo> yearProjects = projects ?? _filingService.ListProjectsByYear(Year);
            YearProjectHint = yearProjects.Count == 0
                ? $"库中尚无 {Year.Trim()} 年度项目（含模拟盒/电子袋），提交时将按当前名称新建。"
                : $"{Year.Trim()} 年度已登记 {yearProjects.Count} 个项目（项目信息 ∪ 模拟盒 ∪ 电子袋）。同一项目请采用已有名称，勿另起别名。";
        }

        private async Task RefreshPreviewArchiveSequenceNoAsync()
        {
            int token = ++_archiveNoPreviewToken;
            string year = DateTime.Now.Year.ToString();

            try
            {
                string preview;
                using (IServiceScope scope = _scopeFactory.CreateScope())
                {
                    var filing = scope.ServiceProvider.GetRequiredService<IStockTextArchiveDirectFilingService>();
                    preview = await filing.PeekNextArchiveSequenceNoAsync(year).ConfigureAwait(true);
                }

                if (token != _archiveNoPreviewToken)
                {
                    return;
                }

                PreviewArchiveSequenceNo = preview;
            }
            catch
            {
                if (token != _archiveNoPreviewToken)
                {
                    return;
                }

                PreviewArchiveSequenceNo = $"年度模拟-{year}-???";
            }
        }

        /// <summary>
        /// 预览本次将占用的建档申请单号。存档文本直办固定一张，不写库。
        /// </summary>
        private async Task RefreshPreviewFormNoAsync()
        {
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
                BusinessNoSequenceSupport.ExpandConsecutive(_peekedFirstFormNo, 1));
        }

        /// <summary>
        /// 预览本次将占用的模拟立档编号。每个资料子项一号，不写库。
        /// </summary>
        private async Task RefreshPreviewFilingFactNoAsync()
        {
            int token = ++_filingFactNoPreviewToken;
            try
            {
                string first;
                using (IServiceScope scope = _scopeFactory.CreateScope())
                {
                    var filing = scope.ServiceProvider.GetRequiredService<IStockTextArchiveDirectFilingService>();
                    first = await filing.PeekNextFilingFactNoAsync().ConfigureAwait(true);
                }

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
        /// 按页面上资料子项的先后顺序，为每条预览一个立档编号。确认写入前不占用号段。
        /// </summary>
        private void AssignProposedFilingFactNos()
        {
            var items = EnumerateItems().ToList();
            string placeholder = $"立档-模拟-{DateTime.Now.Year}-??????";
            if (string.IsNullOrWhiteSpace(_peekedFirstFilingFactNo) || items.Count == 0)
            {
                foreach (var item in items)
                {
                    item.ProposedFilingFactNo = placeholder;
                }

                return;
            }

            IReadOnlyList<string> numbers = BusinessNoSequenceSupport.ExpandConsecutive(
                _peekedFirstFilingFactNo,
                items.Count);
            for (int index = 0; index < items.Count; index++)
            {
                items[index].ProposedFilingFactNo = index < numbers.Count
                    ? numbers[index]
                    : placeholder;
            }
        }

        private void RefreshBusinessNumberHint()
        {
            int itemCount = MediaGroups.Sum(group => group.MediaCount);
            if (itemCount <= 0 || string.IsNullOrWhiteSpace(Year))
            {
                BusinessNumberHint = "确认立档后：生成一条建档单号，并新建一个模拟档案盒。";
                return;
            }

            string previewBoxNo = string.IsNullOrWhiteSpace(PreviewArchiveSequenceNo)
                ? "年度模拟-????-???"
                : PreviewArchiveSequenceNo;
            BusinessNumberHint =
                $"确认立档后将生成 1 条建档单号，档案盒号预计为 [{previewBoxNo}]（确认写入时按当时库内最大号顺延；建档单号、盒号、立档编号的年度均取办理当时的日历年）。{MediaSummary}";
        }

        private void ExportExcelTemplate()
        {
            if (!_archiveRegisterService.IsArchiveAdminUser(_userContextService.CurrentUser))
            {
                _dialogService.ShowMessage("仅资料管理员可导出存档文本直办导入模板。");
                return;
            }

            string? filePath = _dialogService.SaveFileDialog(
                "Excel Files|*.xlsx",
                "导出存档文本直办导入模板",
                "存档文本直办导入模板.xlsx");
            if (string.IsNullOrWhiteSpace(filePath))
            {
                return;
            }

            try
            {
                _filingService.ExportExcelImportTemplate(filePath);
                _dialogService.ShowMessage($"模板导出完成：\n{filePath}", "完成");
            }
            catch (ArgumentException ex)
            {
                _dialogService.ShowError(ex.Message);
            }
            catch (UnauthorizedAccessException ex)
            {
                _dialogService.ShowError($"没有权限写入目标文件：{ex.Message}");
            }
            catch (IOException ex)
            {
                _dialogService.ShowError($"写入模板文件失败：{ex.Message}");
            }
            catch (Exception ex)
            {
                _dialogService.ShowError("导出模板失败：" + ex.Message);
            }
        }

        private async Task ImportExcelAsync()
        {
            if (!_archiveRegisterService.IsArchiveAdminUser(_userContextService.CurrentUser))
            {
                _dialogService.ShowMessage("仅资料管理员可执行存档文本直办立档。");
                return;
            }

            string? filePath = _dialogService.OpenFileDialog("Excel Files|*.xlsx;*.xls", "选择存档文本资料登记表");
            if (string.IsNullOrWhiteSpace(filePath))
            {
                return;
            }

            IReadOnlyList<string> sheetNames;
            try
            {
                sheetNames = await Task.Run(() => _filingService.ListExcelSheetNames(filePath));
            }
            catch (Exception ex)
            {
                _dialogService.ShowError("读取 Excel 失败：" + ex.Message);
                return;
            }

            if (sheetNames.Count == 0)
            {
                _dialogService.ShowMessage("所选文件未找到可导入的工作表。");
                return;
            }

            SheetSelectionResult? sheetSelection = _dialogService.ShowSheetSelectionDialog(
                sheetNames.ToList(),
                "选择要导入的工作表",
                showExpandItemsByTextLineOption: true);
            if (sheetSelection == null || string.IsNullOrWhiteSpace(sheetSelection.SheetName))
            {
                return;
            }

            IsBusy = true;
            StockTextArchiveExcelParseResult? parsed = null;
            try
            {
                using (_dialogService.ShowOperationProgress("存档文本 Excel 导入", "正在解析工作表…"))
                {
                    parsed = await Task.Run(() => _filingService.ParseExcel(
                        filePath,
                        sheetSelection.SheetName,
                        sheetSelection.ExpandItemsByTextLine));
                }
            }
            catch (Exception ex)
            {
                _dialogService.ShowError("读取 Excel 失败：" + ex.Message);
                return;
            }
            finally
            {
                IsBusy = false;
            }

            if (parsed == null)
            {
                return;
            }

            if (parsed.HasFileErrors)
            {
                _dialogService.ShowError(string.Join(Environment.NewLine, parsed.FileErrors));
                return;
            }

            if (parsed.Boxes.Count == 0)
            {
                _dialogService.ShowMessage("未解析到档案盒。");
                return;
            }

            StockTextArchiveExcelBoxDraft? box = _dialogService.ShowStockTextArchiveExcelImportDialog(parsed.Boxes);
            if (box == null)
            {
                return;
            }

            await ApplyExcelBoxAsync(box);
            string location = string.IsNullOrWhiteSpace(box.NormalizedBoxLocationCode)
                ? box.SourceBoxLocationCode?.Trim() ?? string.Empty
                : box.NormalizedBoxLocationCode.Trim();
            string locationText = string.IsNullOrWhiteSpace(location) ? "未编号" : location;
            _dialogService.ShowMessage(
                $"已将档案盒 [{locationText}] 的内容读入本页。请核对或补全后，使用「确认立档」完成写入。",
                "已读入");
        }

        /// <summary>
        /// 把 Excel 中的一盒填进当前向导。字段缺失也照样填入，不在此处立档。
        /// </summary>
        private async Task ApplyExcelBoxAsync(StockTextArchiveExcelBoxDraft box)
        {
            _suspendSlotReload = true;
            _suppressSourceProvidePropagate = true;
            try
            {
                foreach (StockTextArchiveMediaGroupViewModel group in MediaGroups.ToList())
                {
                    DetachMediaGroup(group);
                }

                MediaGroups.Clear();
                ClearImportedBoxLocation();
                _unparsedImportHint = null;

                Year = box.Year?.Trim() ?? string.Empty;
                ProjectName = box.ProjectName?.Trim() ?? string.Empty;
                if (!string.IsNullOrWhiteSpace(box.ProjectCode))
                {
                    ProjectCode = box.ProjectCode.Trim();
                }

                string sourceType = string.IsNullOrWhiteSpace(box.SourceType)
                    ? ArchiveRegisterDomainValues.SourceTypeInternal
                    : box.SourceType.Trim();
                EnsureOption(SourceTypeOptions, sourceType);
                SourceType = sourceType;
                ProvideUnit = box.ProvideUnit ?? string.Empty;

                if (!string.IsNullOrWhiteSpace(box.ArchivePurpose))
                {
                    EnsureOption(ArchivePurposeOptions, box.ArchivePurpose);
                    ArchivePurpose = box.ArchivePurpose.Trim();
                }

                string spec = string.IsNullOrWhiteSpace(box.BoxSpecification)
                    ? SelectedSpec
                    : box.BoxSpecification.Trim();
                if (!string.IsNullOrWhiteSpace(spec))
                {
                    EnsureOption(Specs, spec);
                    SelectedSpec = spec;
                }

                string mediaType = string.IsNullOrWhiteSpace(box.MediaType)
                    ? SelectedSimulatedMediaType
                    : box.MediaType.Trim();
                EnsureOption(MediaTypeOptions, mediaType);
                SelectedSimulatedMediaType = mediaType;
                Remarks = box.Remarks ?? string.Empty;
                ReplaceMediaFromBox(box);

                if (TryCaptureImportedSlot(box))
                {
                    _unparsedImportHint = null;
                }
                else
                {
                    string raw = string.IsNullOrWhiteSpace(box.NormalizedBoxLocationCode)
                        ? box.SourceBoxLocationCode?.Trim() ?? string.Empty
                        : box.NormalizedBoxLocationCode.Trim();
                    _unparsedImportHint = string.IsNullOrWhiteSpace(raw)
                        ? "Excel 未提供可解析的档案盒编号，请在本页选择档口。"
                        : $"Excel 档案盒编号 [{raw}] 未能解析为柜面-层-列-序号，请在本页选择档口。";
                }
            }
            finally
            {
                _suppressSourceProvidePropagate = false;
                _suspendSlotReload = false;
            }

            await RefreshPreviewArchiveSequenceNoAsync().ConfigureAwait(true);
            await RefreshPreviewFilingFactNoAsync().ConfigureAwait(true);
            if (_importedSlotOption != null)
            {
                await LoadSlotOptionsAsync().ConfigureAwait(true);
            }
            else
            {
                await LoadSlotOptionsAsync(autoSelect: false).ConfigureAwait(true);
            }

            RaiseMediaSummaryChanged();
        }

        /// <summary>档案盒编号已解析出柜、面、层、列和盒内序号时记下，确认立档沿用该位置。</summary>
        private bool TryCaptureImportedSlot(StockTextArchiveExcelBoxDraft box)
        {
            if (string.IsNullOrWhiteSpace(box.CabinetName)
                || string.IsNullOrWhiteSpace(box.Side)
                || box.Row <= 0
                || box.Column <= 0
                || box.BoxIndex <= 0)
            {
                return false;
            }

            string slotKey = ArchiveSlotLocationSupport.BuildSlotKey(
                box.CabinetName.Trim(),
                box.Side.Trim(),
                box.Row,
                box.Column);
            _importedSlotOption = new ArchiveBoxTargetLocationOption
            {
                Location = slotKey,
                CabinetName = box.CabinetName.Trim(),
                Side = box.Side.Trim(),
                Row = box.Row,
                Column = box.Column,
                ExistingBoxCount = 0,
                Priority = 0,
                FitsCapacity = true
            };
            _specifiedBoxIndex = box.BoxIndex;
            _syncUnsetSlotCategoryOnCommit = true;
            return true;
        }

        private void ReplaceMediaFromBox(StockTextArchiveExcelBoxDraft box)
        {
            StockTextArchiveDirectFilingRequest request = box.ToRequest();
            StockTextArchiveMediaGroupDraft? groupDraft = request.MediaGroups.FirstOrDefault();
            var group = new StockTextArchiveMediaGroupViewModel(
                this,
                string.IsNullOrWhiteSpace(groupDraft?.MediaType) ? SelectedSimulatedMediaType : groupDraft.MediaType,
                ConfidentialLevelOptions,
                MaterialCategoryOptions,
                OrganizationFormOptions,
                _textSubCategories,
                _mapSubCategories);

            IReadOnlyList<StockTextArchiveMaterialDraft> materials = groupDraft?.Materials
                ?? Array.Empty<StockTextArchiveMaterialDraft>();
            if (materials.Count == 0)
            {
                group.AddMaterial(followsProjectNameDefault: true);
            }
            else
            {
                for (int index = 0; index < materials.Count; index++)
                {
                    StockTextArchiveMaterialDraft materialDraft = materials[index];
                    string materialName = materialDraft.MaterialName?.Trim() ?? string.Empty;
                    bool follows = index == 0
                        && string.Equals(materialName, ProjectName?.Trim(), StringComparison.Ordinal);
                    var material = new StockTextArchiveMaterialGroupViewModel(group)
                    {
                        FollowsProjectNameDefault = follows
                    };
                    if (follows)
                    {
                        material.ApplyProjectNameDefault(materialName);
                    }
                    else
                    {
                        material.MaterialName = materialName;
                    }

                    IReadOnlyList<StockTextArchiveMediaItemDraft> items = materialDraft.Items
                        ?? Array.Empty<StockTextArchiveMediaItemDraft>();
                    if (items.Count == 0)
                    {
                        material.AddItem();
                    }
                    else
                    {
                        foreach (StockTextArchiveMediaItemDraft itemDraft in items)
                        {
                            var item = new StockTextArchiveMediaItemViewModel(group)
                            {
                                Material = material
                            };
                            item.ApplyImported(itemDraft);
                            material.Items.Add(item);
                        }
                    }

                    group.Materials.Add(material);
                }
            }

            group.RefreshMediaCount();
            AttachMediaGroup(group);
            MediaGroups.Add(group);
        }

        private bool IsImportedSlot(ArchiveBoxTargetLocationOption? option)
        {
            return _importedSlotOption != null
                && option != null
                && string.Equals(option.Location, _importedSlotOption.Location, StringComparison.OrdinalIgnoreCase);
        }

        private bool KeepsImportedBoxIndex(ArchiveBoxTargetLocationOption? option)
        {
            return IsImportedSlot(option) && _specifiedBoxIndex is > 0;
        }

        private void ShowImportedLocationPreview()
        {
            if (_importedSlotOption == null || _specifiedBoxIndex is not int index || index < 1)
            {
                return;
            }

            _physicalLocationPreviewToken++;
            PhysicalLocationCode = string.IsNullOrWhiteSpace(_importedSlotOption.Location)
                ? string.Empty
                : ArchiveSlotLocationSupport.BuildFullElectronicLocation(
                    _importedSlotOption.CabinetName,
                    _importedSlotOption.Side,
                    _importedSlotOption.Row,
                    _importedSlotOption.Column,
                    index);
            BoxLocationHint = "已从 Excel 读入该档案盒编号，确认立档时按此物理位置写入。";
        }

        private void ClearImportedBoxLocation()
        {
            _importedSlotOption = null;
            _specifiedBoxIndex = null;
            _syncUnsetSlotCategoryOnCommit = false;
        }

        private async Task ConfirmAsync()
        {
            if (!_archiveRegisterService.IsArchiveAdminUser(_userContextService.CurrentUser))
            {
                _dialogService.ShowMessage("仅资料管理员可执行存档文本直办立档。");
                return;
            }

            var request = BuildRequest();
            var errors = await _filingService.CollectCommitErrorsAsync(request, _userContextService.CurrentUser);
            if (errors.Count > 0)
            {
                _dialogService.ShowMessage(string.Join(Environment.NewLine, errors), "请先完善立档信息");
                return;
            }

            string confirmText =
                $"即将以档案盒为单位直接立档（跳过申请审批）。\n"
                + $"年度/项目：{Year} / {ProjectName}\n"
                + $"资料名称：{BuildMaterialNameSummary()}\n"
                + $"来源：{SourceType}　提供单位：{ProvideUnit}\n"
                + $"拟立档编号：{BuildProposedFilingFactNoSummary()}\n"
                + $"盒规格：{SelectedSpec}\n"
                + $"物理位置编号：{(string.IsNullOrWhiteSpace(PhysicalLocationCode) ? SelectedSlotOption?.Location : PhysicalLocationCode)}\n"
                + $"{MediaSummary}\n"
                + $"{BusinessNumberHint}\n\n是否继续？";
            if (!_dialogService.ShowConfirm(confirmText, "确认存档文本直办立档"))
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

                _dialogService.ShowMessage(result.Message);
                await ResetForNextFilingAsync();
            }
            finally
            {
                _dialogService.SetBusyState(false);
                IsBusy = false;
            }
        }

        private StockTextArchiveDirectFilingRequest BuildRequest()
        {
            var groups = MediaGroups.Select(group => new StockTextArchiveMediaGroupDraft
            {
                MediaType = group.MediaType?.Trim() ?? string.Empty,
                Materials = group.Materials.Select(material => new StockTextArchiveMaterialDraft
                {
                    MaterialName = material.MaterialName?.Trim() ?? string.Empty,
                    Items = material.Items.Select(item => new StockTextArchiveMediaItemDraft
                    {
                        ContentDesc = item.ContentDesc?.Trim() ?? string.Empty,
                        ConfidentialLevel = item.ConfidentialLevel?.Trim() ?? string.Empty,
                        ContentCount = item.ContentCount,
                        Note = item.Note?.Trim() ?? string.Empty,
                        MaterialCategory = item.MaterialCategory?.Trim() ?? string.Empty,
                        SubCategory = item.SubCategory?.Trim() ?? string.Empty,
                        OrganizationForm = item.OrganizationForm?.Trim() ?? string.Empty,
                        SourceType = item.SourceType?.Trim() ?? string.Empty,
                        ProvideUnit = item.ProvideUnit?.Trim() ?? string.Empty,
                        MaterialName = material.MaterialName?.Trim() ?? string.Empty
                    }).ToList()
                }).ToList()
            }).ToList();

            return new StockTextArchiveDirectFilingRequest
            {
                Year = Year?.Trim() ?? string.Empty,
                ProjectName = ProjectName?.Trim() ?? string.Empty,
                ProjectCode = ProjectCode?.Trim() ?? string.Empty,
                MaterialName = BuildMaterialNameSummary(),
                SourceType = SourceType?.Trim() ?? string.Empty,
                ArchivePurpose = ArchivePurpose?.Trim() ?? string.Empty,
                ProvideUnit = ProvideUnit?.Trim() ?? string.Empty,
                BoxSpecification = SelectedSpec?.Trim() ?? string.Empty,
                CabinetName = SelectedSlotOption?.CabinetName?.Trim() ?? string.Empty,
                Side = SelectedSlotOption?.Side?.Trim() ?? string.Empty,
                Row = SelectedSlotOption?.Row ?? 0,
                Column = SelectedSlotOption?.Column ?? 0,
                SpecifiedBoxIndex = IsImportedSlot(SelectedSlotOption) && _specifiedBoxIndex is > 0
                    ? _specifiedBoxIndex
                    : null,
                SyncUnsetSlotCategoryOnCommit = IsImportedSlot(SelectedSlotOption) && _syncUnsetSlotCategoryOnCommit,
                Remarks = Remarks?.Trim() ?? string.Empty,
                MediaGroups = groups
            };
        }

        private async Task ResetForNextFilingAsync()
        {
            _formNoPreviewToken++;
            _peekedFirstFormNo = string.Empty;
            _filingFactNoPreviewToken++;
            _peekedFirstFilingFactNo = string.Empty;
            AssignProposedFilingFactNos();
            Year = string.Empty;
            ProjectName = string.Empty;
            ProjectCode = string.Empty;
            SourceType = ArchiveRegisterDomainValues.SourceTypeInternal;
            ProvideUnit = ResolveDefaultInternalProvideUnit();
            Remarks = string.Empty;
            PreviewArchiveSequenceNo = string.Empty;
            ProjectHint = "请填写实施年度与项目名称。";
            YearProjectHint = "填写年度后，可查看该年已有项目。";
            BusinessNumberHint = "确认立档后：生成一条建档单号，并新建一个模拟档案盒。";
            SelectedSpec = "标准(5cm)";
            ClearImportedBoxLocation();
            _unparsedImportHint = null;

            foreach (var group in MediaGroups.ToList())
            {
                DetachMediaGroup(group);
            }

            MediaGroups.Clear();
            AddMediaGroup();

            _suppressSlotApply = true;
            try
            {
                SelectedSlotOption = null;
            }
            finally
            {
                _suppressSlotApply = false;
            }

            _physicalLocationPreviewToken++;
            PhysicalLocationCode = string.Empty;
            BoxLocationHint = string.Empty;
            SlotOptions.Clear();
            RefreshYearOptions();
            RefreshProjectNameOptions();
            await InitializeAsync();
        }

        /// <summary>
        /// 内部：提供单位默认为操作人部门（缺省资料室）；外来：若仍为内部默认值则清空以便填写。
        /// 仅更新页面默认值字段，不经 ProvideUnit setter，避免与来源变更传播重复触发。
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

            foreach (var item in EnumerateItems())
            {
                bool sourceMatches = string.Equals(item.SourceType, previousSource, StringComparison.Ordinal);
                bool provideMatches = string.Equals(item.ProvideUnit, previousProvide, StringComparison.Ordinal);
                if (!sourceMatches && !provideMatches)
                {
                    continue;
                }

                item.ApplyPageDefaults(
                    sourceMatches ? SourceType : item.SourceType,
                    provideMatches || sourceMatches ? ProvideUnit : item.ProvideUnit);
            }
        }

        private void PropagateDefaultProvideUnit(string previousProvide)
        {
            if (_suppressSourceProvidePropagate)
            {
                return;
            }

            foreach (var item in EnumerateItems())
            {
                if (string.Equals(item.ProvideUnit, previousProvide, StringComparison.Ordinal))
                {
                    item.ProvideUnit = ProvideUnit;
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

        private static void EnsureOption(ObservableCollection<string> target, string? value)
        {
            string trimmed = value?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(trimmed))
            {
                return;
            }

            if (!target.Any(item => string.Equals(item, trimmed, StringComparison.Ordinal)))
            {
                target.Add(trimmed);
            }
        }

        private static void Replace(ObservableCollection<string> target, IReadOnlyList<string> values, string preferred)
        {
            target.Clear();
            foreach (var value in values)
            {
                if (!string.IsNullOrWhiteSpace(value))
                {
                    target.Add(value);
                }
            }

            if (!string.IsNullOrWhiteSpace(preferred) && !target.Contains(preferred))
            {
                target.Insert(0, preferred);
            }
        }
    }

    /// <summary>
    /// 存档文本直办：介质组录入行。
    /// </summary>
    public sealed class StockTextArchiveMediaGroupViewModel : ViewModelBase
    {
        private string _mediaType;

        public StockTextArchiveMediaGroupViewModel(
            StockTextArchiveDirectFilingViewModel pageOwner,
            string mediaType,
            ObservableCollection<string> confidentialLevelOptions,
            ObservableCollection<string> materialCategoryOptions,
            ObservableCollection<string> organizationFormOptions,
            IReadOnlyList<string> textSubCategories,
            IReadOnlyList<string> mapSubCategories)
        {
            PageOwner = pageOwner ?? throw new ArgumentNullException(nameof(pageOwner));
            _mediaType = mediaType;
            ConfidentialLevelOptions = confidentialLevelOptions;
            MaterialCategoryOptions = materialCategoryOptions;
            OrganizationFormOptions = organizationFormOptions;
            TextSubCategories = textSubCategories;
            MapSubCategories = mapSubCategories;
            Materials = new ObservableCollection<StockTextArchiveMaterialGroupViewModel>();
            Materials.CollectionChanged += (_, _) => RefreshMediaCount();
        }

        public StockTextArchiveDirectFilingViewModel PageOwner { get; }

        public ObservableCollection<string> ConfidentialLevelOptions { get; }

        public ObservableCollection<string> MaterialCategoryOptions { get; }

        public ObservableCollection<string> OrganizationFormOptions { get; }

        public IReadOnlyList<string> TextSubCategories { get; }

        public IReadOnlyList<string> MapSubCategories { get; }

        public ObservableCollection<StockTextArchiveMaterialGroupViewModel> Materials { get; }

        public string MediaKind => ArchiveRegisterDomainValues.MediaKindSimulated;

        public string MediaType
        {
            get => _mediaType;
            set => SetProperty(ref _mediaType, value);
        }

        public int MediaCount => Materials.Sum(material => material.Items.Count);

        /// <summary>在本介质下新增一份资料名称，并带一条空子项。</summary>
        public StockTextArchiveMaterialGroupViewModel AddMaterial(bool followsProjectNameDefault)
        {
            var material = new StockTextArchiveMaterialGroupViewModel(this)
            {
                FollowsProjectNameDefault = followsProjectNameDefault
            };
            if (followsProjectNameDefault)
            {
                material.ApplyProjectNameDefault(PageOwner.ProjectName);
            }

            material.AddItem();
            Materials.Add(material);
            RefreshMediaCount();
            return material;
        }

        public void RefreshMediaCount() => OnPropertyChanged(nameof(MediaCount));
    }

    /// <summary>
    /// 存档文本直办：一份资料名称及其子项。位于介质类型之下、资料子项之上。
    /// </summary>
    public sealed class StockTextArchiveMaterialGroupViewModel : ViewModelBase
    {
        private string _materialName = string.Empty;
        private bool _applyingProjectDefault;

        public StockTextArchiveMaterialGroupViewModel(StockTextArchiveMediaGroupViewModel owner)
        {
            Owner = owner ?? throw new ArgumentNullException(nameof(owner));
            Items = new ObservableCollection<StockTextArchiveMediaItemViewModel>();
        }

        public StockTextArchiveMediaGroupViewModel Owner { get; }

        public ObservableCollection<StockTextArchiveMediaItemViewModel> Items { get; }

        /// <summary>为 true 时，资料名称仍等于项目名称，项目名称变更会改写它。</summary>
        public bool FollowsProjectNameDefault { get; set; }

        public string MaterialName
        {
            get => _materialName;
            set
            {
                if (!SetProperty(ref _materialName, value))
                {
                    return;
                }

                if (_applyingProjectDefault)
                {
                    return;
                }

                string trimmed = value?.Trim() ?? string.Empty;
                string projectName = Owner.PageOwner.ProjectName?.Trim() ?? string.Empty;
                if (!string.Equals(trimmed, projectName, StringComparison.Ordinal))
                {
                    FollowsProjectNameDefault = false;
                }
            }
        }

        /// <summary>按当前项目名称回写，且不打断「跟随项目名称」。</summary>
        public void ApplyProjectNameDefault(string? projectName)
        {
            _applyingProjectDefault = true;
            try
            {
                MaterialName = projectName?.Trim() ?? string.Empty;
            }
            finally
            {
                _applyingProjectDefault = false;
            }
        }

        public void AddItem()
        {
            string level = Owner.ConfidentialLevelOptions.Contains(ArchiveRegisterDomainValues.ConfidentialLevelDefault)
                ? ArchiveRegisterDomainValues.ConfidentialLevelDefault
                : Owner.ConfidentialLevelOptions.FirstOrDefault() ?? ArchiveRegisterDomainValues.ConfidentialLevelDefault;
            var item = new StockTextArchiveMediaItemViewModel(Owner)
            {
                Material = this,
                ConfidentialLevel = level,
                ContentCount = 1,
                MaterialCategory = ArchiveRegisterDomainValues.SimulatedMaterialCategoryText,
                OrganizationForm = ArchiveRegisterDomainValues.SimulatedOrganizationFormBound
            };
            item.EnsureDefaultsFromPage();
            Items.Add(item);
        }
    }

    /// <summary>
    /// 存档文本直办：资料子项录入行。
    /// </summary>
    public sealed class StockTextArchiveMediaItemViewModel : ViewModelBase
    {
        private string _contentDesc = string.Empty;
        private string _proposedFilingFactNo = string.Empty;
        private string _confidentialLevel = ArchiveRegisterDomainValues.ConfidentialLevelDefault;
        private int _contentCount = 1;
        private string _note = string.Empty;
        private string _materialCategory = ArchiveRegisterDomainValues.SimulatedMaterialCategoryText;
        private string _subCategory = string.Empty;
        private string _organizationForm = ArchiveRegisterDomainValues.SimulatedOrganizationFormBound;
        private string _sourceType = ArchiveRegisterDomainValues.SourceTypeInternal;
        private string _provideUnit = string.Empty;
        private bool _suppressProvideUnitApply;

        public StockTextArchiveMediaItemViewModel(StockTextArchiveMediaGroupViewModel owner)
        {
            Owner = owner;
            RefreshSubCategoryOptions();
        }

        public StockTextArchiveMediaGroupViewModel Owner { get; }

        /// <summary>本子项所属的资料名称。</summary>
        public StockTextArchiveMaterialGroupViewModel? Material { get; set; }

        public string ContentDesc
        {
            get => _contentDesc;
            set => SetProperty(ref _contentDesc, value);
        }

        /// <summary>本资料子项的拟立档编号预览。确认写入前不占用号段。</summary>
        public string ProposedFilingFactNo
        {
            get => _proposedFilingFactNo;
            internal set => SetProperty(ref _proposedFilingFactNo, value);
        }

        public string ConfidentialLevel
        {
            get => _confidentialLevel;
            set => SetProperty(ref _confidentialLevel, value);
        }

        public int ContentCount
        {
            get => _contentCount;
            set => SetProperty(ref _contentCount, value);
        }

        public string Note
        {
            get => _note;
            set => SetProperty(ref _note, value);
        }

        public string SourceType
        {
            get => _sourceType;
            set
            {
                string normalized = value?.Trim() ?? string.Empty;
                if (!SetProperty(ref _sourceType, normalized))
                {
                    return;
                }

                OnPropertyChanged(nameof(IsExternalSource));
                ApplyProvideUnitForSourceType();
            }
        }

        /// <summary>本子项资料来源是否为「外来」。</summary>
        public bool IsExternalSource =>
            string.Equals(SourceType, ArchiveRegisterDomainValues.SourceTypeExternal, StringComparison.Ordinal);

        public string ProvideUnit
        {
            get => _provideUnit;
            set => SetProperty(ref _provideUnit, value ?? string.Empty);
        }

        public string MaterialCategory
        {
            get => _materialCategory;
            set
            {
                if (SetProperty(ref _materialCategory, value))
                {
                    RefreshSubCategoryOptions();
                }
            }
        }

        public string SubCategory
        {
            get => _subCategory;
            set => SetProperty(ref _subCategory, value);
        }

        public string OrganizationForm
        {
            get => _organizationForm;
            set => SetProperty(ref _organizationForm, value);
        }

        public ObservableCollection<string> AvailableSubCategories { get; } = new();

        /// <summary>按 Excel 行写入子项。缺项保留已读到的值，不在这里补成可立档状态。</summary>
        public void ApplyImported(StockTextArchiveMediaItemDraft draft)
        {
            ContentDesc = draft.ContentDesc?.Trim() ?? string.Empty;
            ContentCount = draft.ContentCount;
            Note = draft.Note?.Trim() ?? string.Empty;
            EnsureChoice(Owner.ConfidentialLevelOptions, draft.ConfidentialLevel);
            if (!string.IsNullOrWhiteSpace(draft.ConfidentialLevel))
            {
                ConfidentialLevel = draft.ConfidentialLevel.Trim();
            }

            EnsureChoice(Owner.OrganizationFormOptions, draft.OrganizationForm);
            EnsureChoice(Owner.MaterialCategoryOptions, draft.MaterialCategory);
            if (!string.IsNullOrWhiteSpace(draft.MaterialCategory))
            {
                MaterialCategory = draft.MaterialCategory.Trim();
            }

            if (!string.IsNullOrWhiteSpace(draft.OrganizationForm))
            {
                OrganizationForm = draft.OrganizationForm.Trim();
            }

            string subCategory = draft.SubCategory?.Trim() ?? string.Empty;
            if (subCategory.Length > 0
                && !AvailableSubCategories.Any(option =>
                    string.Equals(option, subCategory, StringComparison.OrdinalIgnoreCase)))
            {
                AvailableSubCategories.Add(subCategory);
            }

            if (subCategory.Length > 0)
            {
                SubCategory = subCategory;
            }

            string sourceType = string.IsNullOrWhiteSpace(draft.SourceType)
                ? Owner.PageOwner.SourceType
                : draft.SourceType.Trim();
            string provideUnit = string.IsNullOrWhiteSpace(draft.ProvideUnit)
                ? Owner.PageOwner.ProvideUnit
                : draft.ProvideUnit.Trim();
            ApplyPageDefaults(sourceType, provideUnit);
        }

        private static void EnsureChoice(ObservableCollection<string> target, string? value)
        {
            string trimmed = value?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(trimmed))
            {
                return;
            }

            if (!target.Any(item => string.Equals(item, trimmed, StringComparison.Ordinal)))
            {
                target.Add(trimmed);
            }
        }

        /// <summary>按页面立档默认值补齐本子项来源与提供单位。</summary>
        public void EnsureDefaultsFromPage()
        {
            ApplyPageDefaults(Owner.PageOwner.SourceType, Owner.PageOwner.ProvideUnit);
        }

        /// <summary>写入来源/提供单位（用于页面默认值下推，避免触发再回写）。</summary>
        public void ApplyPageDefaults(string? sourceType, string? provideUnit)
        {
            _suppressProvideUnitApply = true;
            try
            {
                string nextSource = string.IsNullOrWhiteSpace(sourceType)
                    ? ArchiveRegisterDomainValues.SourceTypeInternal
                    : sourceType.Trim();
                if (!string.Equals(_sourceType, nextSource, StringComparison.Ordinal))
                {
                    _sourceType = nextSource;
                    OnPropertyChanged(nameof(SourceType));
                    OnPropertyChanged(nameof(IsExternalSource));
                }

                string nextProvide = provideUnit ?? string.Empty;
                if (!IsExternalSource && string.IsNullOrWhiteSpace(nextProvide))
                {
                    nextProvide = Owner.PageOwner.ResolveDefaultInternalProvideUnit();
                }

                if (!string.Equals(_provideUnit, nextProvide, StringComparison.Ordinal))
                {
                    _provideUnit = nextProvide;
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

            string internalDefault = Owner.PageOwner.ResolveDefaultInternalProvideUnit();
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
            var domainOptions = string.Equals(_materialCategory, ArchiveRegisterDomainValues.SimulatedMaterialCategoryMap, StringComparison.Ordinal)
                ? Owner.MapSubCategories
                : Owner.TextSubCategories;
            var options = domainOptions.Count > 0
                ? domainOptions
                : ArchiveRegisterDomainValues.GetSimulatedSubCategories(_materialCategory);

            string preferred = SubCategory?.Trim() ?? string.Empty;
            AvailableSubCategories.Clear();
            foreach (var option in options)
            {
                AvailableSubCategories.Add(option);
            }

            string? matched = AvailableSubCategories.FirstOrDefault(option =>
                string.Equals(option, preferred, StringComparison.OrdinalIgnoreCase));
            SubCategory = matched ?? (AvailableSubCategories.FirstOrDefault() ?? string.Empty);
        }
    }
}
