using System.Collections.ObjectModel;
using System.Windows.Input;
using DocMgr.Models.YearlyArchive;
using DocMgr.Services.Interfaces;
using DocMgr.Services.YearlyArchive;
using DocMgr.ViewModels.Base;

namespace DocMgr.ViewModels.YearlyArchive
{
    /// <summary>
    /// 立档台账中维护当前所选存量直办申请单的资料类型和所属子类。
    /// </summary>
    public sealed class StockDirectClassificationMaintenanceDialogViewModel : ViewModelBase
    {
        private readonly IReadOnlyList<FilingLedgerRow> _rows;
        private readonly int _preferredFilingFactId;
        private readonly IStockDirectClassificationMaintenanceService _maintenanceService;
        private readonly IArchiveRegisterService _archiveRegisterService;
        private readonly IDialogService _dialogService;
        private ArchiveRegisterPageDomainOptions? _pageOptions;
        private bool _initialized;
        private bool _isBusy;
        private bool _suppressBatchWrite;
        private string _batchMaterialCategory = string.Empty;
        private string _batchSubCategory = string.Empty;
        private string _formNo = string.Empty;
        private string _summaryText = "正在读取分类选项…";
        private string _batchHint = "先勾选要维护的行。批量赋值只写入已填写的字段。";

        public StockDirectClassificationMaintenanceDialogViewModel(
            IReadOnlyList<FilingLedgerRow> rows,
            int preferredFilingFactId,
            IStockDirectClassificationMaintenanceService maintenanceService,
            IArchiveRegisterService archiveRegisterService,
            IDialogService dialogService)
        {
            _rows = rows ?? Array.Empty<FilingLedgerRow>();
            _preferredFilingFactId = preferredFilingFactId;
            _maintenanceService = maintenanceService;
            _archiveRegisterService = archiveRegisterService;
            _dialogService = dialogService;
            Rows = new ObservableCollection<StockDirectClassificationEditRowViewModel>();
            CheckAllCommand = new RelayCommand(_ => SetAllChecked(true), _ => !IsBusy && Rows.Count > 0);
            InvertCheckedCommand = new RelayCommand(_ => InvertChecked(), _ => !IsBusy && Rows.Count > 0);
            ClearCheckedCommand = new RelayCommand(_ => SetAllChecked(false), _ => !IsBusy && Rows.Count > 0);
            ApplyBatchCommand = new RelayCommand(_ => ApplyBatch(), _ => !IsBusy && Rows.Any(row => row.IsChecked));
            SaveCommand = new RelayCommand(async _ => await SaveAsync(), _ => !IsBusy && Rows.Count > 0);
            CancelCommand = new RelayCommand(_ => RequestClose?.Invoke(false), _ => !IsBusy);
        }

        public event Action<bool?>? RequestClose;

        public ObservableCollection<StockDirectClassificationEditRowViewModel> Rows { get; }

        public ObservableCollection<string> BatchMaterialCategoryOptions { get; } = new();

        public ObservableCollection<string> BatchSubCategoryOptions { get; } = new();

        public ICommand CheckAllCommand { get; }

        public ICommand InvertCheckedCommand { get; }

        public ICommand ClearCheckedCommand { get; }

        public ICommand ApplyBatchCommand { get; }

        public ICommand SaveCommand { get; }

        public ICommand CancelCommand { get; }

        public bool IsBusy
        {
            get => _isBusy;
            private set
            {
                if (SetProperty(ref _isBusy, value))
                {
                    OnPropertyChanged(nameof(IsNotBusy));
                    CommandManager.InvalidateRequerySuggested();
                }
            }
        }

        public bool IsNotBusy => !IsBusy;

        public string SummaryText
        {
            get => _summaryText;
            private set => SetProperty(ref _summaryText, value);
        }

        public string BatchHint
        {
            get => _batchHint;
            private set => SetProperty(ref _batchHint, value);
        }

        public string BatchMaterialCategory
        {
            get => _batchMaterialCategory;
            set
            {
                if (_suppressBatchWrite)
                {
                    return;
                }

                string trimmed = value?.Trim() ?? string.Empty;
                if (!SetProperty(ref _batchMaterialCategory, trimmed))
                {
                    return;
                }

                RefreshBatchSubCategoryOptions();
            }
        }

        public string BatchSubCategory
        {
            get => _batchSubCategory;
            set
            {
                if (_suppressBatchWrite)
                {
                    return;
                }

                SetProperty(ref _batchSubCategory, value?.Trim() ?? string.Empty);
            }
        }

        public async Task InitializeAsync()
        {
            if (_initialized)
            {
                return;
            }

            _initialized = true;
            try
            {
                IsBusy = true;
                _pageOptions = await _archiveRegisterService.GetPageDomainOptionsAsync();
                Rows.Clear();
                _formNo = _rows.FirstOrDefault(row => !string.IsNullOrWhiteSpace(row.FormNo))?.FormNo?.Trim()
                    ?? string.Empty;
                foreach (FilingLedgerRow row in _rows)
                {
                    if (!string.Equals(row.FormNo?.Trim(), _formNo, StringComparison.Ordinal)
                        || !string.Equals(row.HandlingForm, FilingLedgerHandlingForm.StockDirect, StringComparison.Ordinal)
                        || row.FilingFactId <= 0
                        || row.MediaItemId <= 0)
                    {
                        continue;
                    }

                    Rows.Add(new StockDirectClassificationEditRowViewModel(this, row, _pageOptions));
                }

                StockDirectClassificationEditRowViewModel? preferred = Rows.FirstOrDefault(row =>
                    row.FilingFactId == _preferredFilingFactId);
                preferred?.SetChecked(true, notifyOwner: false);
                RefreshBatchOptions();
            }
            catch (Exception ex)
            {
                _dialogService.ShowError($"读取分类选项失败：{ex.Message}");
                RequestClose?.Invoke(false);
            }
            finally
            {
                IsBusy = false;
            }
        }

        internal IReadOnlyList<string> ResolveMaterialCategoryOptions(string? mediaKind) =>
            _pageOptions == null
                ? Array.Empty<string>()
                : StockDirectClassificationMaintenanceSupport.ResolveMaterialCategoryOptions(mediaKind, _pageOptions);

        internal IReadOnlyList<string> ResolveSubCategoryOptions(string? mediaKind, string? materialCategory) =>
            _pageOptions == null
                ? Array.Empty<string>()
                : StockDirectClassificationMaintenanceSupport.ResolveSubCategoryOptions(mediaKind, materialCategory, _pageOptions);

        internal void OnRowCheckChanged() => RefreshBatchOptions();

        internal void OnRowEdited() => UpdateSummary();

        private void SetAllChecked(bool value)
        {
            foreach (StockDirectClassificationEditRowViewModel row in Rows)
            {
                row.SetChecked(value, notifyOwner: false);
            }

            RefreshBatchOptions();
        }

        private void InvertChecked()
        {
            foreach (StockDirectClassificationEditRowViewModel row in Rows)
            {
                row.SetChecked(!row.IsChecked, notifyOwner: false);
            }

            RefreshBatchOptions();
        }

        private void ApplyBatch()
        {
            List<StockDirectClassificationEditRowViewModel> checkedRows = Rows.Where(row => row.IsChecked).ToList();
            if (checkedRows.Count == 0)
            {
                _dialogService.ShowMessage("请先勾选要批量赋值的行。");
                return;
            }

            if (checkedRows.Select(row => row.MediaKind).Distinct(StringComparer.Ordinal).Count() != 1)
            {
                _dialogService.ShowMessage("勾选行里同时有电子和模拟资料，请分开勾选后再批量赋值。");
                return;
            }

            if (string.IsNullOrWhiteSpace(BatchMaterialCategory) && string.IsNullOrWhiteSpace(BatchSubCategory))
            {
                _dialogService.ShowMessage("请先填写要批量写入的资料类型或所属子类。留空的字段不会覆盖各行。");
                return;
            }

            int skippedSubCategory = 0;
            foreach (StockDirectClassificationEditRowViewModel row in checkedRows)
            {
                if (!string.IsNullOrWhiteSpace(BatchMaterialCategory))
                {
                    row.MaterialCategory = BatchMaterialCategory;
                }

                if (string.IsNullOrWhiteSpace(BatchSubCategory))
                {
                    continue;
                }

                if (row.SubCategoryOptions.Any(option =>
                        string.Equals(option, BatchSubCategory, StringComparison.Ordinal)))
                {
                    row.SubCategory = BatchSubCategory;
                }
                else
                {
                    skippedSubCategory++;
                }
            }

            UpdateSummary();
            if (skippedSubCategory > 0)
            {
                _dialogService.ShowMessage(
                    $"有 {skippedSubCategory} 行的资料类型对不上所选子类，这些行的所属子类未改。");
            }
        }

        private async Task SaveAsync()
        {
            List<StockDirectClassificationEditRowViewModel> selected = Rows.Where(row => row.IsChecked).ToList();
            if (selected.Count == 0)
            {
                _dialogService.ShowMessage("请勾选要保存的记录。");
                return;
            }

            List<StockDirectClassificationEditRowViewModel> dirty = selected.Where(row => row.IsDirty).ToList();
            if (dirty.Count == 0)
            {
                _dialogService.ShowMessage("勾选行的资料类型和所属子类没有变化。");
                return;
            }

            string confirm =
                $"将更新 {dirty.Count} 条存量直办记录的资料类型和所属子类。"
                + Environment.NewLine
                + "只改这些记录自己的资料子项。电子迁档备份与原件需要分别维护。";
            if (!_dialogService.ShowConfirm(confirm, "确认维护分类"))
            {
                return;
            }

            try
            {
                IsBusy = true;
                List<StockDirectClassificationChange> changes = dirty
                    .Select(row => new StockDirectClassificationChange
                    {
                        FilingFactId = row.FilingFactId,
                        MaterialCategory = row.MaterialCategory,
                        SubCategory = row.SubCategory
                    })
                    .ToList();
                StockDirectClassificationMaintenanceResult result = await _maintenanceService.UpdateAsync(changes);
                if (!result.Succeeded || result.UpdatedCount <= 0)
                {
                    _dialogService.ShowMessage(string.IsNullOrWhiteSpace(result.Message) ? "没有写入分类。" : result.Message);
                    return;
                }

                _dialogService.ShowMessage(result.Message);
                RequestClose?.Invoke(true);
            }
            catch (Exception ex)
            {
                _dialogService.ShowError($"保存分类失败：{ex.Message}");
            }
            finally
            {
                IsBusy = false;
            }
        }

        private void RefreshBatchOptions()
        {
            List<StockDirectClassificationEditRowViewModel> checkedRows = Rows.Where(row => row.IsChecked).ToList();
            List<string> mediaKinds = checkedRows
                .Select(row => row.MediaKind)
                .Distinct(StringComparer.Ordinal)
                .ToList();
            string mediaKind = mediaKinds.Count == 1 ? mediaKinds[0] : string.Empty;
            IReadOnlyList<string> categories = string.IsNullOrEmpty(mediaKind)
                ? Array.Empty<string>()
                : ResolveMaterialCategoryOptions(mediaKind);
            SetBatchOptions(BatchMaterialCategoryOptions, categories, ref _batchMaterialCategory, nameof(BatchMaterialCategory));
            RefreshBatchSubCategoryOptions(checkedRows, mediaKind);
            if (checkedRows.Count == 0)
            {
                BatchHint = "先勾选要维护的行。批量赋值只写入已填写的字段。";
            }
            else if (mediaKinds.Count > 1)
            {
                BatchHint = "勾选行里同时有电子和模拟资料，请分开勾选后再批量赋值。";
            }
            else
            {
                BatchHint = "批量赋值只写入已填写的字段。留空则保持各行原值。只改资料类型时，对不上的子类改为该类型的默认子类。";
            }

            UpdateSummary();
        }

        private void RefreshBatchSubCategoryOptions()
        {
            List<StockDirectClassificationEditRowViewModel> checkedRows = Rows.Where(row => row.IsChecked).ToList();
            List<string> mediaKinds = checkedRows
                .Select(row => row.MediaKind)
                .Distinct(StringComparer.Ordinal)
                .ToList();
            RefreshBatchSubCategoryOptions(checkedRows, mediaKinds.Count == 1 ? mediaKinds[0] : string.Empty);
        }

        private void RefreshBatchSubCategoryOptions(
            IReadOnlyList<StockDirectClassificationEditRowViewModel> checkedRows,
            string mediaKind)
        {
            string category = _batchMaterialCategory;
            if (string.IsNullOrWhiteSpace(category))
            {
                List<string> currentCategories = checkedRows
                    .Select(row => row.MaterialCategory)
                    .Where(value => !string.IsNullOrWhiteSpace(value))
                    .Distinct(StringComparer.Ordinal)
                    .ToList();
                category = currentCategories.Count == 1 ? currentCategories[0] : string.Empty;
            }

            IReadOnlyList<string> subCategories = string.IsNullOrWhiteSpace(mediaKind) || string.IsNullOrWhiteSpace(category)
                ? Array.Empty<string>()
                : ResolveSubCategoryOptions(mediaKind, category);
            SetBatchOptions(BatchSubCategoryOptions, subCategories, ref _batchSubCategory, nameof(BatchSubCategory));
        }

        private void SetBatchOptions(
            ObservableCollection<string> target,
            IReadOnlyList<string> values,
            ref string selected,
            string propertyName)
        {
            _suppressBatchWrite = true;
            try
            {
                target.Clear();
                foreach (string value in values)
                {
                    if (!string.IsNullOrWhiteSpace(value) && !target.Contains(value))
                    {
                        target.Add(value);
                    }
                }
            }
            finally
            {
                _suppressBatchWrite = false;
            }

            string captured = selected;
            selected = target.FirstOrDefault(item => string.Equals(item, captured, StringComparison.Ordinal)) ?? string.Empty;
            OnPropertyChanged(propertyName);
        }

        private void UpdateSummary()
        {
            int checkedCount = Rows.Count(row => row.IsChecked);
            int dirtyCount = Rows.Count(row => row.IsChecked && row.IsDirty);
            string formText = string.IsNullOrWhiteSpace(_formNo) ? "当前申请单" : $"申请单 {_formNo}";
            SummaryText = $"{formText} 的存量直办 {Rows.Count} 条。已勾选 {checkedCount} 条，其中 {dirtyCount} 条有修改。";
        }
    }

    /// <summary>维护分类窗口中的一行。勾选后才参与批量赋值和保存。</summary>
    public sealed class StockDirectClassificationEditRowViewModel : ViewModelBase
    {
        private readonly StockDirectClassificationMaintenanceDialogViewModel _owner;
        private readonly string _originalMaterialCategory;
        private readonly string _originalSubCategory;
        private bool _isChecked;
        private bool _suppressSubCategoryWrite;
        private string _materialCategory = string.Empty;
        private string _subCategory = string.Empty;

        public StockDirectClassificationEditRowViewModel(
            StockDirectClassificationMaintenanceDialogViewModel owner,
            FilingLedgerRow source,
            ArchiveRegisterPageDomainOptions pageOptions)
        {
            ArgumentNullException.ThrowIfNull(owner);
            ArgumentNullException.ThrowIfNull(source);
            ArgumentNullException.ThrowIfNull(pageOptions);
            _owner = owner;
            FilingFactId = source.FilingFactId;
            MediaKind = source.MediaKind?.Trim() ?? string.Empty;
            FilingFactNo = source.FilingFactNo?.Trim() ?? string.Empty;
            ArchiveCopyRoleDisplay = source.ArchiveCopyRoleDisplay;
            MaterialName = source.MaterialName?.Trim() ?? string.Empty;
            ItemName = source.ItemName?.Trim() ?? string.Empty;

            IReadOnlyList<string> domainCategories =
                StockDirectClassificationMaintenanceSupport.ResolveMaterialCategoryOptions(MediaKind, pageOptions);
            string storedCategory = source.MaterialCategory?.Trim() ?? string.Empty;
            string? canonicalCategory = StockDirectClassificationMaintenanceSupport.Canonical(storedCategory, domainCategories);
            foreach (string option in domainCategories)
            {
                if (!string.IsNullOrWhiteSpace(option))
                {
                    MaterialCategoryOptions.Add(option);
                }
            }

            _materialCategory = canonicalCategory ?? storedCategory;
            if (canonicalCategory == null
                && !string.IsNullOrWhiteSpace(storedCategory)
                && !MaterialCategoryOptions.Contains(storedCategory))
            {
                MaterialCategoryOptions.Insert(0, storedCategory);
            }

            _originalMaterialCategory = _materialCategory;
            RefreshSubCategoryOptions(source.SubCategory, initializing: true);
            _originalSubCategory = _subCategory;
        }

        public int FilingFactId { get; }

        public string MediaKind { get; }

        public string FilingFactNo { get; }

        public string ArchiveCopyRoleDisplay { get; }

        public string MaterialName { get; }

        public string ItemName { get; }

        public ObservableCollection<string> MaterialCategoryOptions { get; } = new();

        public ObservableCollection<string> SubCategoryOptions { get; } = new();

        public bool IsDirty =>
            !string.Equals(_materialCategory, _originalMaterialCategory, StringComparison.Ordinal)
            || !string.Equals(_subCategory, _originalSubCategory, StringComparison.Ordinal);

        public bool IsChecked
        {
            get => _isChecked;
            set => SetChecked(value, notifyOwner: true);
        }

        public string MaterialCategory
        {
            get => _materialCategory;
            set
            {
                string trimmed = value?.Trim() ?? string.Empty;
                if (string.Equals(_materialCategory, trimmed, StringComparison.Ordinal))
                {
                    return;
                }

                _materialCategory = trimmed;
                OnPropertyChanged();
                RefreshSubCategoryOptions(_subCategory, initializing: false);
                _owner.OnRowEdited();
            }
        }

        public string SubCategory
        {
            get => _subCategory;
            set
            {
                if (_suppressSubCategoryWrite)
                {
                    return;
                }

                string trimmed = value?.Trim() ?? string.Empty;
                if (string.Equals(_subCategory, trimmed, StringComparison.Ordinal))
                {
                    return;
                }

                _subCategory = trimmed;
                OnPropertyChanged();
                _owner.OnRowEdited();
            }
        }

        public void SetChecked(bool value, bool notifyOwner)
        {
            if (_isChecked == value)
            {
                return;
            }

            _isChecked = value;
            OnPropertyChanged(nameof(IsChecked));
            if (notifyOwner)
            {
                _owner.OnRowCheckChanged();
            }
        }

        private void RefreshSubCategoryOptions(string? current, bool initializing)
        {
            IReadOnlyList<string> domainOptions = _owner.ResolveSubCategoryOptions(MediaKind, _materialCategory);
            string stored = current?.Trim() ?? string.Empty;
            string? canonical = StockDirectClassificationMaintenanceSupport.Canonical(stored, domainOptions);
            string picked = initializing
                ? canonical ?? stored
                : StockDirectClassificationMaintenanceSupport.PickSubCategory(
                    MediaKind,
                    _materialCategory,
                    domainOptions,
                    stored);

            _suppressSubCategoryWrite = true;
            try
            {
                SubCategoryOptions.Clear();
                foreach (string option in domainOptions)
                {
                    if (!string.IsNullOrWhiteSpace(option))
                    {
                        SubCategoryOptions.Add(option);
                    }
                }

                if (!string.IsNullOrWhiteSpace(picked) && !SubCategoryOptions.Contains(picked))
                {
                    SubCategoryOptions.Insert(0, picked);
                }

                _subCategory = picked;
            }
            finally
            {
                _suppressSubCategoryWrite = false;
            }

            OnPropertyChanged(nameof(SubCategory));
        }
    }
}
