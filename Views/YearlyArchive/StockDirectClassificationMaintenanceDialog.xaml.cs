using System.Windows;
using System.Windows.Input;
using DocMgr.ViewModels.YearlyArchive;

namespace DocMgr.Views.YearlyArchive
{
    public partial class StockDirectClassificationMaintenanceDialog : Window
    {
        public StockDirectClassificationMaintenanceDialog()
        {
            InitializeComponent();
            PreviewKeyDown += OnPreviewKeyDown;
        }

        private async void Window_Loaded(object sender, RoutedEventArgs e)
        {
            if (DataContext is StockDirectClassificationMaintenanceDialogViewModel viewModel)
            {
                await viewModel.InitializeAsync();
            }
        }

        private void OnPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Escape)
            {
                return;
            }

            if (DataContext is StockDirectClassificationMaintenanceDialogViewModel viewModel
                && viewModel.CancelCommand.CanExecute(null))
            {
                viewModel.CancelCommand.Execute(null);
                e.Handled = true;
            }
        }
    }
}
