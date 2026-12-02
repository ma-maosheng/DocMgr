using DocMgr.ViewModels.YearlyArchive;
using Microsoft.Extensions.DependencyInjection;
using System.Windows;
using System.Windows.Controls;

namespace DocMgr.Views.YearlyArchive
{
    public partial class StockHardDiskDirectFilingPage : Page
    {
        private readonly IServiceScope _pageScope;
        private readonly StockHardDiskDirectFilingViewModel _viewModel;

        public StockHardDiskDirectFilingPage()
        {
            InitializeComponent();

            _pageScope = App.CurrentProvider.CreateScope();
            _viewModel = _pageScope.ServiceProvider.GetRequiredService<StockHardDiskDirectFilingViewModel>();
            DataContext = _viewModel;

            Loaded += StockHardDiskDirectFilingPage_Loaded;
            Unloaded += StockHardDiskDirectFilingPage_Unloaded;
        }

        private async void StockHardDiskDirectFilingPage_Loaded(object sender, RoutedEventArgs e)
        {
            // Loaded 会从子元素冒泡。只在页面自身载入时初始化。
            if (!ReferenceEquals(e.OriginalSource, this))
            {
                return;
            }

            await _viewModel.InitializeAsync();
        }

        private void StockHardDiskDirectFilingPage_Unloaded(object sender, RoutedEventArgs e)
        {
            // Unloaded 同样冒泡。预览表虚拟化、折叠「提供单位」等会卸子元素，
            // 若据此释放页面作用域，二次扫描会撞上已释放的 AppDbContext。
            if (!ReferenceEquals(e.OriginalSource, this))
            {
                return;
            }

            Loaded -= StockHardDiskDirectFilingPage_Loaded;
            Unloaded -= StockHardDiskDirectFilingPage_Unloaded;
            _pageScope.Dispose();
        }
    }
}
