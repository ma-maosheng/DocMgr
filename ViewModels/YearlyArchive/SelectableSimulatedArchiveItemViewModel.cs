using DocMgr.ViewModels.Base;

namespace DocMgr.ViewModels.YearlyArchive
{
    /// <summary>
    /// 模拟介质待立档资料子项选择项。
    /// </summary>
    public sealed class SelectableSimulatedArchiveItemViewModel : ViewModelBase
    {
        private bool _isSelected;

        public int MediaItemId { get; init; }

        public int RecordId { get; init; }

        public string FormNo { get; init; } = string.Empty;

        public string MaterialName { get; init; } = string.Empty;

        public string MediaType { get; init; } = string.Empty;

        public string MaterialCategory { get; init; } = string.Empty;

        public string SubCategory { get; init; } = string.Empty;

        public string DataOrganizationForm { get; init; } = string.Empty;

        public string ContentDesc { get; init; } = string.Empty;

        /// <summary>已写入的立档事实编号。尚未入盒时为空。</summary>
        public string FilingFactNo { get; init; } = string.Empty;

        private string _proposedFilingFactNo = string.Empty;

        /// <summary>
        /// 列表展示编号。已入盒时为已写入的立档编号；尚未入盒且本次勾选时为拟立档编号预览。
        /// 确认写入前不占用号段。
        /// </summary>
        public string ProposedFilingFactNo
        {
            get => string.IsNullOrWhiteSpace(FilingFactNo) ? _proposedFilingFactNo : FilingFactNo;
            internal set
            {
                string next = value?.Trim() ?? string.Empty;
                if (string.Equals(_proposedFilingFactNo, next, StringComparison.Ordinal))
                {
                    return;
                }

                _proposedFilingFactNo = next;
                OnPropertyChanged();
            }
        }

        public int ContentCount { get; init; }

        public string Note { get; init; } = string.Empty;

        public bool CanSelect { get; init; } = true;

        public string ArchiveStatusText { get; init; } = string.Empty;

        public string ArchiveSequenceNo { get; init; } = string.Empty;

        public string ArchiveLocationCode { get; init; } = string.Empty;

        public bool IsSelected
        {
            get => _isSelected;
            set => SetProperty(ref _isSelected, value);
        }
    }
}
