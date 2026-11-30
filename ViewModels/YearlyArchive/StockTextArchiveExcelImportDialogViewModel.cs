using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using DocMgr.Models.YearlyArchive;
using DocMgr.Services.Interfaces;
using DocMgr.ViewModels.Base;

namespace DocMgr.ViewModels.YearlyArchive
{
    /// <summary>
    /// 存档文本直办 Excel 导入预览。一次只把展开的一盒读入直办立档页，不在本窗写入。
    /// </summary>
    public sealed class StockTextArchiveExcelImportDialogViewModel : ViewModelBase
    {
        private readonly IStockTextArchiveDirectFilingService _filingService;
        private readonly IUserContextService _userContextService;
        private readonly IDialogService _dialogService;
        private readonly IReadOnlyList<StockTextArchiveExcelBoxDraft> _boxes;
        private IReadOnlyList<StockTextArchiveExcelBoxValidation> _validations =
            Array.Empty<StockTextArchiveExcelBoxValidation>();

        private bool _isBusy;
        private string _summaryText = "正在校验…";
        private int? _expandedBoxIndex;

        public StockTextArchiveExcelImportDialogViewModel(
            IReadOnlyList<StockTextArchiveExcelBoxDraft> boxes,
            IStockTextArchiveDirectFilingService filingService,
            IUserContextService userContextService,
            IDialogService dialogService)
        {
            _boxes = boxes ?? Array.Empty<StockTextArchiveExcelBoxDraft>();
            _filingService = filingService;
            _userContextService = userContextService;
            _dialogService = dialogService;
            Rows = new ObservableCollection<StockTextArchiveExcelImportRowViewModel>();
            ConfirmCommand = new RelayCommand(_ => Confirm(), _ => !IsBusy && HasExpandedBox);
            CancelCommand = new RelayCommand(_ => RequestClose?.Invoke(false), _ => !IsBusy);
            ToggleBoxCommand = new RelayCommand(param => ToggleBox(param as StockTextArchiveExcelImportRowViewModel), _ => !IsBusy);
        }

        public ObservableCollection<StockTextArchiveExcelImportRowViewModel> Rows { get; }

        public ICommand ConfirmCommand { get; }

        public ICommand CancelCommand { get; }

        /// <summary>展开或折叠指定档案盒。同一时刻只保留一盒展开。</summary>
        public ICommand ToggleBoxCommand { get; }

        public event Action<bool?>? RequestClose;

        /// <summary>用户确认读入的那一盒。取消时为 null。</summary>
        public StockTextArchiveExcelBoxDraft? SelectedBox { get; private set; }

        /// <summary>已展开一盒时才允许读入直办立档页。</summary>
        public bool HasExpandedBox => _expandedBoxIndex.HasValue;

        public int InvalidCount => _validations.Count(item => !item.CanImport);

        public int BoxCount => _validations.Count;

        public int ItemCount => _validations.Sum(item => item.Box.Items.Count);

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

        public string SummaryText
        {
            get => _summaryText;
            private set => SetProperty(ref _summaryText, value);
        }

        public async Task InitializeAsync()
        {
            IsBusy = true;
            try
            {
                var validations = await _filingService.ValidateExcelImportAsync(
                    _boxes,
                    _userContextService.CurrentUser);
                _validations = validations;
                _expandedBoxIndex = null;
                RebuildRows();
                RefreshSummary();
            }
            finally
            {
                IsBusy = false;
            }
        }

        private void ToggleBox(StockTextArchiveExcelImportRowViewModel? row)
        {
            if (row == null || !row.IsBoxHeader)
            {
                return;
            }

            _expandedBoxIndex = _expandedBoxIndex == row.BoxIndex ? null : row.BoxIndex;
            RebuildRows();
            RefreshSummary();
            CommandManager.InvalidateRequerySuggested();
        }

        private void RebuildRows()
        {
            Rows.Clear();
            for (int index = 0; index < _validations.Count; index++)
            {
                StockTextArchiveExcelBoxValidation validation = _validations[index];
                bool expanded = _expandedBoxIndex == index;
                Rows.Add(StockTextArchiveExcelImportRowViewModel.CreateForBox(validation, index, expanded));
                if (!expanded)
                {
                    continue;
                }

                IReadOnlyList<StockTextArchiveMediaItemDraft> items = validation.Box.Items
                    ?? Array.Empty<StockTextArchiveMediaItemDraft>();
                foreach (StockTextArchiveMediaItemDraft item in items)
                {
                    Rows.Add(StockTextArchiveExcelImportRowViewModel.CreateForItem(validation, item));
                }
            }
        }

        private void Confirm()
        {
            if (_expandedBoxIndex is not int index || index < 0 || index >= _validations.Count)
            {
                _dialogService.ShowMessage("请先展开要导入的档案盒。", "无法导入");
                return;
            }

            SelectedBox = _validations[index].Box;
            RequestClose?.Invoke(true);
        }

        private void RefreshSummary()
        {
            if (BoxCount == 0)
            {
                SummaryText = "未解析到档案盒。";
                return;
            }

            string expandedHint = "请展开一个档案盒。";
            if (_expandedBoxIndex is int index && index >= 0 && index < _validations.Count)
            {
                StockTextArchiveExcelBoxDraft box = _validations[index].Box;
                string location = string.IsNullOrWhiteSpace(box.NormalizedBoxLocationCode)
                    ? box.SourceBoxLocationCode
                    : box.NormalizedBoxLocationCode;
                expandedHint = string.IsNullOrWhiteSpace(location)
                    ? "当前已展开一盒。"
                    : $"当前展开：{location.Trim()}。";
            }

            SummaryText =
                $"共 {BoxCount} 盒、{ItemCount} 条子项。{expandedHint}"
                + "「导入展开的档案盒」只把这一盒读入直办立档页，字段不全也可以读入；写入在页面「确认立档」中完成。";
            if (InvalidCount > 0)
            {
                SummaryText += $" 其中 {InvalidCount} 盒校验未通过，仍可先读入后在页面补全。";
            }
        }
    }

    /// <summary>
    /// Excel 导入预览行。盒头行可折叠，展开后才列出该盒的资料子项。
    /// </summary>
    public sealed class StockTextArchiveExcelImportRowViewModel
    {
        private StockTextArchiveExcelImportRowViewModel()
        {
        }

        public static StockTextArchiveExcelImportRowViewModel CreateForItem(
            StockTextArchiveExcelBoxValidation validation,
            StockTextArchiveMediaItemDraft item)
        {
            return new StockTextArchiveExcelImportRowViewModel
            {
                IsBoxHeader = false,
                IsExpanded = false,
                BoxIndex = -1,
                MaterialName = item.MaterialName?.Trim() ?? string.Empty,
                ItemName = item.ContentDesc ?? string.Empty,
                CopyCountText = item.ContentCount.ToString(),
                ConfidentialLevel = item.ConfidentialLevel ?? string.Empty,
                MaterialCategory = item.MaterialCategory ?? string.Empty,
                SubCategory = item.SubCategory ?? string.Empty,
                OrganizationForm = item.OrganizationForm ?? string.Empty,
                ItemNote = item.Note ?? string.Empty
            };
        }

        public static StockTextArchiveExcelImportRowViewModel CreateForBox(
            StockTextArchiveExcelBoxValidation validation,
            int boxIndex,
            bool expanded)
        {
            int itemCount = validation.Box.Items?.Count ?? 0;
            return new StockTextArchiveExcelImportRowViewModel
            {
                IsBoxHeader = true,
                IsExpanded = expanded,
                BoxIndex = boxIndex,
                SequenceNo = validation.Box.SequenceNo == 0 ? string.Empty : validation.Box.SequenceNo.ToString(),
                Year = validation.Box.Year,
                ProjectName = validation.Box.ProjectName,
                ProjectCode = validation.Box.ProjectCode,
                MaterialName = validation.Box.MaterialName,
                SourceType = validation.Box.SourceType,
                ProvideUnit = validation.Box.ProvideUnit,
                ArchivePurpose = validation.Box.ArchivePurpose,
                MediaType = validation.Box.MediaType,
                BoxCountText = validation.Box.ClaimedBoxCount?.ToString() ?? string.Empty,
                BoxLocation = string.IsNullOrWhiteSpace(validation.Box.NormalizedBoxLocationCode)
                    ? validation.Box.SourceBoxLocationCode
                    : validation.Box.NormalizedBoxLocationCode,
                BoxSpecification = validation.Box.BoxSpecification,
                BoxRemarks = validation.Box.Remarks,
                ItemName = $"共 {itemCount} 条子项",
                StatusText = validation.CanImport ? "校验通过" : "待完善",
                ErrorText = validation.Errors.Count == 0
                    ? string.Empty
                    : string.Join("；", validation.Errors)
            };
        }

        public bool IsBoxHeader { get; private init; }

        public bool IsExpanded { get; private init; }

        /// <summary>在预览列表中的档案盒序号。子项行无此序号。</summary>
        public int BoxIndex { get; private init; }

        public string ExpandGlyph => IsBoxHeader ? (IsExpanded ? "▼" : "▶") : string.Empty;

        public string SequenceNo { get; private init; } = string.Empty;

        public string Year { get; private init; } = string.Empty;

        public string ProjectName { get; private init; } = string.Empty;

        public string ProjectCode { get; private init; } = string.Empty;

        public string MaterialName { get; private init; } = string.Empty;

        public string SourceType { get; private init; } = string.Empty;

        public string ProvideUnit { get; private init; } = string.Empty;

        public string ArchivePurpose { get; private init; } = string.Empty;

        public string MediaType { get; private init; } = string.Empty;

        public string BoxCountText { get; private init; } = string.Empty;

        public string BoxLocation { get; private init; } = string.Empty;

        public string BoxSpecification { get; private init; } = string.Empty;

        public string BoxRemarks { get; private init; } = string.Empty;

        public string ItemName { get; private init; } = string.Empty;

        public string CopyCountText { get; private init; } = string.Empty;

        public string ConfidentialLevel { get; private init; } = string.Empty;

        public string MaterialCategory { get; private init; } = string.Empty;

        public string SubCategory { get; private init; } = string.Empty;

        public string OrganizationForm { get; private init; } = string.Empty;

        public string ItemNote { get; private init; } = string.Empty;

        public string StatusText { get; private init; } = string.Empty;

        public string ErrorText { get; private init; } = string.Empty;
    }
}
