using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows.Input;
using DocMgr.ViewModels.Base;

namespace DocMgr.ViewModels.HardDiskMedia
{
    /// <summary>
    /// 资料立档拟使用硬盘选择弹窗 ViewModel。
    /// </summary>
    public class HardDiskMediumSelectionDialogViewModel : ViewModelBase
    {
        private const string SelectionModeBlankTarget = "BlankTarget";

        private readonly IHardDiskMediaService _hardDiskMediaService;
        private readonly IArchiveFilingService _archiveFilingService;
        private readonly IDialogService _dialogService;
        private readonly string? _initialSelectedCode;
        private readonly int? _currentElectronicArchiveUnitId;
        private readonly string _selectionMode;
        private readonly List<ArchiveFilingBlankHardDiskItemViewModel> _allDisks = new();
        private bool _isInitialized;
        private bool _isApplyingFilters;
        private string _keyword = string.Empty;
        private string _filterCapacity = HardDiskInStockSelectionFilter.AllText;
        private string _filterDiskType = HardDiskInStockSelectionFilter.AllText;
        private string _filterInterfaceType = HardDiskInStockSelectionFilter.AllText;
        private string _filterAsset = HardDiskInStockSelectionFilter.AllText;
        private ArchiveFilingBlankHardDiskItemViewModel? _selectedDisk;

        public HardDiskMediumSelectionDialogViewModel(
            IHardDiskMediaService hardDiskMediaService,
            IArchiveFilingService archiveFilingService,
            IDialogService dialogService,
            IEnumerable<string>? initialSelectedCodes = null,
            int? currentElectronicArchiveUnitId = null,
            string? selectionMode = null)
        {
            _hardDiskMediaService = hardDiskMediaService;
            _archiveFilingService = archiveFilingService;
            _dialogService = dialogService;
            _currentElectronicArchiveUnitId = currentElectronicArchiveUnitId;
            _selectionMode = selectionMode?.Trim() ?? string.Empty;
            _initialSelectedCode = (initialSelectedCodes ?? Enumerable.Empty<string>())
                .Select(code => code?.Trim())
                .FirstOrDefault(code => !string.IsNullOrWhiteSpace(code));

            AvailableDisks = new ObservableCollection<ArchiveFilingBlankHardDiskItemViewModel>();
            CapacityFilterOptions.Add(HardDiskInStockSelectionFilter.AllText);
            DiskTypeFilterOptions.Add(HardDiskInStockSelectionFilter.AllText);
            InterfaceTypeFilterOptions.Add(HardDiskInStockSelectionFilter.AllText);
            ConfirmCommand = new RelayCommand(_ => Confirm());
            CancelCommand = new RelayCommand(_ => RequestClose?.Invoke(false));
            SearchCommand = new RelayCommand(async _ => await SearchAsync());
        }

        public ObservableCollection<ArchiveFilingBlankHardDiskItemViewModel> AvailableDisks { get; }

        public ObservableCollection<string> CapacityFilterOptions { get; } = new();

        public ObservableCollection<string> DiskTypeFilterOptions { get; } = new();

        public ObservableCollection<string> InterfaceTypeFilterOptions { get; } = new();

        public IReadOnlyList<string> AssetFilterOptions => HardDiskInStockSelectionFilter.AssetFilterOptions;

        public string Keyword
        {
            get => _keyword;
            set
            {
                if (SetProperty(ref _keyword, value))
                {
                    ApplyLocalFilter();
                }
            }
        }

        public string FilterCapacity
        {
            get => _filterCapacity;
            set
            {
                if (SetProperty(ref _filterCapacity, value))
                {
                    ApplyLocalFilter();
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
                    ApplyLocalFilter();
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
                    ApplyLocalFilter();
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
                    ApplyLocalFilter();
                }
            }
        }

        public ArchiveFilingBlankHardDiskItemViewModel? SelectedDisk
        {
            get => _selectedDisk;
            set => SetProperty(ref _selectedDisk, value);
        }

        public ICommand ConfirmCommand { get; }
        public ICommand CancelCommand { get; }
        public ICommand SearchCommand { get; }

        public IReadOnlyList<HardDiskMedium> SelectedMedia => SelectedDisk == null
            ? Array.Empty<HardDiskMedium>()
            : new[] { SelectedDisk.Source };

        public string HintText => _selectionMode switch
        {
            SelectionModeBlankTarget => "仅列出硬盘柜中在库、可正常使用的空白硬盘；已被登记占用或已关联其他电子袋的硬盘不会显示。",
            _ => "请选择一块拟用于资料立档的硬盘。"
        };

        public event Action<bool?>? RequestClose;

        public async Task InitializeAsync()
        {
            if (_isInitialized)
            {
                return;
            }

            _isInitialized = true;
            await SearchAsync();
        }

        private async Task SearchAsync()
        {
            if (!string.Equals(_selectionMode, SelectionModeBlankTarget, StringComparison.Ordinal)
                && !string.IsNullOrWhiteSpace(_selectionMode))
            {
                _dialogService.ShowMessage("当前弹窗仅支持资料立档库内空盘选择。", "提示");
                AvailableDisks.Clear();
                SelectedDisk = null;
                return;
            }

            var media = await _hardDiskMediaService.GetArchiveFilingCandidateBlankHardDisksAsync(null);
            var linkInfos = await _archiveFilingService.GetElectronicArchiveLinkInfosAsync(media.Select(item => item.Id));

            _allDisks.Clear();
            _allDisks.AddRange(media
                .Where(item => !HasBlockingElectronicArchiveLink(item.Id, linkInfos))
                .Select(item => new ArchiveFilingBlankHardDiskItemViewModel(item)));
            RebuildFilterOptions();
            ApplyLocalFilter();
        }

        private void RebuildFilterOptions()
        {
            _isApplyingFilters = true;
            try
            {
                HardDiskInStockSelectionFilter.FillDistinctOptions(
                    CapacityFilterOptions,
                    _allDisks.Select(item => item.Capacity),
                    _filterCapacity,
                    out _filterCapacity);
                HardDiskInStockSelectionFilter.FillDistinctOptions(
                    DiskTypeFilterOptions,
                    _allDisks.Select(item => item.DiskType),
                    _filterDiskType,
                    out _filterDiskType);
                HardDiskInStockSelectionFilter.FillDistinctOptions(
                    InterfaceTypeFilterOptions,
                    _allDisks.Select(item => item.InterfaceType),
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

        private void ApplyLocalFilter()
        {
            if (_isApplyingFilters)
            {
                return;
            }

            string keyword = Keyword?.Trim() ?? string.Empty;
            string? previousCode = SelectedDisk?.DiskCode ?? _initialSelectedCode;
            AvailableDisks.Clear();
            foreach (ArchiveFilingBlankHardDiskItemViewModel item in _allDisks)
            {
                if (!MatchesKeyword(item, keyword)
                    || !HardDiskInStockSelectionFilter.MatchesOption(FilterCapacity, item.Capacity)
                    || !HardDiskInStockSelectionFilter.MatchesOption(FilterDiskType, item.DiskType)
                    || !HardDiskInStockSelectionFilter.MatchesOption(FilterInterfaceType, item.InterfaceType)
                    || !HardDiskInStockSelectionFilter.MatchesAsset(FilterAsset, item.AssetNumber))
                {
                    continue;
                }

                AvailableDisks.Add(item);
            }

            SelectedDisk = AvailableDisks.FirstOrDefault(item =>
                               string.Equals(item.DiskCode, previousCode, StringComparison.Ordinal))
                           ?? AvailableDisks.FirstOrDefault();
        }

        private static bool MatchesKeyword(ArchiveFilingBlankHardDiskItemViewModel item, string keyword)
        {
            if (keyword.Length == 0)
            {
                return true;
            }

            return Contains(item.DiskCode, keyword)
                || Contains(item.AssetNumber, keyword)
                || Contains(item.SerialNumber, keyword)
                || Contains(item.Brand, keyword)
                || Contains(item.InterfaceType, keyword)
                || Contains(item.Capacity, keyword)
                || Contains(item.DiskType, keyword)
                || Contains(item.CurrentLocation, keyword);
        }

        private static bool Contains(string? value, string keyword) =>
            value?.Contains(keyword, StringComparison.OrdinalIgnoreCase) == true;

        private bool HasBlockingElectronicArchiveLink(int mediumId, IReadOnlyList<HardDiskElectronicArchiveLinkInfo> linkInfos)
        {
            var relatedLinks = linkInfos
                .Where(link => link.HardDiskMediumId == mediumId)
                .ToList();

            if (relatedLinks.Count == 0)
            {
                return false;
            }

            if (_currentElectronicArchiveUnitId == null)
            {
                return true;
            }

            return relatedLinks.Any(link => link.ElectronicArchiveUnitId != _currentElectronicArchiveUnitId);
        }

        private void Confirm()
        {
            if (SelectedDisk == null)
            {
                _dialogService.ShowMessage("请选择一块拟用于资料立档的在库空硬盘。");
                return;
            }

            RequestClose?.Invoke(true);
        }
    }

    /// <summary>
    /// 资料立档候选空盘列表项。
    /// </summary>
    public class ArchiveFilingBlankHardDiskItemViewModel
    {
        public ArchiveFilingBlankHardDiskItemViewModel(HardDiskMedium source)
        {
            Source = source ?? throw new ArgumentNullException(nameof(source));
        }

        public HardDiskMedium Source { get; }

        public string DiskCode => Source.DiskCode;
        public string AssetNumber => Source.AssetNumber;
        public string DiskType => Source.DiskType;
        public string SerialNumber => Source.SerialNumber;
        public string Brand => Source.Brand;
        public string Capacity => Source.Capacity;
        public DateTime? FactoryDate => Source.FactoryDate;
        public string InterfaceType => Source.InterfaceType;
        public string CurrentLocation => Source.Ledger?.StorageLocation ?? string.Empty;
    }
}
