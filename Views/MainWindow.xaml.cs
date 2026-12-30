using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Navigation;
using System.Windows.Threading;
using DocMgr.Infrastructure;
using DocMgr.Infrastructure.UiTheme;
using DocMgr.Models.HardDiskMedia;
using DocMgr.Models.NetworkTransfer;
using DocMgr.Models.OpticalDiscMedia;
using DocMgr.Models.Shared;
using DocMgr.Models.YearlyArchive;
using DocMgr.Services.Interfaces;
using DocMgr.Services.YearlyArchive;
using DocMgr.Views.Cabinets;
using DocMgr.Views.HardDiskMedia;
using DocMgr.Views.HistoryArchive;
using DocMgr.Views.NetworkTransfer;
using DocMgr.Views.Projects;
using DocMgr.Views.SystemSettings;
using DocMgr.ViewModels.YearlyArchive;
using DocMgr.Views.Inventory;
using DocMgr.Views.YearlyArchive;
using Microsoft.Extensions.DependencyInjection;


namespace DocMgr.Views
{
    public partial class MainWindow : Window
    {
        public User? CurrentUser { get; private set; }

        private readonly IServiceScope _windowScope;
        private readonly IUserContextService _userContextService;
        private readonly IDbOperationLogContextService _operationLogContextService;
        private readonly IServiceScopeFactory _scopeFactory;
        private IToDoCenterService? _toDoCenter;
        private readonly IToDoNotificationPresenter _toDoNotificationPresenter;
        private DispatcherTimer? _sessionHeartbeatTimer;
        private DispatcherTimer? _upgradeCheckTimer;
        private DateTime _lastSessionCheckUtc = DateTime.MinValue;
        private static readonly TimeSpan SessionCheckInterval = TimeSpan.FromSeconds(8);
        private static readonly TimeSpan UpgradeCheckInterval = TimeSpan.FromSeconds(20);
        private bool _isHandlingSessionInvalidation;
        private bool _isSessionInvalid;
        private bool _isCheckingUpgrade;
        private Button? _activeNavButton;

        public MainWindow(User user)
        {
            InitializeComponent();

            _windowScope = App.CurrentProvider.CreateScope();
            _userContextService = _windowScope.ServiceProvider.GetRequiredService<IUserContextService>();
            _operationLogContextService = _windowScope.ServiceProvider.GetRequiredService<IDbOperationLogContextService>();
            _scopeFactory = _windowScope.ServiceProvider.GetRequiredService<IServiceScopeFactory>();
            _toDoNotificationPresenter = _windowScope.ServiceProvider.GetRequiredService<IToDoNotificationPresenter>();

            WindowState = WindowState.Maximized;
            CurrentUser = user;

            if (CurrentUser != null)
            {
                TxtCurrentUserName.Text = CurrentUser.RealName;
                TxtCurrentUserDept.Text = CurrentUser.Department;
                TxtCurrentUserRole.Text = CurrentUser.Role;
            }

            ApplyAppVersionText();
            ApplyPermissions();
            UpdateMenuVisibility();
            InitializeNavMenuBehavior();

            Loaded += MainWindow_Loaded;
            Closed += MainWindow_Closed;
            Activated += MainWindow_Activated;
            MainContentFrame.Navigated += MainContentFrame_Navigated;
            MainContentFrame.NavigationFailed += MainContentFrame_NavigationFailed;
            PreviewMouseDown += MainWindow_PreviewMouseDown;
            PreviewKeyDown += MainWindow_PreviewKeyDown;
            UpdateCurrentPageActions();
        }

        public MainWindow()
        {
            InitializeComponent();
            _windowScope = App.CurrentProvider.CreateScope();
            _userContextService = _windowScope.ServiceProvider.GetRequiredService<IUserContextService>();
            _operationLogContextService = _windowScope.ServiceProvider.GetRequiredService<IDbOperationLogContextService>();
            _scopeFactory = _windowScope.ServiceProvider.GetRequiredService<IServiceScopeFactory>();
            _toDoNotificationPresenter = _windowScope.ServiceProvider.GetRequiredService<IToDoNotificationPresenter>();
            ApplyAppVersionText();
            InitializeNavMenuBehavior();
            Closed += MainWindow_Closed;
            Activated += MainWindow_Activated;
            MainContentFrame.Navigated += MainContentFrame_Navigated;
            MainContentFrame.NavigationFailed += MainContentFrame_NavigationFailed;
            PreviewMouseDown += MainWindow_PreviewMouseDown;
            PreviewKeyDown += MainWindow_PreviewKeyDown;
            UpdateCurrentPageActions();
        }

        private void ApplyAppVersionText()
        {
            TxtAppVersion.Text = $"版本 {AppVersionInfo.DisplayVersion}";
        }

        private void MainWindow_Loaded(object sender, RoutedEventArgs e)
        {
            _toDoCenter = _windowScope.ServiceProvider.GetRequiredService<IToDoCenterService>();
            _toDoCenter.PropertyChanged += ToDoCenter_PropertyChanged;

            UpdateToDoBadge();
            StartSessionHeartbeat();
            StartUpgradeCheck();
            _ = InitializeAfterLoginAsync();
            _ = TryUpgradeIfPublishedNewerAsync();
        }

        private async Task InitializeAfterLoginAsync()
        {
            if (CurrentUser == null || _toDoCenter == null)
            {
                return;
            }

            try
            {
                using var scope = _scopeFactory.CreateScope();
                var prefService = scope.ServiceProvider.GetRequiredService<IUserPreferenceService>();
                var preference = await prefService.GetOrCreateAsync(CurrentUser.Id).ConfigureAwait(true);
                UiThemeApplySupport.Apply(preference.UiThemeKey);
                await _toDoCenter.ApplyPreferenceAsync(preference).ConfigureAwait(true);

                UpdateToDoBadge();

                if (_toDoCenter.EnableToDoPopup && _toDoCenter.PendingCount > 0)
                {
                    _toDoNotificationPresenter.Show(
                        this,
                        _toDoCenter.Items,
                        OpenToDoItemAsync,
                        AcknowledgeToDosAsync);
                }
            }
            catch (Exception ex)
            {
                AppRuntimeLog.Write("登录后加载待办失败。", ex);
            }
        }

        private void MainWindow_Closed(object? sender, EventArgs e)
        {
            StopSessionHeartbeat();
            StopUpgradeCheck();
            Activated -= MainWindow_Activated;
            MainContentFrame.Navigated -= MainContentFrame_Navigated;
            MainContentFrame.NavigationFailed -= MainContentFrame_NavigationFailed;
            PreviewMouseDown -= MainWindow_PreviewMouseDown;
            PreviewKeyDown -= MainWindow_PreviewKeyDown;

            if (_toDoCenter != null)
            {
                _toDoCenter.PropertyChanged -= ToDoCenter_PropertyChanged;
                _toDoCenter.StopAutoRefresh();
            }

            ReleaseCurrentSession();
            _windowScope.Dispose();
        }

        private void StartSessionHeartbeat()
        {
            if (_sessionHeartbeatTimer != null)
            {
                return;
            }

            _sessionHeartbeatTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(10)
            };

            _sessionHeartbeatTimer.Tick += SessionHeartbeatTimer_Tick;
            _sessionHeartbeatTimer.Start();
        }

        private void StopSessionHeartbeat()
        {
            if (_sessionHeartbeatTimer == null)
            {
                return;
            }

            _sessionHeartbeatTimer.Tick -= SessionHeartbeatTimer_Tick;
            _sessionHeartbeatTimer.Stop();
            _sessionHeartbeatTimer = null;
        }

        private void SessionHeartbeatTimer_Tick(object? sender, EventArgs e)
        {
            if (_isHandlingSessionInvalidation || _isSessionInvalid || AppReleaseClientUpgradeSupport.IsUpgradeInProgress)
            {
                return;
            }

            EnsureSessionIsValid(force: true);
        }

        private void StartUpgradeCheck()
        {
            if (_upgradeCheckTimer != null)
            {
                return;
            }

            _upgradeCheckTimer = new DispatcherTimer
            {
                Interval = UpgradeCheckInterval
            };
            _upgradeCheckTimer.Tick += UpgradeCheckTimer_Tick;
            _upgradeCheckTimer.Start();
        }

        private void StopUpgradeCheck()
        {
            if (_upgradeCheckTimer == null)
            {
                return;
            }

            _upgradeCheckTimer.Tick -= UpgradeCheckTimer_Tick;
            _upgradeCheckTimer.Stop();
            _upgradeCheckTimer = null;
        }

        private void UpgradeCheckTimer_Tick(object? sender, EventArgs e)
        {
            _ = TryUpgradeIfPublishedNewerAsync();
        }

        /// <summary>
        /// 已打开的主窗口也检查库内安装包。数据库服务器本机与其他终端一样，发现更高版本后自动安装。
        /// </summary>
        private async Task TryUpgradeIfPublishedNewerAsync()
        {
            if (_isCheckingUpgrade
                || _isHandlingSessionInvalidation
                || _isSessionInvalid
                || AppReleaseClientUpgradeSupport.IsUpgradeInProgress)
            {
                return;
            }

            _isCheckingUpgrade = true;
            bool beganUpgrade = false;
            try
            {
                AppReleasePackageSummary? published;
                using (var scope = _scopeFactory.CreateScope())
                {
                    var appReleaseService = scope.ServiceProvider.GetRequiredService<IAppReleaseService>();
                    published = await appReleaseService.GetPublishedAsync().ConfigureAwait(true);
                }

                if (published == null || !AppReleaseClientUpgradeSupport.NeedsUpgrade(published.Version))
                {
                    return;
                }

                if (!AppReleaseClientUpgradeSupport.TryBeginUpgrade())
                {
                    return;
                }

                beganUpgrade = true;
                StopUpgradeCheck();
                StopSessionHeartbeat();
                _toDoCenter?.StopAutoRefresh();
                IsEnabled = false;

                ShowMessageBox(
                    AppReleaseClientUpgradeSupport.BuildUpgradePrompt(published.Version),
                    "软件升级",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);

                AppReleaseUpgradeStartResult started;
                using (var scope = _scopeFactory.CreateScope())
                {
                    var appReleaseService = scope.ServiceProvider.GetRequiredService<IAppReleaseService>();
                    started = await appReleaseService.DownloadAndStartInstallerAsync(published.Id).ConfigureAwait(true);
                }

                if (!started.Started)
                {
                    AppReleaseClientUpgradeSupport.ClearUpgradeMark();
                    IsEnabled = true;
                    StartSessionHeartbeat();
                    StartUpgradeCheck();
                    ShowMessageBox(started.Message, "软件升级", MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }

                ReleaseCurrentSession();
                Application.Current.Shutdown();
            }
            catch (Exception ex)
            {
                AppRuntimeLog.Write("检查软件升级失败。", ex);
                if (!beganUpgrade)
                {
                    return;
                }

                AppReleaseClientUpgradeSupport.ClearUpgradeMark();
                IsEnabled = true;
                if (_sessionHeartbeatTimer == null && !_isSessionInvalid)
                {
                    StartSessionHeartbeat();
                }

                if (_upgradeCheckTimer == null && !_isSessionInvalid)
                {
                    StartUpgradeCheck();
                }
            }
            finally
            {
                _isCheckingUpgrade = false;
            }
        }

        private void MainWindow_Activated(object? sender, EventArgs e)
        {
            if (_isSessionInvalid)
            {
                return;
            }

            EnsureSessionIsValid(force: true);
        }

        private void MainWindow_PreviewMouseDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if (EnsureSessionIsValid())
            {
                return;
            }

            e.Handled = true;
        }

        private void MainWindow_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (EnsureSessionIsValid())
            {
                return;
            }

            e.Handled = true;
        }

        private bool EnsureSessionIsValid(bool force = false)
        {
            if (_isHandlingSessionInvalidation || _isSessionInvalid)
            {
                return false;
            }

            if (AppReleaseClientUpgradeSupport.IsUpgradeInProgress)
            {
                return true;
            }

            string? sessionId = _userContextService.CurrentSessionId;
            if (string.IsNullOrWhiteSpace(sessionId))
            {
                return false;
            }

            if (!force && DateTime.UtcNow - _lastSessionCheckUtc < SessionCheckInterval)
            {
                return true;
            }

            UserSessionHeartbeatResult heartbeatResult;
            try
            {
                using var scope = _scopeFactory.CreateScope();
                var userService = scope.ServiceProvider.GetRequiredService<IUserService>();
                heartbeatResult = userService.RefreshSession(sessionId);
                _lastSessionCheckUtc = DateTime.UtcNow;
            }
            catch (Exception ex)
            {
                // 数据库短暂不可用时不拦住鼠标和键盘，避免整个窗口点不了。
                AppRuntimeLog.Write("会话校验失败，本次不拦截操作。", ex);
                return true;
            }

            if (heartbeatResult.IsValid)
            {
                return true;
            }

            _isHandlingSessionInvalidation = true;
            _isSessionInvalid = true;

            try
            {
                HandleSessionInvalidation(heartbeatResult);
            }
            finally
            {
                _isHandlingSessionInvalidation = false;
            }

            return false;
        }

        private void HandleSessionInvalidation(UserSessionHeartbeatResult heartbeatResult)
        {
            StopSessionHeartbeat();
            StopUpgradeCheck();
            IsEnabled = false;
            _toDoCenter?.StopAutoRefresh();
            _userContextService.Clear();
            ClearSearchFilterPool();

            ShowMessageBox(
                heartbeatResult.Message,
                "登录状态失效",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);

            UiThemeApplySupport.ApplyDefault();
            var loginWindow = new LoginWindow();
            Application.Current.MainWindow = loginWindow;
            loginWindow.Show();

            Close();
        }

        private void ReleaseCurrentSession()
        {
            string? sessionId = _userContextService.CurrentSessionId;
            if (!string.IsNullOrWhiteSpace(sessionId))
            {
                try
                {
                    using var scope = _scopeFactory.CreateScope();
                    var userService = scope.ServiceProvider.GetRequiredService<IUserService>();
                    userService.Logout(sessionId);
                }
                catch (Exception ex)
                {
                    // 当前库已被删除时无法再写注销记录，退出仍应继续。
                    System.Diagnostics.Debug.WriteLine(ex);
                }
            }

            _userContextService.Clear();
            ClearSearchFilterPool();
        }

        /// <summary>注销或会话失效时丢掉筛选池，避免下一登录用户看到上一会话的挑选。</summary>
        private void ClearSearchFilterPool()
        {
            _windowScope.ServiceProvider.GetRequiredService<IArchiveFilingSearchPoolSession>().ClearAll();
        }

        private void ToDoCenter_PropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(IToDoCenterService.PendingCount))
            {
                UpdateToDoBadge();
            }
        }

        private void UpdateToDoBadge()
        {
            if (_toDoCenter == null || !_toDoCenter.EnableToDoBadge)
            {
                BdToDoBadge.Visibility = Visibility.Collapsed;
                return;
            }

            var count = _toDoCenter.PendingCount;
            if (count <= 0)
            {
                BdToDoBadge.Visibility = Visibility.Collapsed;
                return;
            }

            TxtToDoBadge.Text = count > 99 ? "99+" : count.ToString();
            BdToDoBadge.Visibility = Visibility.Visible;
        }

        private async void BtnToDoCenter_Click(object sender, RoutedEventArgs e)
        {
            if (_toDoCenter == null)
            {
                _toDoCenter = _windowScope.ServiceProvider.GetRequiredService<IToDoCenterService>();
                await _toDoCenter.RefreshAsync();
            }

            _toDoNotificationPresenter.Show(
                this,
                _toDoCenter.Items,
                OpenToDoItemAsync,
                AcknowledgeToDosAsync);
        }

        private void BtnGoBack_Click(object sender, RoutedEventArgs e)
        {
            GoBackCurrentPage();
        }

        private void BtnReturnHome_Click(object sender, RoutedEventArgs e)
        {
            ReturnHome();
        }

        public void GoBackCurrentPage()
        {
            if (!MainContentFrame.CanGoBack)
            {
                return;
            }

            MainContentFrame.GoBack();
        }

        public void ReturnHome()
        {
            try
            {
                ClearNavigationHistory();
                MainContentFrame.Content = null;
                TxtPageTitle.Text = "首页";
                SetActiveNavButton(null);
                UpdateCurrentPageActions();
            }
            catch (Exception ex)
            {
                ShowMessageBox(
                    "返回首页时发生错误：\n\n" + ex.Message,
                    "导航错误",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
                UpdateCurrentPageActions();
            }
        }

        public void CloseCurrentPage()
        {
            ReturnHome();
        }

        public void NavigateToArchiveRegisterPage(int? recordId = null, ArchiveRegisterWorkspaceMode mode = ArchiveRegisterWorkspaceMode.Application)
        {
            MainContentFrame.Navigate(new ArchiveRegisterWorkbenchPage(mode, recordId));
        }

        public void NavigateToArchiveDetailPage(
            int recordId,
            ArchiveDetailHighlightContext? searchHighlight = null,
            string? filterPoolMediaKind = null,
            int? filingFactId = null)
        {
            if (recordId <= 0)
            {
                ShowMessageBox("无效的记录编号。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            TxtPageTitle.Text = searchHighlight == null
                ? "年度资料（资料查看）"
                : "年度资料（资料查看·检索定位）";
            MainContentFrame.Navigate(new ArchiveDetailPage(recordId, searchHighlight, filterPoolMediaKind, filingFactId));
        }

        private void MainContentFrame_Navigated(object sender, NavigationEventArgs e)
        {
            TxtPageTitle.Text = ResolvePageTitle(MainContentFrame.Content);
            _operationLogContextService.SetCurrentPage(TxtPageTitle.Text);
            UpdateActiveNavHighlight();
            UpdateCurrentPageActions();
        }

        /// <summary>
        /// 根据当前 Frame 内容高亮对应侧栏菜单项。
        /// </summary>
        private void UpdateActiveNavHighlight()
        {
            SetActiveNavButton(ResolveNavButtonForContent(MainContentFrame.Content));
        }

        private void SetActiveNavButton(Button? button)
        {
            if (ReferenceEquals(_activeNavButton, button))
            {
                return;
            }

            if (_activeNavButton != null)
            {
                _activeNavButton.Tag = null;
            }

            _activeNavButton = button;

            if (button != null)
            {
                button.Tag = "Active";
                EnsureNavPathExpanded(button);
            }
        }

        /// <summary>
        /// 侧栏同级菜单手风琴：展开一项时收起其它同级项，减少纵向撑开。
        /// </summary>
        private void InitializeNavMenuBehavior()
        {
            foreach (var expander in EnumerateLogicalExpanders(NavMenuPanel))
            {
                expander.Expanded += NavExpander_Expanded;
            }
        }

        private void NavExpander_Expanded(object sender, RoutedEventArgs e)
        {
            if (!ReferenceEquals(e.OriginalSource, sender) || sender is not Expander expanded)
            {
                return;
            }

            CollapseSiblingExpanders(expanded);
        }

        /// <summary>
        /// 打开当前页对应菜单路径，并收起同级其它分组。
        /// </summary>
        private static void EnsureNavPathExpanded(DependencyObject start)
        {
            var chain = new List<Expander>();
            for (var current = start; current != null; current = LogicalTreeHelper.GetParent(current))
            {
                if (current is Expander expander)
                {
                    chain.Add(expander);
                }
            }

            chain.Reverse();
            foreach (var expander in chain)
            {
                CollapseSiblingExpanders(expander);
                expander.IsExpanded = true;
            }
        }

        private static void CollapseSiblingExpanders(Expander expanded)
        {
            if (expanded.Parent is not Panel panel)
            {
                return;
            }

            foreach (var sibling in panel.Children.OfType<Expander>())
            {
                if (ReferenceEquals(sibling, expanded))
                {
                    continue;
                }

                CollapseExpanderTree(sibling);
            }
        }

        private static void CollapseExpanderTree(Expander expander)
        {
            expander.IsExpanded = false;
            if (expander.Content is not Panel panel)
            {
                return;
            }

            foreach (var child in panel.Children.OfType<Expander>())
            {
                CollapseExpanderTree(child);
            }
        }

        private static IEnumerable<Expander> EnumerateLogicalExpanders(DependencyObject root)
        {
            foreach (var child in LogicalTreeHelper.GetChildren(root))
            {
                if (child is not DependencyObject childObject)
                {
                    continue;
                }

                if (childObject is Expander expander)
                {
                    yield return expander;
                }

                foreach (var nested in EnumerateLogicalExpanders(childObject))
                {
                    yield return nested;
                }
            }
        }

        private Button? ResolveNavButtonForContent(object? content)
        {
            return content switch
            {
                null => null,
                ProjectSettingPage => BtnProjectInfo,
                ArchiveRegisterWorkbenchPage page => ResolveArchiveRegisterNavButton(page),
                ArchiveFilingPage => BtnArchiveFiling,
                StockOpticalDiscDirectFilingPage => BtnStockOpticalDiscDirectFiling,
                StockHardDiskDirectFilingPage => BtnStockHardDiskDirectFiling,
                StockTextArchiveDirectFilingPage => BtnStockTextArchiveDirectFiling,
                ArchiveFilingLedgerPage => BtnArchiveFilingLedger,
                StockContainerOverviewPage => BtnStockContainerOverview,
                ArchiveSimulatedRelocationPage => BtnArchiveSimulatedRelocation,
                ArchiveElectronicRelocationPage => BtnArchiveElectronicRelocation,
                ArchiveRelocationLedgerPage => BtnArchiveRelocationLedger,
                ArchiveSearchPage => BtnArchiveSearch,
                ArchiveFilingSearchPage page => ResolveArchiveFilingSearchNavButton(page),
                ArchiveFilingSearchPoolPage => BtnArchiveFilingSearchPool,
                ArchiveOutboundWorkbenchPage page => ResolveArchiveOutboundNavButton(page),
                ArchiveReturnWorkbenchPage page => ResolveArchiveReturnNavButton(page),
                ArchiveCirculationLedgerPage => BtnArchiveCirculationLedger,
                ArchiveCrossDomainTransferLedgerPage => BtnArchiveCrossDomainTransferLedger,
                ArchiveInventoryRegisterPage page => ResolveArchiveInventoryRegisterNavButton(page),
                ArchiveDisposalPage page => ResolveArchiveDisposalNavButton(page),
                NetworkInboundApplicationPage => BtnNetInboundApply,
                NetworkInboundApprovalPage => BtnNetInboundApprove,
                NetworkOutboundApplicationPage => BtnNetOutboundApply,
                NetworkOutboundApprovalPage => BtnNetOutboundApprove,
                NetworkOnNetAssetLedgerPage => BtnNetOnNetLedger,
                NetworkOnNetDisposalPage => BtnNetDispose,
                TopoMapPage => BtnHistMap,
                AerialPhotoPage => BtnHistAerial,
                OtherMapPage => BtnOtherData,
                HistoryMiscMaterialPage => BtnHistMisc,
                HistoryArchiveBoxLedgerPage => BtnHistBoxLedger,
                HistoryArchiveDisposalPage => BtnHistDisposal,
                CabinetLayoutPage => BtnCabRegister,
                CabinetSearchPage => BtnCabSearch,
                HardDiskMediaPage => BtnDiskSearch,
                HardDiskMediumLedgerPage => BtnDiskRegister,
                HardDiskMediaOutboundWorkbenchPage page => ResolveHardDiskOutboundNavButton(page),
                HardDiskMediaReturnRegistrationPage page => ResolveHardDiskReturnNavButton(page),
                HardDiskInventoryRegisterPage => BtnDiskInventoryRegister,
                HardDiskDisposalPage => BtnDiskOffWarehouse,
                HardDiskMediaTransactionPage => BtnDiskDispose,
                OpticalDiscMediaPage => BtnOpticalDiscOverview,
                OpticalDiscMediumLedgerPage => BtnOpticalDiscLedger,
                UserManagementPage => BtnUserMgr,
                DeptSettingPage => BtnDeptMgr,
                RoleSettingPage => BtnRoleMgr,
                ApprovalWorkflowSettingsPage => BtnApprovalWorkflow,
                ServerPathSettingPage => BtnServerPathMgr,
                AdvancedDataPage => BtnAdvancedData,
                BusinessLogicSettingsPage => BtnBusinessLogicSettings,
                UserPreferencePage => BtnUserPreference,
                DbOperationLogPage => BtnDbOperationLog,
                ToDoOverviewPage => BtnToDoOverview,
                _ => null
            };
        }

        private Button? ResolveArchiveFilingSearchNavButton(ArchiveFilingSearchPage page)
        {
            if (page.DataContext is ArchiveFilingSearchViewModel viewModel)
            {
                if (string.Equals(viewModel.MediaKind, ArchiveRegisterDomainValues.MediaKindElectronic, StringComparison.Ordinal))
                {
                    return BtnArchiveElectronicFilingSearch;
                }

                if (string.Equals(viewModel.MediaKind, ArchiveRegisterDomainValues.MediaKindSimulated, StringComparison.Ordinal))
                {
                    return BtnArchiveSimulatedFilingSearch;
                }
            }

            return BtnArchiveSearch;
        }

        private Button ResolveArchiveRegisterNavButton(ArchiveRegisterWorkbenchPage page) =>
            page.WorkspaceMode == ArchiveRegisterWorkspaceMode.Application
                ? BtnArchiveRegisterApply
                : BtnArchiveRegisterApprove;

        private Button ResolveArchiveOutboundNavButton(ArchiveOutboundWorkbenchPage page) =>
            page.WorkspaceMode == ArchiveOutboundWorkspaceMode.Application
                ? BtnArchiveOutboundApply
                : BtnArchiveOutboundApproval;

        private Button ResolveArchiveReturnNavButton(ArchiveReturnWorkbenchPage page) =>
            page.WorkspaceMode == ArchiveReturnWorkspaceMode.Application
                ? BtnArchiveReturnApply
                : BtnArchiveReturnApproval;

        private Button ResolveHardDiskOutboundNavButton(HardDiskMediaOutboundWorkbenchPage page) =>
            page.WorkspaceMode == HardDiskOutboundWorkspaceMode.Application
                ? BtnDiskBorrow
                : BtnDiskApproval;

        private Button ResolveHardDiskReturnNavButton(HardDiskMediaReturnRegistrationPage page) =>
            page.WorkspaceMode == HardDiskReturnWorkspaceMode.Approval
                ? BtnDiskReturnApproval
                : BtnDiskReturnApply;

        private void MainContentFrame_NavigationFailed(object? sender, NavigationFailedEventArgs e)
        {
            e.Handled = true;
            Exception? ex = e.Exception;
            ShowMessageBox(
                "打开页面失败，已取消导航。\n\n" + (ex?.Message ?? "未知错误"),
                "导航错误",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            UpdateCurrentPageActions();
        }

        private void UpdateCurrentPageActions()
        {
            bool hasActivePage = MainContentFrame.Content is Page;
            bool canGoBack = hasActivePage && MainContentFrame.CanGoBack;

            if (FindName("BtnGoBack") is Button goBackButton)
            {
                goBackButton.IsEnabled = canGoBack;
                goBackButton.Visibility = hasActivePage ? Visibility.Visible : Visibility.Collapsed;
            }

            if (FindName("BtnReturnHome") is Button returnHomeButton)
            {
                returnHomeButton.IsEnabled = hasActivePage;
                returnHomeButton.Visibility = hasActivePage ? Visibility.Visible : Visibility.Collapsed;
            }

            MainContentFrame.Visibility = hasActivePage ? Visibility.Visible : Visibility.Collapsed;

            if (FindName("HomeContentPanel") is FrameworkElement homeContentPanel)
            {
                homeContentPanel.Visibility = hasActivePage ? Visibility.Collapsed : Visibility.Visible;
            }
        }

        private void ClearNavigationHistory()
        {
            if (MainContentFrame.JournalOwnership != JournalOwnership.OwnsJournal)
            {
                return;
            }

            while (MainContentFrame.RemoveBackEntry() != null)
            {
            }
        }

        private static string ResolvePageTitle(object? content)
        {
            return content switch
            {
                null => "首页",
                ArchiveRegisterWorkbenchPage page => page.WorkspaceMode == ArchiveRegisterWorkspaceMode.Application
                    ? "年度资料（建档与立档·建档申请）"
                    : "年度资料（建档与立档·建档办理）",
                ArchiveDetailPage => "年度资料（资料查看）",
                ArchiveFilingPage => "年度资料（建档与立档·资料立档）",
                StockOpticalDiscDirectFilingPage => "年度资料（建档与立档·存量光盘直办）",
                StockHardDiskDirectFilingPage => "年度资料（建档与立档·存量硬盘直办）",
                StockTextArchiveDirectFilingPage => "年度资料（建档与立档·存量文本直办）",
                ArchiveFilingLedgerPage => "年度资料（建档与立档·立档台账）",
                StockContainerOverviewPage => "库房与介质（库管资料总览）",
                ArchiveRelocationLedgerPage => "年度资料（迁档·迁档台账）",
                ArchiveCirculationLedgerPage => "年度资料（实物流转·流转台账）",
                ArchiveCrossDomainTransferLedgerPage => "年度资料（出入网·跨域流转台账）",
                ArchiveInventoryRegisterPage page => string.Equals(
                        page.MediaKind,
                        ArchiveInventoryRegisterDomainValues.MediaKindElectronic,
                        StringComparison.Ordinal)
                    ? "年度资料（盘库与离库·电子资料盘库）"
                    : "年度资料（盘库与离库·模拟资料盘库）",
                ArchiveDisposalPage page => string.Equals(
                        page.MediaKind,
                        ArchiveRegisterDomainValues.MediaKindElectronic,
                        StringComparison.Ordinal)
                    ? "年度资料（盘库与离库·电子资料离库处置）"
                    : "年度资料（盘库与离库·模拟资料离库处置）",
                ArchiveSimulatedRelocationPage => "年度资料（迁档·模拟介质资料迁档）",
                ArchiveElectronicRelocationPage => "年度资料（迁档·电子介质资料迁档）",
                ArchiveOutboundWorkbenchPage page => page.WorkspaceMode == ArchiveOutboundWorkspaceMode.Application
                    ? "年度资料（实物流转·借出申请）"
                    : "年度资料（实物流转·借出办理）",
                NetworkInboundApplicationPage => "年度资料（出入网·入网申请）",
                NetworkInboundApprovalPage => "年度资料（出入网·入网办理）",
                NetworkOutboundApplicationPage => "年度资料（出入网·出网申请）",
                NetworkOutboundApprovalPage => "年度资料（出入网·出网办理）",
                NetworkOnNetAssetLedgerPage => "年度资料（出入网·在网数据台账）",
                NetworkOnNetDisposalPage => "年度资料（出入网·在网数据处置）",
                ArchiveReturnWorkbenchPage page => page.WorkspaceMode == ArchiveReturnWorkspaceMode.Application
                    ? "年度资料（实物流转·归还申请）"
                    : "年度资料（实物流转·归还办理）",
                ArchiveSearchPage => "年度资料（检索·资料检索(综合模式)）",
                ProjectSettingPage => "年度资料（项目信息）",
                CabinetLayoutPage => "库房与介质（档案柜·档案柜登记）",
                CabinetSearchPage => "库房与介质（档案柜·开柜查看）",
                TopoMapPage => "历史存档（地形图图件）",
                OtherMapPage => "历史存档（其他资料）",
                HistoryMiscMaterialPage => "历史存档（杂项资料）",
                AerialPhotoPage => "历史存档（航摄胶片、像片）",
                HistoryArchiveBoxLedgerPage => "历史存档（资料台账与资料处置·台账）",
                HistoryArchiveDisposalPage => "历史存档（资料台账与资料处置·处置）",
                HardDiskMediumLedgerPage => "库房与介质（硬盘·初始登记）",
                OpticalDiscMediaPage => "库房与介质（光盘·概览）",
                OpticalDiscMediumLedgerPage => "库房与介质（光盘·光盘台账）",
                HardDiskMediaOutboundWorkbenchPage page => page.WorkspaceMode == HardDiskOutboundWorkspaceMode.Application
                    ? "库房与介质（硬盘·出库申请）"
                    : "库房与介质（硬盘·出库办理）",
                HardDiskMediaReturnRegistrationPage page => page.WorkspaceMode == HardDiskReturnWorkspaceMode.Approval
                    ? "库房与介质（硬盘·归还办理）"
                    : "库房与介质（硬盘·归还申请）",
                HardDiskMediaTransactionPage => "库房与介质（硬盘·硬盘台账）",
                HardDiskInventoryRegisterPage => "库房与介质（硬盘·盘库登记）",
                HardDiskDisposalPage => "库房与介质（硬盘·离库处置）",
                HardDiskMediaPage => "库房与介质（硬盘·概览）",
                UserManagementPage => "系统设置（用户管理）",
                DeptSettingPage => "系统设置（部门设置）",
                RoleSettingPage => "系统设置（角色概览）",
                ApprovalWorkflowSettingsPage => "系统设置（审核审批）",
                ServerPathSettingPage => "系统设置（服务器路径设置）",
                UserPreferencePage => "系统设置（个人设置）",
                BusinessLogicSettingsPage => "系统设置（逾期设置）",
                DbOperationLogPage => "系统设置（数据库操作日志）",
                UserSessionMonitorPage => "系统设置（在线用户与登录记录）",
                ToDoOverviewPage => "系统设置（待办事项总览）",
                AdvancedDataPage => "高级数据管理",
                _ => "首页"
            };
        }

        public Task OpenToDoItemAsync(ToDoItem item)
        {
            if (item == null) return Task.CompletedTask;

            bool isApplicantDraft = IsApplicantDraftToDo(item);

            if (item.BizType == "YearlyArchiveRegister")
            {
                using var scope = _scopeFactory.CreateScope();
                var reg = scope.ServiceProvider.GetRequiredService<IArchiveRegisterService>();
                var mode = !isApplicantDraft && reg.IsArchiveAdminUser(CurrentUser)
                    ? ArchiveRegisterWorkspaceMode.Approval
                    : ArchiveRegisterWorkspaceMode.Application;
                NavigateToArchiveRegisterPage(item.BizId > 0 ? item.BizId : null, mode);
                return Task.CompletedTask;
            }

            if (item.BizType == "YearlyArchiveFiling")
            {
                TxtPageTitle.Text = "年度资料（建档与立档·资料立档）";
                MainContentFrame.Navigate(new ArchiveFilingPage());
                return Task.CompletedTask;
            }

            if (item.BizType == "HardDiskMediaApplication")
            {
                if (isApplicantDraft)
                {
                    TxtPageTitle.Text = "库房与介质（硬盘·出库申请）";
                    MainContentFrame.Navigate(new HardDiskMediaOutboundWorkbenchPage());
                    return Task.CompletedTask;
                }

                NavigateToHardDiskApprovalPage(item.BizId);
                return Task.CompletedTask;
            }

            if (item.BizType == "HardDiskMediaReturnRegistration")
            {
                NavigateToHardDiskReturnPage(isApplicantDraft
                    ? HardDiskReturnWorkspaceMode.Application
                    : HardDiskReturnWorkspaceMode.Approval);
                return Task.CompletedTask;
            }

            if (item.BizType == "HardDiskDisposal")
            {
                TxtPageTitle.Text = "库房与介质（硬盘·离库处置）";
                MainContentFrame.Navigate(new HardDiskDisposalPage());
                return Task.CompletedTask;
            }

            if (item.BizType == "HardDiskInventoryRegister")
            {
                TxtPageTitle.Text = "库房与介质（硬盘·盘库登记）";
                MainContentFrame.Navigate(new HardDiskInventoryRegisterPage());
                return Task.CompletedTask;
            }

            if (item.BizType == "HistoryArchiveDisposal")
            {
                TxtPageTitle.Text = "历史存档（资料台账与资料处置·处置）";
                MainContentFrame.Navigate(new HistoryArchiveDisposalPage());
                return Task.CompletedTask;
            }

            if (item.BizType == "ArchiveDisposal")
            {
                string mediaKind = ArchiveRegisterDomainValues.MediaKindSimulated;
                if (!string.IsNullOrWhiteSpace(item.Title)
                    && item.Title.Contains("电子资料离库处置", StringComparison.Ordinal))
                {
                    mediaKind = ArchiveRegisterDomainValues.MediaKindElectronic;
                }

                NavigateToArchiveDisposalPage(mediaKind);
                return Task.CompletedTask;
            }

            if (item.BizType == "ArchiveInventoryRegister")
            {
                string mediaKind = ArchiveInventoryRegisterDomainValues.MediaKindSimulated;
                if (!string.IsNullOrWhiteSpace(item.Title)
                    && item.Title.Contains("电子资料盘库登记", StringComparison.Ordinal))
                {
                    mediaKind = ArchiveInventoryRegisterDomainValues.MediaKindElectronic;
                }

                NavigateToArchiveInventoryRegisterPage(mediaKind);
                return Task.CompletedTask;
            }

            if (item.BizType == "NetworkOnNetDisposal")
            {
                TxtPageTitle.Text = "年度资料（出入网·在网数据处置）";
                MainContentFrame.Navigate(new NetworkOnNetDisposalPage());
                return Task.CompletedTask;
            }

            if (item.BizType == "YearlyArchiveOutboundApproval"
                || item.BizType == "YearlyArchiveOutboundHandover")
            {
                if (isApplicantDraft)
                {
                    NavigateToArchiveOutboundApplyPage(item.BizId > 0 ? item.BizId : null);
                    return Task.CompletedTask;
                }

                TxtPageTitle.Text = "年度资料（实物流转·借出办理）";
                MainContentFrame.Navigate(new ArchiveOutboundWorkbenchPage(ArchiveOutboundWorkspaceMode.Approval, item.BizId));
                return Task.CompletedTask;
            }

            if (item.BizType == "NetworkInboundApproval" || item.BizType == "NetworkInboundHandover")
            {
                if (isApplicantDraft)
                {
                    NavigateToNetworkInboundApplyPage(item.BizId);
                    return Task.CompletedTask;
                }

                TxtPageTitle.Text = "年度资料（出入网·入网办理）";
                MainContentFrame.Navigate(new NetworkInboundApprovalPage(item.BizId));
                return Task.CompletedTask;
            }

            if (item.BizType == "NetworkOutboundApproval" || item.BizType == "NetworkOutboundHandover")
            {
                if (isApplicantDraft)
                {
                    TxtPageTitle.Text = "年度资料（出入网·出网申请）";
                    MainContentFrame.Navigate(new NetworkOutboundApplicationPage(item.BizId));
                    return Task.CompletedTask;
                }

                TxtPageTitle.Text = "年度资料（出入网·出网办理）";
                MainContentFrame.Navigate(new NetworkOutboundApprovalPage(item.BizId));
                return Task.CompletedTask;
            }

            if (item.BizType == "HardDiskMediaOutboundOverdue")
            {
                NavigateToHardDiskReturnPage(HardDiskReturnWorkspaceMode.Application);
                return Task.CompletedTask;
            }

            if (item.BizType == "YearlyArchiveReturn")
            {
                NavigateToArchiveReturnPage(ArchiveReturnWorkspaceMode.Approval);
                return Task.CompletedTask;
            }

            if (item.BizType == "YearlyArchiveReturnRecord")
            {
                NavigateToArchiveReturnPage(isApplicantDraft
                    ? ArchiveReturnWorkspaceMode.Application
                    : ArchiveReturnWorkspaceMode.Approval);
                return Task.CompletedTask;
            }

            ShowMessageBox($"暂不支持该待办类型跳转：{item.BizType}", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return Task.CompletedTask;
        }

        /// <summary>弹出系统提示前先关闭待办提醒窗，避免挡操作。</summary>
        private MessageBoxResult ShowMessageBox(
            string message,
            string caption,
            MessageBoxButton button,
            MessageBoxImage icon)
        {
            _toDoNotificationPresenter.Close();
            return MessageBox.Show(this, message, caption, button, icon);
        }

        private static bool IsApplicantDraftToDo(ToDoItem item)
        {
            if (!string.IsNullOrWhiteSpace(item.Stage)
                && string.Equals(item.Stage.Trim(), "草稿-待提交", StringComparison.Ordinal))
            {
                return true;
            }

            string id = item.Id?.Trim() ?? string.Empty;
            return id.EndsWith("-DRAFT", StringComparison.Ordinal)
                   || id.EndsWith("-RETURN-DRAFT", StringComparison.Ordinal);
        }

        public async Task AcknowledgeToDosAsync(IEnumerable<ToDoItem> items)
        {
            if (_toDoCenter == null || !_toDoCenter.MarkAllAsReadOnAcknowledge)
            {
                return;
            }

            await _toDoCenter.MarkAsReadAsync(items);
        }

        private void ApplyPermissions()
        {
            if (CurrentUser == null)
            {
                return;
            }

            // 左侧导航全员可进（含系统设置）；编辑/写入仍由各页面与 Service 按角色控制；
            // 业务列表数据范围仍按现有「仅本人/本部门」逻辑，不因导航开放而放宽。
            SystemSettingsExpander.Visibility = Visibility.Visible;
            SystemSettingsExpander.IsEnabled = true;

            ExpHistoryArchive.IsEnabled = true;
            ExpYearlyArchive.IsEnabled = true;
            ExpNetworkMgr.IsEnabled = true;
            ExpFacility.IsEnabled = true;
            ExpCabinets.IsEnabled = true;

            SetNavButton(BtnUserMgr, true);
            SetNavButton(BtnDeptMgr, true);
            SetNavButton(BtnRoleMgr, true);
            SetNavButton(BtnApprovalWorkflow, true);
            SetNavButton(BtnServerPathMgr, true);
            bool canUseAdvancedData = ArchiveRegisterBusinessRules.IsSystemAdministrator(CurrentUser);
            BtnAdvancedData.Visibility = canUseAdvancedData ? Visibility.Visible : Visibility.Collapsed;
            BtnAdvancedData.IsEnabled = canUseAdvancedData;
            SetNavButton(BtnBusinessLogicSettings, true);
            SetNavButton(BtnUserPreference, true);
            SetNavButton(BtnDbOperationLog, true);

            SetNavButton(BtnToDoOverview, true);

            // 在线会话含终端与登录履历，仅系统管理员与资料管理员可见
            bool canViewUserSessions = ArchiveRegisterBusinessRules.IsSystemAdministrator(CurrentUser)
                                       || ArchiveRegisterBusinessRules.IsArchiveAdminUser(CurrentUser);
            BtnUserSessionMonitor.Visibility = canViewUserSessions ? Visibility.Visible : Visibility.Collapsed;
            BtnUserSessionMonitor.IsEnabled = canViewUserSessions;

            SetNavButton(BtnProjectInfo, true);

            SetNavButton(BtnArchiveRegisterApply, true);
            SetNavButton(BtnArchiveRegisterApprove, true);
            SetNavButton(BtnArchiveFiling, true);
            SetNavButton(BtnStockOpticalDiscDirectFiling, true);
            SetNavButton(BtnStockHardDiskDirectFiling, true);
            SetNavButton(BtnStockTextArchiveDirectFiling, true);
            SetNavButton(BtnArchiveFilingLedger, true);
            SetNavButton(BtnStockContainerOverview, true);
            SetNavButton(BtnArchiveRelocationLedger, true);
            SetNavButton(BtnArchiveCirculationLedger, true);
            SetNavButton(BtnArchiveCrossDomainTransferLedger, true);
            SetNavButton(BtnArchiveSearch, true);
            SetNavButton(BtnArchiveElectronicFilingSearch, true);
            SetNavButton(BtnArchiveSimulatedFilingSearch, true);
            SetNavButton(BtnArchiveFilingSearchPool, true);
            SetNavButton(BtnArchiveOutboundApply, true);
            SetNavButton(BtnArchiveOutboundApproval, true);
            SetNavButton(BtnArchiveReturnApply, true);
            SetNavButton(BtnArchiveReturnApproval, true);
            SetNavButton(BtnArchiveSimulatedRelocation, true);
            SetNavButton(BtnArchiveElectronicRelocation, true);
            SetNavButton(BtnArchiveSimulatedInventoryRegister, true);
            SetNavButton(BtnArchiveElectronicInventoryRegister, true);
            SetNavButton(BtnArchiveSimulatedDisposal, true);
            SetNavButton(BtnArchiveElectronicDisposal, true);

            SetNavButton(BtnNetInboundApply, true);
            SetNavButton(BtnNetInboundApprove, true);
            SetNavButton(BtnNetOutboundApply, true);
            SetNavButton(BtnNetOutboundApprove, true);
            SetNavButton(BtnNetOnNetLedger, true);
            SetNavButton(BtnNetDispose, true);

            SetNavButton(BtnHistMap, true);
            SetNavButton(BtnHistAerial, true);
            SetNavButton(BtnOtherData, true);
            SetNavButton(BtnHistMisc, true);
            SetNavButton(BtnHistBoxLedger, true);
            SetNavButton(BtnHistDisposal, true);

            SetNavButton(BtnCabRegister, true);
            SetNavButton(BtnCabSearch, true);

            SetNavButton(BtnDiskSearch, true);
            SetNavButton(BtnDiskRegister, true);
            SetNavButton(BtnDiskBorrow, true);
            SetNavButton(BtnDiskApproval, true);
            SetNavButton(BtnDiskReturnApply, true);
            SetNavButton(BtnDiskReturnApproval, true);
            SetNavButton(BtnDiskInventoryRegister, true);
            SetNavButton(BtnDiskOffWarehouse, true);
            SetNavButton(BtnDiskDispose, true);
            SetNavButton(BtnOpticalDiscOverview, true);
            SetNavButton(BtnOpticalDiscLedger, true);

            SetNavButton(BtnHelpDoc, true);
        }

        private static void SetNavButton(Button button, bool isEnabled)
        {
            button.Visibility = Visibility.Visible;
            button.IsEnabled = isEnabled;
        }

        private void BtnDeptSetting_Click(object sender, RoutedEventArgs e)
        {
            TxtPageTitle.Text = "系统设置（部门设置）";
            MainContentFrame.Navigate(new DeptSettingPage());
        }

        private void BtnRoleSetting_Click(object sender, RoutedEventArgs e)
        {
            TxtPageTitle.Text = "系统设置（角色概览）";
            MainContentFrame.Navigate(new RoleSettingPage());
        }

        private void BtnApprovalWorkflow_Click(object sender, RoutedEventArgs e)
        {
            TxtPageTitle.Text = "系统设置（审核审批）";
            MainContentFrame.Navigate(new ApprovalWorkflowSettingsPage());
        }

        private void BtnServerPathSetting_Click(object sender, RoutedEventArgs e)
        {
            TxtPageTitle.Text = "系统设置（服务器路径设置）";
            MainContentFrame.Navigate(new ServerPathSettingPage());
        }

        private void BtnUserManagement_Click(object sender, RoutedEventArgs e)
        {
            TxtPageTitle.Text = "系统设置（用户管理）";
            MainContentFrame.Navigate(new UserManagementPage());
        }

        private void BtnLogout_Click(object sender, RoutedEventArgs e)
        {
            if (ShowMessageBox("确定要注销当前用户并切换账号吗？", "提示", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            {
                StopSessionHeartbeat();
                StopUpgradeCheck();
                _toDoCenter?.StopAutoRefresh();
                ReleaseCurrentSession();

                UiThemeApplySupport.ApplyDefault();
                var loginWindow = new LoginWindow();
                Application.Current.MainWindow = loginWindow;
                loginWindow.Show();
                Close();
            }
        }

        private void BtnExit_Click(object sender, RoutedEventArgs e)
        {
            if (ShowMessageBox("确定要退出系统吗？", "提示", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            {
                StopSessionHeartbeat();
                StopUpgradeCheck();
                _toDoCenter?.StopAutoRefresh();
                ReleaseCurrentSession();
                Application.Current.Shutdown();
            }
        }

        private void BtnCabRegister_Click(object sender, RoutedEventArgs e)
        {
            TxtPageTitle.Text = "库房与介质（档案柜·档案柜登记）";
            MainContentFrame.Navigate(new CabinetLayoutPage());
        }

        private void BtnCabSearch_Click(object sender, RoutedEventArgs e)
        {
            TxtPageTitle.Text = "库房与介质（档案柜·开柜查看）";
            MainContentFrame.Navigate(new CabinetSearchPage());
        }

        private void BtnHistBoxLedger_Click(object sender, RoutedEventArgs e)
        {
            TxtPageTitle.Text = "历史存档（资料台账与资料处置·台账）";
            MainContentFrame.Navigate(new HistoryArchiveBoxLedgerPage());
        }

        private void BtnHistDisposal_Click(object sender, RoutedEventArgs e)
        {
            TxtPageTitle.Text = "历史存档（资料台账与资料处置·处置）";
            MainContentFrame.Navigate(new HistoryArchiveDisposalPage());
        }

        private void BtnTopoMap_Click(object sender, RoutedEventArgs e)
        {
            TxtPageTitle.Text = "历史存档（地形图图件）";
            MainContentFrame.Navigate(new TopoMapPage());
        }

        private void BtnOtherMap_Click(object sender, RoutedEventArgs e)
        {
            TxtPageTitle.Text = "历史存档（其他资料）";
            MainContentFrame.Navigate(new OtherMapPage());
        }

        private void BtnHistMisc_Click(object sender, RoutedEventArgs e)
        {
            TxtPageTitle.Text = "历史存档（杂项资料）";
            MainContentFrame.Navigate(new HistoryMiscMaterialPage());
        }

        private void BtnAerialPhoto_Click(object sender, RoutedEventArgs e)
        {
            TxtPageTitle.Text = "历史存档（航摄胶片、像片）";
            MainContentFrame.Navigate(new AerialPhotoPage());
        }

        private void BtnProjectSetting_Click(object sender, RoutedEventArgs e)
        {
            TxtPageTitle.Text = "年度资料（项目信息）";
            MainContentFrame.Navigate(new ProjectSettingPage());
        }

        private void BtnArchiveRegisterApply_Click(object sender, RoutedEventArgs e)
        {
            NavigateToArchiveRegisterPage(null, ArchiveRegisterWorkspaceMode.Application);
        }

        private void BtnArchiveRegisterApprove_Click(object sender, RoutedEventArgs e)
        {
            NavigateToArchiveRegisterPage(null, ArchiveRegisterWorkspaceMode.Approval);
        }

        private void BtnAdvancedData_Click(object sender, RoutedEventArgs e)
        {
            if (!ArchiveRegisterBusinessRules.IsSystemAdministrator(CurrentUser))
            {
                ShowMessageBox("仅系统管理员可使用高级数据管理。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            TxtPageTitle.Text = "高级数据管理";
            MainContentFrame.Navigate(new AdvancedDataPage());
        }

        private void BtnArchiveFilingLedger_Click(object sender, RoutedEventArgs e)
        {
            TxtPageTitle.Text = "年度资料（建档与立档·立档台账）";
            MainContentFrame.Navigate(new ArchiveFilingLedgerPage());
        }

        private void BtnStockContainerOverview_Click(object sender, RoutedEventArgs e)
        {
            TxtPageTitle.Text = "库房与介质（库管资料总览）";
            MainContentFrame.Navigate(new StockContainerOverviewPage());
        }

        public void NavigateToArchiveFilingLedger(int filingFactId)
        {
            ArchiveFilingLedgerNavigationState.PendingFilingFactId = filingFactId;
            TxtPageTitle.Text = "年度资料（建档与立档·立档台账）";
            MainContentFrame.Navigate(new ArchiveFilingLedgerPage());
        }

        private void BtnArchiveRelocationLedger_Click(object sender, RoutedEventArgs e)
        {
            TxtPageTitle.Text = "年度资料（迁档·迁档台账）";
            MainContentFrame.Navigate(new ArchiveRelocationLedgerPage());
        }

        private void BtnArchiveCirculationLedger_Click(object sender, RoutedEventArgs e)
        {
            TxtPageTitle.Text = "年度资料（实物流转·流转台账）";
            MainContentFrame.Navigate(new ArchiveCirculationLedgerPage());
        }

        private void BtnArchiveCrossDomainTransferLedger_Click(object sender, RoutedEventArgs e)
        {
            TxtPageTitle.Text = "年度资料（出入网·跨域流转台账）";
            MainContentFrame.Navigate(new ArchiveCrossDomainTransferLedgerPage());
        }

        private void BtnArchiveSimulatedInventoryRegister_Click(object sender, RoutedEventArgs e)
        {
            NavigateToArchiveInventoryRegisterPage(ArchiveInventoryRegisterDomainValues.MediaKindSimulated);
        }

        private void BtnArchiveElectronicInventoryRegister_Click(object sender, RoutedEventArgs e)
        {
            NavigateToArchiveInventoryRegisterPage(ArchiveInventoryRegisterDomainValues.MediaKindElectronic);
        }

        private void NavigateToArchiveInventoryRegisterPage(string mediaKind)
        {
            bool isElectronic = string.Equals(
                mediaKind,
                ArchiveInventoryRegisterDomainValues.MediaKindElectronic,
                StringComparison.Ordinal);
            TxtPageTitle.Text = isElectronic
                ? "年度资料（盘库与离库·电子资料盘库）"
                : "年度资料（盘库与离库·模拟资料盘库）";
            MainContentFrame.Navigate(new ArchiveInventoryRegisterPage(mediaKind));
        }

        private Button? ResolveArchiveInventoryRegisterNavButton(ArchiveInventoryRegisterPage page)
        {
            return string.Equals(
                    page.MediaKind,
                    ArchiveInventoryRegisterDomainValues.MediaKindElectronic,
                    StringComparison.Ordinal)
                ? BtnArchiveElectronicInventoryRegister
                : BtnArchiveSimulatedInventoryRegister;
        }

        private void BtnArchiveFiling_Click(object sender, RoutedEventArgs e)
        {
            TxtPageTitle.Text = "年度资料（建档与立档·资料立档）";

            try
            {
                MainContentFrame.Navigate(new ArchiveFilingPage());
            }
            catch (Exception ex)
            {
                ShowMessageBox(
                    "无法打开资料立档页面：\n\n" + ex.Message,
                    "错误",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }

        private void BtnStockOpticalDiscDirectFiling_Click(object sender, RoutedEventArgs e)
        {
            TxtPageTitle.Text = "年度资料（建档与立档·存量光盘直办）";

            try
            {
                MainContentFrame.Navigate(new StockOpticalDiscDirectFilingPage());
            }
            catch (Exception ex)
            {
                ShowMessageBox(
                    "无法打开存量光盘资料直办立档页面：\n\n" + ex.Message,
                    "错误",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }

        private void BtnStockHardDiskDirectFiling_Click(object sender, RoutedEventArgs e)
        {
            TxtPageTitle.Text = "年度资料（建档与立档·存量硬盘直办）";

            try
            {
                MainContentFrame.Navigate(new StockHardDiskDirectFilingPage());
            }
            catch (Exception ex)
            {
                ShowMessageBox(
                    "无法打开存量硬盘资料直办立档页面：\n\n" + ex.Message,
                    "错误",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }

        private void BtnStockTextArchiveDirectFiling_Click(object sender, RoutedEventArgs e)
        {
            TxtPageTitle.Text = "年度资料（建档与立档·存量文本直办）";

            try
            {
                MainContentFrame.Navigate(new StockTextArchiveDirectFilingPage());
            }
            catch (Exception ex)
            {
                ShowMessageBox(
                    "无法打开存档文本资料直办立档页面：\n\n" + ex.Message,
                    "错误",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }

        private void BtnArchiveSearch_Click(object sender, RoutedEventArgs e)
        {
            TxtPageTitle.Text = "年度资料（检索·资料检索(综合模式)）";
            MainContentFrame.Navigate(new ArchiveSearchPage());
        }

        private void BtnArchiveElectronicFilingSearch_Click(object sender, RoutedEventArgs e)
        {
            TxtPageTitle.Text = "年度资料（检索·电子介质资料检索）";
            MainContentFrame.Navigate(new ArchiveFilingSearchPage(ArchiveRegisterDomainValues.MediaKindElectronic));
        }

        private void BtnArchiveSimulatedFilingSearch_Click(object sender, RoutedEventArgs e)
        {
            TxtPageTitle.Text = "年度资料（检索·模拟介质资料检索）";
            MainContentFrame.Navigate(new ArchiveFilingSearchPage(ArchiveRegisterDomainValues.MediaKindSimulated));
        }

        public void NavigateToArchiveFilingSearchPoolPage(string mediaKind)
        {
            TxtPageTitle.Text = string.Equals(mediaKind, ArchiveRegisterDomainValues.MediaKindElectronic, StringComparison.Ordinal)
                ? "年度资料（检索·电子介质检索池）"
                : "年度资料（检索·模拟介质检索池）";
            MainContentFrame.Navigate(new ArchiveFilingSearchPoolPage(mediaKind));
        }

        private void BtnArchiveFilingSearchPool_Click(object sender, RoutedEventArgs e)
        {
            NavigateToArchiveFilingSearchPoolPage(ArchiveRegisterDomainValues.MediaKindSimulated);
        }

        public void NavigateToArchiveOutboundApplyPage(int? recordId = null)
        {
            TxtPageTitle.Text = "年度资料（实物流转·借出申请）";
            MainContentFrame.Navigate(new ArchiveOutboundWorkbenchPage(
                ArchiveOutboundWorkspaceMode.Application,
                recordId.GetValueOrDefault()));
        }

        private void BtnArchiveOutboundApply_Click(object sender, RoutedEventArgs e)
        {
            NavigateToArchiveOutboundApplyPage();
        }

        private void BtnArchiveOutboundApproval_Click(object sender, RoutedEventArgs e)
        {
            TxtPageTitle.Text = "年度资料（实物流转·借出办理）";
            MainContentFrame.Navigate(new ArchiveOutboundWorkbenchPage(ArchiveOutboundWorkspaceMode.Approval));
        }

        private void BtnArchiveReturnApply_Click(object sender, RoutedEventArgs e)
        {
            NavigateToArchiveReturnPage(ArchiveReturnWorkspaceMode.Application);
        }

        private void BtnArchiveReturnApproval_Click(object sender, RoutedEventArgs e)
        {
            NavigateToArchiveReturnPage(ArchiveReturnWorkspaceMode.Approval);
        }

        private void NavigateToArchiveReturnPage(ArchiveReturnWorkspaceMode mode)
        {
            // 旧 Handover 入口统一并入归还办理。
            if (mode == ArchiveReturnWorkspaceMode.Handover)
            {
                mode = ArchiveReturnWorkspaceMode.Approval;
            }

            TxtPageTitle.Text = mode == ArchiveReturnWorkspaceMode.Application
                ? "年度资料（实物流转·归还申请）"
                : "年度资料（实物流转·归还办理）";
            MainContentFrame.Navigate(new ArchiveReturnWorkbenchPage(mode));
        }

        private void BtnArchiveSimulatedRelocation_Click(object sender, RoutedEventArgs e)
        {
            TxtPageTitle.Text = "年度资料（迁档·模拟介质资料迁档）";
            MainContentFrame.Navigate(new ArchiveSimulatedRelocationPage());
        }

        private void BtnArchiveElectronicRelocation_Click(object sender, RoutedEventArgs e)
        {
            TxtPageTitle.Text = "年度资料（迁档·电子介质资料迁档）";
            MainContentFrame.Navigate(new ArchiveElectronicRelocationPage());
        }

        private void BtnArchiveSimulatedDisposal_Click(object sender, RoutedEventArgs e)
        {
            NavigateToArchiveDisposalPage(ArchiveRegisterDomainValues.MediaKindSimulated);
        }

        private void BtnArchiveElectronicDisposal_Click(object sender, RoutedEventArgs e)
        {
            NavigateToArchiveDisposalPage(ArchiveRegisterDomainValues.MediaKindElectronic);
        }

        private void NavigateToArchiveDisposalPage(string mediaKind)
        {
            bool isElectronic = string.Equals(
                mediaKind,
                ArchiveRegisterDomainValues.MediaKindElectronic,
                StringComparison.Ordinal);
            TxtPageTitle.Text = isElectronic
                ? "年度资料（盘库与离库·电子资料离库处置）"
                : "年度资料（盘库与离库·模拟资料离库处置）";
            MainContentFrame.Navigate(new ArchiveDisposalPage(mediaKind));
        }

        private Button? ResolveArchiveDisposalNavButton(ArchiveDisposalPage page)
        {
            return string.Equals(
                page.MediaKind,
                ArchiveRegisterDomainValues.MediaKindElectronic,
                StringComparison.Ordinal)
                ? BtnArchiveElectronicDisposal
                : BtnArchiveSimulatedDisposal;
        }

        public void NavigateToNetworkInboundApplyPage(int recordId = 0)
        {
            TxtPageTitle.Text = "年度资料（出入网·入网申请）";
            MainContentFrame.Navigate(new NetworkInboundApplicationPage(recordId));
        }

        private void BtnNetInboundApply_Click(object sender, RoutedEventArgs e)
        {
            NavigateToNetworkInboundApplyPage();
        }

        private void BtnNetInboundApprove_Click(object sender, RoutedEventArgs e)
        {
            TxtPageTitle.Text = "年度资料（出入网·入网办理）";
            MainContentFrame.Navigate(new NetworkInboundApprovalPage());
        }

        private void BtnNetOutboundApply_Click(object sender, RoutedEventArgs e)
        {
            TxtPageTitle.Text = "年度资料（出入网·出网申请）";
            MainContentFrame.Navigate(new NetworkOutboundApplicationPage());
        }

        private void BtnNetOutboundApprove_Click(object sender, RoutedEventArgs e)
        {
            TxtPageTitle.Text = "年度资料（出入网·出网办理）";
            MainContentFrame.Navigate(new NetworkOutboundApprovalPage());
        }

        private void BtnNetOnNetLedger_Click(object sender, RoutedEventArgs e)
        {
            TxtPageTitle.Text = "年度资料（出入网·在网数据台账）";
            MainContentFrame.Navigate(new NetworkOnNetAssetLedgerPage());
        }

        private void BtnNetDispose_Click(object sender, RoutedEventArgs e)
        {
            TxtPageTitle.Text = "年度资料（出入网·在网数据处置）";
            MainContentFrame.Navigate(new NetworkOnNetDisposalPage());
        }

        private void BtnDiskLedger_Click(object sender, RoutedEventArgs e)
        {
            TxtPageTitle.Text = "库房与介质（硬盘·初始登记）";
            MainContentFrame.Navigate(new HardDiskMediumLedgerPage());
        }

        private void BtnOpticalDiscLedger_Click(object sender, RoutedEventArgs e)
        {
            NavigateToOpticalDiscLedgerPage();
        }

        private void BtnOpticalDiscOverview_Click(object sender, RoutedEventArgs e)
        {
            TxtPageTitle.Text = "库房与介质（光盘·概览）";
            MainContentFrame.Navigate(new OpticalDiscMediaPage());
        }

        private void NavigateToOpticalDiscLedgerPage(
            string? initialStatus = null,
            OpticalDiscLedgerQuickFilter quickFilter = OpticalDiscLedgerQuickFilter.None,
            bool recentTransactionsOnly = false)
        {
            TxtPageTitle.Text = recentTransactionsOnly
                ? "库房与介质（光盘·光盘台账·近90天）"
                : "库房与介质（光盘·光盘台账）";
            MainContentFrame.Navigate(new OpticalDiscMediumLedgerPage(initialStatus, quickFilter, recentTransactionsOnly));
        }

        /// <summary>
        /// 光盘概览 KPI 卡片下钻到光盘台账（可带初始筛选）。
        /// </summary>
        public void NavigateFromOpticalDiscOverviewKpi(OpticalDiscOverviewKpiKind kind)
        {
            switch (kind)
            {
                case OpticalDiscOverviewKpiKind.TotalMedia:
                    NavigateToOpticalDiscLedgerPage();
                    break;
                case OpticalDiscOverviewKpiKind.InStock:
                    NavigateToOpticalDiscLedgerPage(OpticalDiscMedium.StatusInStock);
                    break;
                case OpticalDiscOverviewKpiKind.OutTemporary:
                    NavigateToOpticalDiscLedgerPage(OpticalDiscMedium.StatusOut);
                    break;
                case OpticalDiscOverviewKpiKind.DamagedInStock:
                    NavigateToOpticalDiscLedgerPage(OpticalDiscMedium.StatusDamaged);
                    break;
                case OpticalDiscOverviewKpiKind.LostInStock:
                    NavigateToOpticalDiscLedgerPage(OpticalDiscMedium.StatusLost);
                    break;
                case OpticalDiscOverviewKpiKind.ScrapInStock:
                    NavigateToOpticalDiscLedgerPage(OpticalDiscMedium.StatusScrap);
                    break;
                case OpticalDiscOverviewKpiKind.Destroyed:
                    NavigateToOpticalDiscLedgerPage(OpticalDiscMedium.StatusDestroyed);
                    break;
                case OpticalDiscOverviewKpiKind.NeedReturn:
                    NavigateToOpticalDiscLedgerPage(quickFilter: OpticalDiscLedgerQuickFilter.NeedReturn);
                    break;
                case OpticalDiscOverviewKpiKind.MissingLocation:
                    NavigateToOpticalDiscLedgerPage(quickFilter: OpticalDiscLedgerQuickFilter.MissingLocation);
                    break;
                case OpticalDiscOverviewKpiKind.RecentTransactions:
                    NavigateToOpticalDiscLedgerPage(recentTransactionsOnly: true);
                    break;
                case OpticalDiscOverviewKpiKind.OutboundWithoutKeeper:
                    NavigateToOpticalDiscLedgerPage(quickFilter: OpticalDiscLedgerQuickFilter.OutboundWithoutKeeper);
                    break;
                default:
                    NavigateToOpticalDiscLedgerPage();
                    break;
            }
        }

        private void BtnDiskApplication_Click(object sender, RoutedEventArgs e)
        {
            TxtPageTitle.Text = "库房与介质（硬盘·出库申请）";
            MainContentFrame.Navigate(new HardDiskMediaOutboundWorkbenchPage());
        }

        private void BtnDiskOutboundApplication_Click(object sender, RoutedEventArgs e)
        {
            TxtPageTitle.Text = "库房与介质（硬盘·出库申请）";
            MainContentFrame.Navigate(new HardDiskMediaOutboundWorkbenchPage());
        }

        private void BtnDiskApproval_Click(object sender, RoutedEventArgs e)
        {
            NavigateToHardDiskApprovalPage();
        }

        private void BtnDiskReturnApply_Click(object sender, RoutedEventArgs e)
        {
            NavigateToHardDiskReturnPage(HardDiskReturnWorkspaceMode.Application);
        }

        private void BtnDiskReturnApproval_Click(object sender, RoutedEventArgs e)
        {
            NavigateToHardDiskReturnPage(HardDiskReturnWorkspaceMode.Approval);
        }

        private void BtnDiskInventoryRegister_Click(object sender, RoutedEventArgs e)
        {
            TxtPageTitle.Text = "库房与介质（硬盘·盘库登记）";
            MainContentFrame.Navigate(new HardDiskInventoryRegisterPage());
        }

        private void BtnDiskOffWarehouse_Click(object sender, RoutedEventArgs e)
        {
            TxtPageTitle.Text = "库房与介质（硬盘·离库处置）";
            MainContentFrame.Navigate(new HardDiskDisposalPage());
        }

        private void NavigateToHardDiskReturnPage(HardDiskReturnWorkspaceMode mode)
        {
            NavigateToHardDiskReturnPage(mode, overdueOnly: false, matchAllYears: false);
        }

        private void NavigateToHardDiskReturnPage(
            HardDiskReturnWorkspaceMode mode,
            bool overdueOnly,
            bool matchAllYears)
        {
            TxtPageTitle.Text = mode == HardDiskReturnWorkspaceMode.Approval
                ? "库房与介质（硬盘·归还办理）"
                : overdueOnly
                    ? "库房与介质（硬盘·归还申请·逾期）"
                    : "库房与介质（硬盘·归还申请）";
            MainContentFrame.Navigate(new HardDiskMediaReturnRegistrationPage(mode, overdueOnly, matchAllYears));
        }

        private void BtnDiskTransaction_Click(object sender, RoutedEventArgs e)
        {
            NavigateToHardDiskTransactionPage();
        }

        private void BtnDiskImportExport_Click(object sender, RoutedEventArgs e)
        {
            NavigateToHardDiskMedia(HardDiskMediaWorkbenchSection.Overview, "库房与介质（硬盘·概览）");
        }

        private void BtnUserPreference_Click(object sender, RoutedEventArgs e)
        {
            TxtPageTitle.Text = "系统设置（个人设置）";
            MainContentFrame.Navigate(new UserPreferencePage());
        }

        private void BtnBusinessLogicSettings_Click(object sender, RoutedEventArgs e)
        {
            TxtPageTitle.Text = "系统设置（逾期设置）";
            MainContentFrame.Navigate(new BusinessLogicSettingsPage());
        }

        private void BtnDbOperationLog_Click(object sender, RoutedEventArgs e)
        {
            TxtPageTitle.Text = "系统设置（数据库操作日志）";
            MainContentFrame.Navigate(new DbOperationLogPage());
        }

        private void BtnUserSessionMonitor_Click(object sender, RoutedEventArgs e)
        {
            TxtPageTitle.Text = "系统设置（在线用户与登录记录）";
            MainContentFrame.Navigate(new UserSessionMonitorPage());
        }

        private void BtnToDoOverview_Click(object sender, RoutedEventArgs e)
        {
            TxtPageTitle.Text = "系统设置（待办事项总览）";
            MainContentFrame.Navigate(new ToDoOverviewPage());
        }

        private void BtnHelpDoc_Click(object sender, RoutedEventArgs e)
        {
            TxtPageTitle.Text = "帮助（操作手册）";
            MainContentFrame.Navigate(new HelpPage());
        }

        private void NavigateToHardDiskMedia(HardDiskMediaWorkbenchSection section, string title)
        {
            TxtPageTitle.Text = title;
            MainContentFrame.Navigate(new HardDiskMediaPage(section));
        }

        private void NavigateToHardDiskApprovalPage()
        {
            NavigateToHardDiskApprovalPage(null, null, null, false);
        }

        private void NavigateToHardDiskApprovalPage(int applicationId)
        {
            NavigateToHardDiskApprovalPage(applicationId, null, null, false);
        }

        private void NavigateToHardDiskApprovalPage(
            int? applicationId,
            string? initialStatusLabel,
            bool? signedAttachmentUploadedFilter,
            bool matchAllYears)
        {
            TxtPageTitle.Text = "库房与介质（硬盘·出库办理）";
            MainContentFrame.Navigate(new HardDiskMediaOutboundWorkbenchPage(
                HardDiskOutboundWorkspaceMode.Approval,
                applicationId,
                initialStatusLabel,
                signedAttachmentUploadedFilter,
                matchAllYears));
        }

        private void NavigateToHardDiskTransactionPage(
            string? initialStatus = null,
            string? initialLockFilter = null,
            HardDiskLedgerQuickFilter quickFilter = HardDiskLedgerQuickFilter.None)
        {
            TxtPageTitle.Text = "库房与介质（硬盘·硬盘台账）";
            MainContentFrame.Navigate(new HardDiskMediaTransactionPage(initialStatus, initialLockFilter, quickFilter));
        }

        /// <summary>
        /// 硬盘概览 KPI 卡片下钻到对应业务列表（可带初始筛选）。
        /// </summary>
        public void NavigateFromHardDiskOverviewKpi(HardDiskOverviewKpiKind kind)
        {
            switch (kind)
            {
                case HardDiskOverviewKpiKind.TotalMedia:
                    NavigateToHardDiskTransactionPage();
                    break;
                case HardDiskOverviewKpiKind.BlankInStock:
                    NavigateToHardDiskTransactionPage(HardDiskMedium.StatusInStockBlank);
                    break;
                case HardDiskOverviewKpiKind.DataInStock:
                    NavigateToHardDiskTransactionPage(HardDiskMedium.StatusInStockData);
                    break;
                case HardDiskOverviewKpiKind.Borrowed:
                    NavigateToHardDiskTransactionPage(quickFilter: HardDiskLedgerQuickFilter.BorrowedTempOrLong);
                    break;
                case HardDiskOverviewKpiKind.DamagedInStock:
                    NavigateToHardDiskTransactionPage(HardDiskMedium.StatusInStockDamaged);
                    break;
                case HardDiskOverviewKpiKind.InStockLost:
                    NavigateToHardDiskTransactionPage(HardDiskMedium.StatusInStockLost);
                    break;
                case HardDiskOverviewKpiKind.InStockScrap:
                    NavigateToHardDiskTransactionPage(HardDiskMedium.StatusInStockScrap);
                    break;
                case HardDiskOverviewKpiKind.OutLost:
                    NavigateToHardDiskTransactionPage(HardDiskMedium.StatusOutLost);
                    break;
                case HardDiskOverviewKpiKind.PermanentTransfer:
                    NavigateToHardDiskTransactionPage(HardDiskMedium.StatusOutPermanent);
                    break;
                case HardDiskOverviewKpiKind.DisposedMedia:
                    NavigateToHardDiskTransactionPage(HardDiskMedium.StatusDisposed);
                    break;
                case HardDiskOverviewKpiKind.SubmittedApproval:
                    NavigateToHardDiskApprovalPage(null, ApplicationWorkflowStatus.TextSubmitted, null, matchAllYears: true);
                    break;
                case HardDiskOverviewKpiKind.PendingHandover:
                    NavigateToHardDiskApprovalPage(null, ApplicationWorkflowStatus.TextApproved, null, matchAllYears: true);
                    break;
                case HardDiskOverviewKpiKind.PendingSignedUpload:
                    NavigateToHardDiskApprovalPage(
                        null,
                        ApplicationWorkflowStatus.TextSignedUploaded,
                        signedAttachmentUploadedFilter: false,
                        matchAllYears: true);
                    break;
                case HardDiskOverviewKpiKind.PendingComplete:
                    NavigateToHardDiskApprovalPage(
                        null,
                        ApplicationWorkflowStatus.TextSignedUploaded,
                        signedAttachmentUploadedFilter: true,
                        matchAllYears: true);
                    break;
                case HardDiskOverviewKpiKind.OverdueNeedReturn:
                    NavigateToHardDiskReturnPage(
                        HardDiskReturnWorkspaceMode.Application,
                        overdueOnly: true,
                        matchAllYears: true);
                    break;
                case HardDiskOverviewKpiKind.Locked:
                    NavigateToHardDiskTransactionPage(initialLockFilter: HardDiskRegisterLockFilterSupport.Any);
                    break;
                case HardDiskOverviewKpiKind.PendingDisposal:
                    TxtPageTitle.Text = "库房与介质（硬盘·离库处置）";
                    MainContentFrame.Navigate(new HardDiskDisposalPage(pendingInProgress: true, matchAllYears: true));
                    break;
                case HardDiskOverviewKpiKind.DraftInventory:
                    TxtPageTitle.Text = "库房与介质（硬盘·盘库登记）";
                    MainContentFrame.Navigate(new HardDiskInventoryRegisterPage(
                        ApplicationWorkflowStatus.TextDraft,
                        matchAllYears: true));
                    break;
                case HardDiskOverviewKpiKind.NeedReturn:
                    NavigateToHardDiskTransactionPage(quickFilter: HardDiskLedgerQuickFilter.NeedReturn);
                    break;
                case HardDiskOverviewKpiKind.MissingLocation:
                    NavigateToHardDiskTransactionPage(quickFilter: HardDiskLedgerQuickFilter.MissingLocationInStock);
                    break;
                case HardDiskOverviewKpiKind.MissingLedger:
                    NavigateToHardDiskTransactionPage(quickFilter: HardDiskLedgerQuickFilter.MissingLedger);
                    break;
                case HardDiskOverviewKpiKind.OutboundWithoutKeeper:
                    NavigateToHardDiskTransactionPage(quickFilter: HardDiskLedgerQuickFilter.OutboundWithoutKeeper);
                    break;
                default:
                    NavigateToHardDiskTransactionPage();
                    break;
            }
        }

        private void UpdateMenuVisibility()
        {
            if (BtnAdvancedData == null)
            {
                return;
            }

            bool canUseAdvancedData = ArchiveRegisterBusinessRules.IsSystemAdministrator(CurrentUser);
            BtnAdvancedData.Visibility = canUseAdvancedData ? Visibility.Visible : Visibility.Collapsed;
            BtnAdvancedData.IsEnabled = canUseAdvancedData;
        }
    }
}