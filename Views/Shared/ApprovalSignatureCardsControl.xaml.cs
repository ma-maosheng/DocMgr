using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;

namespace DocMgr.Views.Shared
{
    /// <summary>
    /// 统一审批签字卡片：部门审核单独一行，生产科与资料室共用一行，分管院长共用一行。
    /// 某一行只需一人签字时，该签字卡从左侧排起。「审批通过」落在当前实际出现的最后一行签字右端。
    /// </summary>
    public partial class ApprovalSignatureCardsControl : UserControl
    {
        private const string DefaultSignatureHintText =
            "审批通过后按业务规则填入责任人姓名；签字日期可改，不能早于签批单首次打印日期。";

        private const int DeptHeadRowIndex = 2;
        private const int ReviewPairRowIndex = 3;
        private const int VicePresidentRowIndex = 5;
        private const int ApproveFallbackRowIndex = 6;

        private INotifyPropertyChanged? _observedViewModel;

        public static readonly DependencyProperty SignatureHintTextProperty =
            DependencyProperty.Register(
                nameof(SignatureHintText),
                typeof(string),
                typeof(ApprovalSignatureCardsControl),
                new PropertyMetadata(DefaultSignatureHintText));

        public ApprovalSignatureCardsControl()
        {
            InitializeComponent();
            Loaded += OnLoaded;
            Unloaded += OnUnloaded;
            DataContextChanged += OnDataContextChanged;
        }

        /// <summary>签字区顶部提示文案。</summary>
        public string SignatureHintText
        {
            get => (string)GetValue(SignatureHintTextProperty);
            set => SetValue(SignatureHintTextProperty, value);
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            AttachViewModel(DataContext);
            RefreshSignatureLayout();
        }

        private void OnUnloaded(object sender, RoutedEventArgs e)
        {
            DetachViewModel();
        }

        private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            AttachViewModel(e.NewValue);
            RefreshSignatureLayout();
        }

        private void AttachViewModel(object? dataContext)
        {
            DetachViewModel();
            if (dataContext is INotifyPropertyChanged notify)
            {
                _observedViewModel = notify;
                _observedViewModel.PropertyChanged += OnViewModelPropertyChanged;
            }
        }

        private void DetachViewModel()
        {
            if (_observedViewModel is null)
            {
                return;
            }

            _observedViewModel.PropertyChanged -= OnViewModelPropertyChanged;
            _observedViewModel = null;
        }

        private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName is null
                || e.PropertyName is "ShowDeptHead"
                    or "ShowProductionHead"
                    or "ShowArchiveRoomHead"
                    or "ShowArchiveDeputyPresident"
                    or "ShowProductionVicePresident"
                    or "ShowReviewSignerSection"
                    or "ShowApproveSignerSection")
            {
                RefreshSignatureLayout();
            }
        }

        /// <summary>按已启用节点重排单人签字行，并把审批通过放到最后一行签字的右端。</summary>
        private void RefreshSignatureLayout()
        {
            PlacePairRow(
                ProductionHeadCard,
                ArchiveRoomHeadCard,
                ReadFlag("ShowProductionHead"),
                ReadFlag("ShowArchiveRoomHead"));
            PlacePairRow(
                ArchiveDeputyPresidentCard,
                ProductionVicePresidentCard,
                ReadFlag("ShowArchiveDeputyPresident"),
                ReadFlag("ShowProductionVicePresident"));
            PlaceApproveButton();
        }

        /// <summary>双人行只剩一人时，把该签字卡放到左侧并拉满本行。</summary>
        private static void PlacePairRow(Border leftCard, Border rightCard, bool showLeft, bool showRight)
        {
            if (showLeft && showRight)
            {
                Grid.SetColumn(leftCard, 0);
                Grid.SetColumnSpan(leftCard, 1);
                Grid.SetColumn(rightCard, 2);
                Grid.SetColumnSpan(rightCard, 1);
                return;
            }

            if (showLeft)
            {
                Grid.SetColumn(leftCard, 0);
                Grid.SetColumnSpan(leftCard, 3);
                return;
            }

            if (showRight)
            {
                Grid.SetColumn(rightCard, 0);
                Grid.SetColumnSpan(rightCard, 3);
            }
        }

        /// <summary>按已启用节点，把审批通过放到最后一行签字的右端。</summary>
        private void PlaceApproveButton()
        {
            bool showVicePresidentRow = ReadFlag("ShowArchiveDeputyPresident") || ReadFlag("ShowProductionVicePresident");
            bool showReviewPairRow = ReadFlag("ShowProductionHead") || ReadFlag("ShowArchiveRoomHead");
            bool showDeptHeadRow = ReadFlag("ShowDeptHead");

            int targetRow;
            if (showVicePresidentRow)
            {
                targetRow = VicePresidentRowIndex;
                ApproveFallbackRow.Visibility = Visibility.Collapsed;
            }
            else if (showReviewPairRow)
            {
                targetRow = ReviewPairRowIndex;
                ApproveFallbackRow.Visibility = Visibility.Collapsed;
            }
            else if (showDeptHeadRow)
            {
                targetRow = DeptHeadRowIndex;
                ApproveFallbackRow.Visibility = Visibility.Collapsed;
            }
            else
            {
                targetRow = ApproveFallbackRowIndex;
                ApproveFallbackRow.Visibility = Visibility.Visible;
                ApproveFallbackRow.Height = 30;
            }

            Grid.SetRow(ApproveButton, targetRow);
        }

        private bool ReadFlag(string propertyName)
        {
            object? dataContext = DataContext;
            if (dataContext is null)
            {
                return false;
            }

            var property = dataContext.GetType().GetProperty(propertyName);
            return property?.GetValue(dataContext) is true;
        }
    }
}
