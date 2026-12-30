using System;
using System.Collections.Generic;
using System.Data;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using DocMgr.Infrastructure;
using DocMgr.Infrastructure.Schema;
using DocMgr.Services.Interfaces;
using Microsoft.Extensions.DependencyInjection;
using DocMgr.Services.YearlyArchive;
using DocMgr.ViewModels.Base;
using DocMgr.Models;
using DocMgr.ViewModels.Shared;

namespace DocMgr.ViewModels.SystemSettings
{
    public class AdvancedDataPageViewModel : ViewModelBase
    {
        private readonly IAdvancedDataService _dataService;
        private readonly ISchemaDictionaryMaintenanceService _schemaDictionaryMaintenance;
        private readonly IDatabaseBackupService _databaseBackupService;
        private readonly ISqlServerLanSetupService _sqlServerLanSetupService;
        private readonly IUserContextService _userContext;
        private readonly IUserService _userService;
        private readonly IDialogService _dialogService;
        private readonly IAppReleaseService _appReleaseService;
        private readonly PageDbOperationQueue _pageDb = new();

        /// <summary>是否系统管理员（唯一可执行改库/备份/还原/删除当前库/SQL Server 设置/字典维护的角色）。</summary>
        public bool IsSystemAdministrator { get; }

        /// <summary>备份 / 还原 / 删除当前库 / SQL Server 设置 / 删行 / 清空 / 字典：仅系统管理员可执行（界面仍对全员显示）。</summary>
        public bool CanExecuteMaintenance => IsSystemAdministrator;

        /// <summary>启用 TCP/IP 与防火墙只能在库服务器本机执行。</summary>
        public bool CanConfigureLocalSqlServer => IsSystemAdministrator && _sqlServerLanSetupService.IsLocalServer;

        /// <summary>顶栏权限说明（随角色变化）。</summary>
        public string RolePermissionHintText => IsSystemAdministrator
            ? "当前角色：系统管理员。可浏览全部数据表，并可执行备份、还原、删除当前库、上传安装包、SQL Server 局域网设置、字典维护、删行与清空。"
            : "当前角色：非系统管理员。可浏览全部数据表并导出；备份、还原、删除当前库、上传安装包、SQL Server 局域网设置、字典维护、删行与清空按钮可见但不可执行（仅系统管理员）。";

        private List<TableBrowseEntryDto> _tables = new();
        private TableBrowseEntryDto? _selectedTable;
        private DataView? _recordsView;
        private List<TableFieldStructureDto> _tableFields = new();
        private TableFieldStructureDto? _selectedField;
        private object? _selectedRecord;
        private string _statusText = "请选择数据表";
        private string _tablePolicyText = "浏览模式：可查看全部表；维护操作受白名单控制";
        private TableBrowseInfoDto? _tableBrowseInfo;
        private string _fieldDisplayName = string.Empty;
        private bool _isBusy;
        private bool _isDisposed;
        private string _dictionaryPathText = string.Empty;
        private string _dictionaryStatusText = "可在 UI 中维护字段显示名，并与 SchemaDictionary.yaml 双向同步";
        private string _sqlServerSetupStatusText = "尚未执行。";
        private string _publishedReleaseText = "正在读取已发布的安装包…";
        private int _currentPage = 1;
        private int _pageSize = DefaultPageSize;
        private int _totalCount;
        private string _goToPageText = "1";

        private const int DefaultPageSize = 100;
        private const int ExportRowLimitPromptThreshold = 1000;

        public AdvancedDataPageViewModel(
            IAdvancedDataService dataService,
            ISchemaDictionaryMaintenanceService schemaDictionaryMaintenance,
            IDatabaseBackupService databaseBackupService,
            ISqlServerLanSetupService sqlServerLanSetupService,
            IUserContextService userContext,
            IUserService userService,
            IDialogService dialogService,
            IAppReleaseService appReleaseService)
        {
            _dataService = dataService;
            _schemaDictionaryMaintenance = schemaDictionaryMaintenance;
            _databaseBackupService = databaseBackupService;
            _sqlServerLanSetupService = sqlServerLanSetupService;
            _userContext = userContext;
            _userService = userService;
            _dialogService = dialogService;
            _appReleaseService = appReleaseService;
            IsSystemAdministrator = ArchiveRegisterBusinessRules.IsSystemAdministrator(_userContext.CurrentUser);

            RefreshCommand = new RelayCommand(async _ => await _pageDb.RunAsync(RefreshGridAsync), _ => !IsBusy);
            DeleteSelectedCommand = new RelayCommand(async _ => await _pageDb.RunAsync(DeleteSelectedAsync), _ => !IsBusy && CanExecuteMaintenance && CanDeleteSelected());
            ClearTableCommand = new RelayCommand(async _ => await _pageDb.RunAsync(ClearTableAsync), _ => !IsBusy && CanExecuteMaintenance && CanClearTable());
            SaveFieldDisplayNameCommand = new RelayCommand(async _ => await _pageDb.RunAsync(SaveFieldDisplayNameAsync), _ => !IsBusy && CanExecuteMaintenance && CanSaveFieldDisplayName());
            SyncModelToDictionaryCommand = new RelayCommand(async _ => await _pageDb.RunAsync(SyncModelToDictionaryAsync), _ => !IsBusy && CanExecuteMaintenance);
            ExportDisplayNamesToDictionaryCommand = new RelayCommand(async _ => await _pageDb.RunAsync(ExportDisplayNamesToDictionaryAsync), _ => !IsBusy && CanExecuteMaintenance);
            ApplyDictionaryToDatabaseCommand = new RelayCommand(async _ => await _pageDb.RunAsync(ApplyDictionaryToDatabaseAsync), _ => !IsBusy && CanExecuteMaintenance);
            ExportToExcelCommand = new RelayCommand(async _ => await _pageDb.RunAsync(ExportToExcelAsync), _ => !IsBusy && CanExecuteMaintenance && HasSelectedTable);
            BackupDatabaseCommand = new RelayCommand(async _ => await _pageDb.RunAsync(BackupDatabaseAsync), _ => !IsBusy && CanExecuteMaintenance);
            RestoreDatabaseCommand = new RelayCommand(async _ => await _pageDb.RunAsync(RestoreDatabaseAsync), _ => !IsBusy && CanExecuteMaintenance);
            DropDatabaseCommand = new RelayCommand(async _ => await _pageDb.RunAsync(DropDatabaseAsync), _ => !IsBusy && CanExecuteMaintenance);
            UploadReleasePackageCommand = new RelayCommand(async _ => await _pageDb.RunAsync(UploadReleasePackageAsync), _ => !IsBusy && CanExecuteMaintenance);
            EnableSqlTcpCommand = new RelayCommand(async _ => await _pageDb.RunAsync(EnableSqlTcpAsync), _ => !IsBusy && CanConfigureLocalSqlServer);
            AllowSqlFirewallCommand = new RelayCommand(async _ => await _pageDb.RunAsync(AllowSqlFirewallAsync), _ => !IsBusy && CanConfigureLocalSqlServer);
            CreateDocMgrAppLoginCommand = new RelayCommand(async _ => await _pageDb.RunAsync(CreateDocMgrAppLoginAsync), _ => !IsBusy && CanExecuteMaintenance);
            FirstPageCommand = new RelayCommand(async _ => await _pageDb.RunAsync(() => GoToPageAsync(1)), _ => !IsBusy && CanGoPrevious);
            PreviousPageCommand = new RelayCommand(async _ => await _pageDb.RunAsync(() => GoToPageAsync(CurrentPage - 1)), _ => !IsBusy && CanGoPrevious);
            NextPageCommand = new RelayCommand(async _ => await _pageDb.RunAsync(() => GoToPageAsync(CurrentPage + 1)), _ => !IsBusy && CanGoNext);
            LastPageCommand = new RelayCommand(async _ => await _pageDb.RunAsync(() => GoToPageAsync(TotalPages)), _ => !IsBusy && CanGoNext);
            GoToPageCommand = new RelayCommand(async _ => await _pageDb.RunAsync(GoToPageFromInputAsync), _ => !IsBusy && HasSelectedTable);

            PageSizeOptions = new List<int> { 50, 100, 200, 500 };

            DictionaryPathText = _schemaDictionaryMaintenance.GetActiveDictionaryPath();
            LoadTables();
            _ = LoadPublishedReleaseAsync();
        }

        public bool IsBusy
        {
            get => _isBusy;
            private set
            {
                if (SetProperty(ref _isBusy, value))
                {
                    RaiseCommandStateChanged();
                }
            }
        }

        public List<TableBrowseEntryDto> Tables
        {
            get => _tables;
            set => SetProperty(ref _tables, value);
        }

        public TableBrowseEntryDto? SelectedTable
        {
            get => _selectedTable;
            set
            {
                if (SetProperty(ref _selectedTable, value))
                {
                    SelectedRecord = null;
                    CurrentPage = 1;
                    TotalCount = 0;
                    OnPropertyChanged(nameof(HasSelectedTable));
                    NotifyPaginationChanged();
                    RaiseCommandStateChanged();
                    _pageDb.RunInBackground(OnSelectedTableChangedAsync);
                }
            }
        }

        public DataView? RecordsView
        {
            get => _recordsView;
            set => SetProperty(ref _recordsView, value);
        }

        public List<TableFieldStructureDto> TableFields
        {
            get => _tableFields;
            set => SetProperty(ref _tableFields, value);
        }

        public TableFieldStructureDto? SelectedField
        {
            get => _selectedField;
            set
            {
                if (SetProperty(ref _selectedField, value))
                {
                    _pageDb.RunInBackground(OnSelectedFieldChangedAsync);
                    RaiseCommandStateChanged();
                }
            }
        }

        public object? SelectedRecord
        {
            get => _selectedRecord;
            set
            {
                if (SetProperty(ref _selectedRecord, value))
                {
                    RaiseCommandStateChanged();
                }
            }
        }

        public string StatusText
        {
            get => _statusText;
            set => SetProperty(ref _statusText, value);
        }

        public string TablePolicyText
        {
            get => _tablePolicyText;
            set => SetProperty(ref _tablePolicyText, value);
        }

        public TableBrowseInfoDto? TableBrowseInfo
        {
            get => _tableBrowseInfo;
            set
            {
                if (SetProperty(ref _tableBrowseInfo, value))
                {
                    OnPropertyChanged(nameof(HasTableBrowseInfo));
                }
            }
        }

        public bool HasTableBrowseInfo => TableBrowseInfo != null;

        public string FieldDisplayName
        {
            get => _fieldDisplayName;
            set
            {
                if (SetProperty(ref _fieldDisplayName, value))
                {
                    RaiseCommandStateChanged();
                }
            }
        }

        public string DictionaryPathText
        {
            get => _dictionaryPathText;
            set => SetProperty(ref _dictionaryPathText, value);
        }

        public string DictionaryStatusText
        {
            get => _dictionaryStatusText;
            set => SetProperty(ref _dictionaryStatusText, value);
        }

        /// <summary>当前 SQL Server 目标，便于确认备份/还原对象。</summary>
        public string DatabasePathText => _databaseBackupService.DatabasePath;

        /// <summary>SQL Server 局域网设置的最近结果。</summary>
        public string SqlServerSetupStatusText
        {
            get => _sqlServerSetupStatusText;
            private set => SetProperty(ref _sqlServerSetupStatusText, value);
        }

        /// <summary>局域网设置说明。</summary>
        public string SqlServerSetupHintText => _sqlServerLanSetupService.IsLocalServer
            ? "当前是" + _sqlServerLanSetupService.InstanceDescription + "。启用 TCP/IP 会把 IPAll 固定为 1433 并在有改动时重启服务；防火墙放行 TCP 1433。这两步会请求管理员授权。创建 docmgr_app 时在弹窗输入密码。"
            : "当前是" + _sqlServerLanSetupService.InstanceDescription + "。启用 TCP/IP 和防火墙只能在库服务器本机执行。创建 docmgr_app 作用在当前连接的服务器上，密码在弹窗输入。";

        /// <summary>库内已发布安装包的一行说明。</summary>
        public string PublishedReleaseText
        {
            get => _publishedReleaseText;
            private set => SetProperty(ref _publishedReleaseText, value);
        }

        /// <summary>备份/还原/删除提示。</summary>
        public string DatabaseBackupHintText => _databaseBackupService.IsNetworkPath
            ? "当前为远程 SQL Server。备份文件必须选数据库服务器自己能写到的磁盘，不能选这台电脑上的文件夹。备份、还原或删除当前库前请先让其他终端退出。删除会永久去掉该库；下次启动时，若账号有建库权限，会按迁移重建空库。"
            : "备份生成 .bak 文件，路径必须是这台数据库服务器自己能写到的磁盘。删除当前库会永久去掉全部业务数据，程序随后退出；下次启动时，若账号有建库权限，会按迁移重建空库。";

        public RelayCommand RefreshCommand { get; }
        public RelayCommand DeleteSelectedCommand { get; }
        public RelayCommand ClearTableCommand { get; }
        public RelayCommand SaveFieldDisplayNameCommand { get; }
        public RelayCommand SyncModelToDictionaryCommand { get; }
        public RelayCommand ExportDisplayNamesToDictionaryCommand { get; }
        public RelayCommand ApplyDictionaryToDatabaseCommand { get; }
        public RelayCommand ExportToExcelCommand { get; }
        public RelayCommand BackupDatabaseCommand { get; }
        public RelayCommand RestoreDatabaseCommand { get; }
        public RelayCommand DropDatabaseCommand { get; }
        public RelayCommand UploadReleasePackageCommand { get; }
        public RelayCommand EnableSqlTcpCommand { get; }
        public RelayCommand AllowSqlFirewallCommand { get; }
        public RelayCommand CreateDocMgrAppLoginCommand { get; }
        public RelayCommand FirstPageCommand { get; }
        public RelayCommand PreviousPageCommand { get; }
        public RelayCommand NextPageCommand { get; }
        public RelayCommand LastPageCommand { get; }
        public RelayCommand GoToPageCommand { get; }

        public List<int> PageSizeOptions { get; }

        public bool HasSelectedTable => SelectedTable != null;

        public int CurrentPage
        {
            get => _currentPage;
            private set
            {
                if (SetProperty(ref _currentPage, value))
                {
                    GoToPageText = value.ToString();
                    NotifyPaginationChanged();
                }
            }
        }

        public int PageSize
        {
            get => _pageSize;
            set
            {
                if (value <= 0 || _pageSize == value)
                {
                    return;
                }

                _pageSize = value;
                OnPropertyChanged();
                CurrentPage = 1;
                _pageDb.RunInBackground(() => ExecutePagedActionAsync(LoadCurrentPageAsync));
            }
        }

        public int TotalCount
        {
            get => _totalCount;
            private set
            {
                if (SetProperty(ref _totalCount, value))
                {
                    NotifyPaginationChanged();
                }
            }
        }

        public int TotalPages => TotalCount == 0 ? 1 : (int)Math.Ceiling(TotalCount / (double)PageSize);

        public string PageInfo => !HasSelectedTable
            ? string.Empty
            : TotalCount == 0
                ? "暂无记录"
                : $"第 {CurrentPage} / {TotalPages} 页，本页 {RecordsView?.Count ?? 0} 条，共 {TotalCount} 条";

        public bool CanGoPrevious => HasSelectedTable && CurrentPage > 1;

        public bool CanGoNext => HasSelectedTable && CurrentPage < TotalPages;

        public string GoToPageText
        {
            get => _goToPageText;
            set => SetProperty(ref _goToPageText, value);
        }

        public bool CanEditFieldDisplayName => CanExecuteMaintenance;

        private void LoadTables()
        {
            Tables = _dataService.GetManageableTables();
            RaiseCommandStateChanged();
        }

        private async Task OnSelectedTableChangedAsync()
        {
            if (_isDisposed) return;
            try
            {
                await RefreshGridAsync();
            }
            catch (ObjectDisposedException)
            {
                // 异步刷新期间页面已被释放（如用户已切走），忽略即可。
            }
            catch (Exception ex)
            {
                if (!_isDisposed)
                {
                    _dialogService.ShowError($"加载数据失败: {ex.Message}");
                }
            }
        }

        private async Task OnSelectedFieldChangedAsync()
        {
            if (_isDisposed) return;
            if (SelectedField == null)
            {
                FieldDisplayName = string.Empty;
                return;
            }

            try
            {
                IsBusy = true;
                _dialogService.SetBusyState(true);

                var definition = await _dataService.GetFieldDomainDefinitionAsync(SelectedField.EntityName, SelectedField.FieldName);
                FieldDisplayName = definition?.DisplayName ?? SelectedField.DisplayName;
            }
            catch (ObjectDisposedException)
            {
                // 异步加载字段显示名期间页面已被释放，忽略即可。
            }
            catch (Exception ex)
            {
                if (!_isDisposed)
                {
                    _dialogService.ShowError($"加载字段显示名失败: {ex.Message}");
                }
            }
            finally
            {
                _dialogService.SetBusyState(false);
                IsBusy = false;
                RaiseCommandStateChanged();
            }
        }

        private bool CanDeleteSelected()
            => SelectedRecord != null
               && SelectedTable != null
               && _dataService.CanMaintainTable(SelectedTable.EntityTypeName);

        private bool CanSaveFieldDisplayName()
            => CanEditFieldDisplayName && SelectedField != null && !string.IsNullOrWhiteSpace(FieldDisplayName);

        private bool CanClearTable()
        {
            if (SelectedTable is not TableBrowseEntryDto selected)
            {
                return false;
            }

            return _dataService.CanMaintainTable(selected.EntityTypeName);
        }

        private static void RaiseCommandStateChanged()
        {
            CommandManager.InvalidateRequerySuggested();
        }

        private async Task RefreshGridAsync()
        {
            if (_isDisposed) return;
            if (SelectedTable is not TableBrowseEntryDto selected)
            {
                RecordsView = null;
                StatusText = "请选择数据表";
                TablePolicyText = "浏览模式：可查看全部表；维护操作受白名单控制";
                TableBrowseInfo = null;
                SelectedRecord = null;
                TotalCount = 0;
                CurrentPage = 1;
                return;
            }

            try
            {
                IsBusy = true;
                _dialogService.SetBusyState(true);

                CurrentPage = 1;

                var structures = await _dataService.LoadTableStructureAsync(selected.EntityTypeName);
                TableFields = structures;

                TablePolicyText = _dataService.CanMaintainTable(selected.EntityTypeName)
                    ? "当前表：可维护（允许删除/清空）"
                    : "当前表：只读浏览（禁用删除/清空）";
                TableBrowseInfo = _dataService.GetTableBrowseInfo(selected.EntityTypeName);
                SelectedRecord = null;
                SelectedField = null;

                await LoadCurrentPageAsync();
            }
            catch (ObjectDisposedException)
            {
                // 异步刷新表格期间页面已被释放，忽略即可。
            }
            catch (Exception ex)
            {
                if (!_isDisposed)
                {
                    _dialogService.ShowError($"加载数据失败: {ex.Message}");
                }
            }
            finally
            {
                _dialogService.SetBusyState(false);
                IsBusy = false;
                RaiseCommandStateChanged();
            }
        }

        private async Task LoadCurrentPageAsync()
        {
            if (_isDisposed) return;
            if (SelectedTable is not TableBrowseEntryDto selected)
            {
                RecordsView = null;
                TotalCount = 0;
                UpdateStatusText();
                return;
            }

            var requestedPage = Math.Max(1, CurrentPage);

            try
            {
                var pageResult = await _dataService.LoadTableDataPageAsync(
                    selected.EntityTypeName,
                    requestedPage,
                    PageSize);

                TotalCount = pageResult.TotalCount;
                var totalPages = TotalPages;
                if (TotalCount > 0 && requestedPage > totalPages)
                {
                    requestedPage = totalPages;
                    pageResult = await _dataService.LoadTableDataPageAsync(
                        selected.EntityTypeName,
                        requestedPage,
                        PageSize);
                }

                CurrentPage = TotalCount == 0 ? 1 : requestedPage;
                RecordsView = pageResult.Data.DefaultView;
                SelectedRecord = null;
                UpdateStatusText();
            }
            catch (ObjectDisposedException)
            {
                // 异步分页加载期间页面已被释放，忽略即可。
            }
            catch (Exception ex)
            {
                if (!_isDisposed)
                {
                    var detail = ex.InnerException?.Message ?? ex.Message;
                    _dialogService.ShowError($"加载分页数据失败: {detail}");
                }
            }
        }

        private async Task ExecutePagedActionAsync(Func<Task> action)
        {
            if (_isDisposed || !HasSelectedTable)
            {
                return;
            }

            try
            {
                IsBusy = true;
                _dialogService.SetBusyState(true);
                await action();
            }
            finally
            {
                _dialogService.SetBusyState(false);
                IsBusy = false;
                RaiseCommandStateChanged();
            }
        }

        private void UpdateStatusText()
        {
            if (!HasSelectedTable)
            {
                StatusText = "请选择数据表";
                return;
            }

            StatusText = TotalCount == 0
                ? "共 0 条记录"
                : $"共 {TotalCount} 条记录（{PageInfo}）";
            OnPropertyChanged(nameof(PageInfo));
        }

        private async Task GoToPageAsync(int page)
        {
            if (!HasSelectedTable)
            {
                return;
            }

            var targetPage = Math.Clamp(page, 1, TotalPages);
            if (targetPage == CurrentPage && RecordsView != null)
            {
                return;
            }

            await ExecutePagedActionAsync(async () =>
            {
                CurrentPage = targetPage;
                await LoadCurrentPageAsync();
            });
        }

        private async Task GoToPageFromInputAsync()
        {
            if (!HasSelectedTable)
            {
                return;
            }

            if (!int.TryParse(GoToPageText?.Trim(), out var page))
            {
                _dialogService.ShowMessage("请输入有效的页码。", "提示");
                GoToPageText = CurrentPage.ToString();
                return;
            }

            await GoToPageAsync(page);
        }

        private void NotifyPaginationChanged()
        {
            OnPropertyChanged(nameof(TotalPages));
            OnPropertyChanged(nameof(PageInfo));
            OnPropertyChanged(nameof(CanGoPrevious));
            OnPropertyChanged(nameof(CanGoNext));
            RaiseCommandStateChanged();
        }

        public void MarkDisposed()
        {
            _isDisposed = true;
        }

        private async Task SaveFieldDisplayNameAsync()
        {
            if (!IsSystemAdministrator)
            {
                _dialogService.ShowError("仅系统管理员可维护字段显示名。", "禁止操作");
                return;
            }

            if (SelectedField == null)
            {
                _dialogService.ShowMessage("请先选择一个字段。", "提示");
                return;
            }

            try
            {
                IsBusy = true;
                _dialogService.SetBusyState(true);

                var targetPath = ResolveTargetDictionaryPath(allowSaveDialog: true);
                if (string.IsNullOrWhiteSpace(targetPath))
                {
                    return;
                }

                var entityName = SelectedField.EntityName;
                var fieldName = SelectedField.FieldName;

                await _dataService.SaveFieldDisplayNameAsync(
                    entityName,
                    fieldName,
                    FieldDisplayName);

                await _schemaDictionaryMaintenance.MergeFieldDisplayNameToDictionaryAsync(
                    entityName,
                    fieldName,
                    FieldDisplayName,
                    targetPath);

                DictionaryPathText = targetPath;
                DictionaryStatusText = $"字段显示名已保存，并写回字典：{entityName}.{fieldName}";

                if (SelectedTable != null)
                {
                    TableFields = await _dataService.LoadTableStructureAsync(SelectedTable.EntityTypeName);
                    SelectedField = TableFields.Find(f =>
                        string.Equals(f.EntityName, entityName, StringComparison.Ordinal)
                        && string.Equals(f.FieldName, fieldName, StringComparison.Ordinal));
                }
            }
            catch (Exception ex)
            {
                _dialogService.ShowError($"保存字段显示名失败: {ex.Message}");
            }
            finally
            {
                _dialogService.SetBusyState(false);
                IsBusy = false;
                RaiseCommandStateChanged();
            }
        }

        private async Task SyncModelToDictionaryAsync()
        {
            if (!IsSystemAdministrator)
            {
                _dialogService.ShowError("仅系统管理员可维护数据字典。", "禁止操作");
                return;
            }

            var targetPath = ResolveTargetDictionaryPath(allowSaveDialog: true);
            if (string.IsNullOrWhiteSpace(targetPath))
            {
                return;
            }

            try
            {
                IsBusy = true;
                _dialogService.SetBusyState(true);

                var result = await _schemaDictionaryMaintenance.SyncModelToDictionaryAsync(targetPath);
                DictionaryPathText = result.DictionaryPath;
                DictionaryStatusText = result.Summary;
                _dialogService.ShowMessage(result.Summary, "同步完成");
            }
            catch (Exception ex)
            {
                _dialogService.ShowError($"同步 EF 模型到字典失败: {ex.Message}");
            }
            finally
            {
                _dialogService.SetBusyState(false);
                IsBusy = false;
                RaiseCommandStateChanged();
            }
        }

        private async Task ExportDisplayNamesToDictionaryAsync()
        {
            if (!IsSystemAdministrator)
            {
                _dialogService.ShowError("仅系统管理员可维护数据字典。", "禁止操作");
                return;
            }

            var targetPath = ResolveTargetDictionaryPath(allowSaveDialog: true);
            if (string.IsNullOrWhiteSpace(targetPath))
            {
                return;
            }

            try
            {
                IsBusy = true;
                _dialogService.SetBusyState(true);

                var result = await _schemaDictionaryMaintenance.ExportDatabaseDisplayNamesToDictionaryAsync(targetPath);
                DictionaryPathText = result.DictionaryPath;
                DictionaryStatusText = result.Summary;
                _dialogService.ShowMessage(result.Summary, "导出完成");
            }
            catch (Exception ex)
            {
                _dialogService.ShowError($"导出显示名到字典失败: {ex.Message}");
            }
            finally
            {
                _dialogService.SetBusyState(false);
                IsBusy = false;
                RaiseCommandStateChanged();
            }
        }

        private async Task ApplyDictionaryToDatabaseAsync()
        {
            if (!IsSystemAdministrator)
            {
                _dialogService.ShowError("仅系统管理员可维护数据字典。", "禁止操作");
                return;
            }

            if (!_dialogService.ShowConfirm(
                    "将使用当前字典文件中的字段显示名覆盖数据库 FieldDomainDefinitions。\n\n域值选项不会被修改，是否继续？",
                    "从字典重置显示名"))
            {
                return;
            }

            try
            {
                IsBusy = true;
                _dialogService.SetBusyState(true);

                var result = await _schemaDictionaryMaintenance.ApplyDictionaryDisplayNamesToDatabaseAsync();
                DictionaryStatusText = result.Summary;

                if (SelectedTable != null)
                {
                    TableFields = await _dataService.LoadTableStructureAsync(SelectedTable.EntityTypeName);
                }

                _dialogService.ShowMessage(result.Summary, "重置完成");
            }
            catch (Exception ex)
            {
                _dialogService.ShowError($"从字典重置显示名失败: {ex.Message}");
            }
            finally
            {
                _dialogService.SetBusyState(false);
                IsBusy = false;
                RaiseCommandStateChanged();
            }
        }

        private async Task LoadPublishedReleaseAsync()
        {
            try
            {
                AppReleasePackageSummary? published = await _appReleaseService.GetPublishedAsync();
                if (_isDisposed)
                {
                    return;
                }

                PublishedReleaseText = published?.DisplayText ?? "尚未发布安装包。各终端不会自动升级。";
            }
            catch (Exception ex)
            {
                if (!_isDisposed)
                {
                    PublishedReleaseText = "读取已发布安装包失败：" + ex.Message;
                }
            }
        }

        private async Task UploadReleasePackageAsync()
        {
            if (!CanExecuteMaintenance || _userContext.CurrentUser == null)
            {
                _dialogService.ShowError("仅系统管理员可上传安装包。", "禁止操作");
                return;
            }

            string? filePath = _dialogService.OpenFileDialog("安装包|*.exe", "选择 DocMgr 安装包");
            if (string.IsNullOrWhiteSpace(filePath))
            {
                return;
            }

            if (!_dialogService.ShowConfirm(
                    "将用该安装包替换库内已发布的安装包。所有终端（含数据库服务器本机）若版本更高会自动安装并重新打开。是否继续？",
                    "上传安装包"))
            {
                return;
            }

            try
            {
                IsBusy = true;
                _dialogService.SetBusyState(true);
                AppReleaseUploadResult result = await _appReleaseService.UploadAsync(filePath, _userContext.CurrentUser);
                if (!result.Succeeded)
                {
                    _dialogService.ShowError(result.Message, "上传安装包");
                    return;
                }

                await LoadPublishedReleaseAsync();
                _dialogService.ShowMessage(result.Message, "上传安装包");
                await TryUpgradeCurrentMachineAfterPublishAsync();
            }
            catch (Exception ex)
            {
                _dialogService.ShowError("上传安装包失败：" + ex.Message, "上传安装包");
            }
            finally
            {
                _dialogService.SetBusyState(false);
                IsBusy = false;
                RaiseCommandStateChanged();
            }
        }

        /// <summary>
        /// 上传成功后，若本机版本低于刚发布的安装包，立即下载并静默安装。数据库服务器本机同样执行。
        /// </summary>
        private async Task TryUpgradeCurrentMachineAfterPublishAsync()
        {
            AppReleasePackageSummary? published = await _appReleaseService.GetPublishedAsync();
            if (published == null || !AppReleaseClientUpgradeSupport.NeedsUpgrade(published.Version))
            {
                return;
            }

            if (!AppReleaseClientUpgradeSupport.TryBeginUpgrade())
            {
                return;
            }

            try
            {
                _dialogService.ShowMessage(
                    AppReleaseClientUpgradeSupport.BuildUpgradePrompt(published.Version),
                    "软件升级");
                _dialogService.SetBusyState(true);

                AppReleaseUpgradeStartResult started = await _appReleaseService.DownloadAndStartInstallerAsync(published.Id);
                if (!started.Started)
                {
                    AppReleaseClientUpgradeSupport.ClearUpgradeMark();
                    _dialogService.ShowError(started.Message, "软件升级");
                    return;
                }

                string? sessionId = _userContext.CurrentSessionId;
                if (!string.IsNullOrWhiteSpace(sessionId))
                {
                    _userService.Logout(sessionId);
                }

                _userContext.Clear();
                Application.Current.Shutdown();
            }
            catch (Exception ex)
            {
                AppReleaseClientUpgradeSupport.ClearUpgradeMark();
                _dialogService.ShowError("准备安装失败：" + ex.Message, "软件升级");
            }
        }

        private async Task BackupDatabaseAsync()
        {
            if (!CanExecuteMaintenance)
            {
                _dialogService.ShowError("仅系统管理员可备份当前库。", "禁止操作");
                return;
            }

            string defaultName = $"DocMgr-backup-{DateTime.Now:yyyyMMdd-HHmmss}.bak";
            string? savePath = _dialogService.SaveFileDialog(
                "SQL Server 备份|*.bak|所有文件|*.*",
                "备份当前数据库",
                defaultName);
            if (string.IsNullOrWhiteSpace(savePath))
            {
                return;
            }

            try
            {
                IsBusy = true;
                _dialogService.SetBusyState(true);
                await _databaseBackupService.BackupToFileAsync(savePath);
                _dialogService.ShowMessage($"已备份到：\n{savePath}", "备份完成");
            }
            catch (Exception ex)
            {
                _dialogService.ShowError($"备份失败: {ex.Message}");
            }
            finally
            {
                _dialogService.SetBusyState(false);
                IsBusy = false;
                RaiseCommandStateChanged();
            }
        }

        private async Task RestoreDatabaseAsync()
        {
            if (!IsSystemAdministrator)
            {
                _dialogService.ShowError("仅系统管理员可从备份还原数据库。", "禁止操作");
                return;
            }

            if (_databaseBackupService.IsNetworkPath
                && !_dialogService.ShowConfirm(
                    "当前使用远程 SQL Server。还原会覆盖该库。\n\n请确认其他终端已退出后再继续。是否继续选择备份文件？",
                    "远程库还原"))
            {
                return;
            }

            string? sourcePath = _dialogService.OpenFileDialog(
                "SQL Server 备份|*.bak|所有文件|*.*",
                "选择要还原的备份文件");
            if (string.IsNullOrWhiteSpace(sourcePath))
            {
                return;
            }

            if (!_dialogService.ShowConfirm(
                    $"将用所选备份覆盖当前数据库：\n{_databaseBackupService.DatabasePath}\n\n覆盖后无法撤销（请先自行备份），还原完成后程序将退出。是否继续？",
                    "确认还原"))
            {
                return;
            }

            try
            {
                IsBusy = true;
                _dialogService.SetBusyState(true);
                await _databaseBackupService.RestoreFromFileAsync(sourcePath);
            }
            catch (Exception ex)
            {
                _dialogService.ShowError($"还原失败: {ex.Message}");
                return;
            }
            finally
            {
                _dialogService.SetBusyState(false);
                IsBusy = false;
                RaiseCommandStateChanged();
            }

            _dialogService.ShowMessage("数据库已还原。程序即将退出，请重新打开以加载还原后的数据。", "还原完成");
            Application.Current.Shutdown();
        }

        private async Task DropDatabaseAsync()
        {
            if (!IsSystemAdministrator)
            {
                _dialogService.ShowError("仅系统管理员可删除当前数据库。", "禁止操作");
                return;
            }

            string target = _databaseBackupService.DatabasePath;
            if (_databaseBackupService.IsNetworkPath
                && !_dialogService.ShowConfirm(
                    $"当前使用远程 SQL Server。删除会永久去掉该库：\n{target}\n\n请确认其他终端已退出。是否继续？",
                    "远程库删除"))
            {
                return;
            }

            if (!_dialogService.ShowConfirm(
                    $"严重警告：即将删除当前数据库：\n{target}\n\n库内全部业务数据会被永久删除，无法从程序内找回。建议先备份。\n确认后将立刻删除数据库并退出程序，不再另行提示。下次启动时，若当前账号有建库权限，会重建空库。\n\n确认要继续吗？",
                    "高危操作确认"))
            {
                return;
            }

            if (!_dialogService.ShowConfirm(
                    $"再次确认：真的要删除数据库「{target}」吗？此操作不可恢复。\n\n选择「是」后将立刻删除并退出程序。",
                    "最终确认"))
            {
                return;
            }

            try
            {
                IsBusy = true;
                _dialogService.SetBusyState(true);
                await _databaseBackupService.DropCurrentDatabaseAsync();
            }
            catch (Exception ex)
            {
                _dialogService.ShowError($"删除数据库失败: {ex.Message}");
                return;
            }
            finally
            {
                _dialogService.SetBusyState(false);
                IsBusy = false;
                RaiseCommandStateChanged();
            }

            // 库已不存在，先停掉还会访问数据库的会话与待办，然后直接退出。
            _userContext.Clear();
            DocMgr.App.CurrentProvider.GetService<IToDoCenterService>()?.StopAutoRefresh();
            Application.Current.Shutdown();
        }

        private async Task EnableSqlTcpAsync()
        {
            if (!CanConfigureLocalSqlServer)
            {
                _dialogService.ShowError("仅系统管理员可在库服务器本机启用 TCP/IP。", "禁止操作");
                return;
            }

            if (!_dialogService.ShowConfirm(
                    "将为本机 SQL Server 启用 TCP/IP，把 IPAll 端口设为 1433、动态端口留空。\n若配置有变化，会重启 SQL Server 服务，已连接的客户端会断开。\n\n接下来会请求管理员授权。是否继续？",
                    "启用 TCP/IP"))
            {
                return;
            }

            await RunSqlServerSetupAsync(
                () => _sqlServerLanSetupService.EnableTcpAsync(),
                "启用 TCP/IP 失败");
        }

        private async Task AllowSqlFirewallAsync()
        {
            if (!CanConfigureLocalSqlServer)
            {
                _dialogService.ShowError("仅系统管理员可在库服务器本机放行防火墙。", "禁止操作");
                return;
            }

            if (!_dialogService.ShowConfirm(
                    "将为本机添加入站规则「SQL Server 1433」，放行 TCP 1433。\n接下来会请求管理员授权。是否继续？",
                    "防火墙放行 1433"))
            {
                return;
            }

            await RunSqlServerSetupAsync(
                () => _sqlServerLanSetupService.AllowFirewallAsync(),
                "防火墙设置失败");
        }

        private async Task CreateDocMgrAppLoginAsync()
        {
            if (!IsSystemAdministrator)
            {
                _dialogService.ShowError("仅系统管理员可创建 docmgr_app 登录。", "禁止操作");
                return;
            }

            bool loginExists;
            try
            {
                loginExists = await _sqlServerLanSetupService.DocMgrAppLoginExistsAsync();
            }
            catch (Exception ex)
            {
                _dialogService.ShowError($"无法检查登录 docmgr_app：{ex.GetBaseException().Message}");
                return;
            }

            string? password = null;
            if (!loginExists)
            {
                password = _dialogService.PromptConfirmedPassword(
                    "设置 docmgr_app 密码",
                    "将创建 SQL 登录 docmgr_app，并授予当前库 db_owner。密码须满足 Windows 密码策略，不会写入配置文件。");
                if (string.IsNullOrEmpty(password))
                {
                    return;
                }

                int? mode;
                try
                {
                    mode = await _sqlServerLanSetupService.ReadAuthenticationModeAsync();
                }
                catch (Exception ex)
                {
                    _dialogService.ShowError($"无法读取 SQL Server 验证模式：{ex.GetBaseException().Message}");
                    return;
                }

                if (mode == 1)
                {
                    if (!_sqlServerLanSetupService.IsLocalServer)
                    {
                        _dialogService.ShowError(
                            "当前 SQL Server 只允许 Windows 身份验证，不能使用 SQL 登录。\n请在库服务器上改为混合验证并重启 SQL 服务后，再创建 docmgr_app。",
                            "需要混合验证");
                        return;
                    }

                    if (!_dialogService.ShowConfirm(
                            "当前 SQL Server 只允许 Windows 身份验证。\n创建 docmgr_app 之前需要改为混合验证，并重启 SQL Server 服务。已有连接会断开。\n\n接下来会请求管理员授权。是否继续？",
                            "改为混合验证"))
                    {
                        return;
                    }

                    bool mixedReady = await RunSqlServerSetupAsync(
                        async () =>
                        {
                            await _sqlServerLanSetupService.EnableMixedModeAsync();
                            return "已改为混合验证并重启 SQL Server 服务。";
                        },
                        "改为混合验证失败");
                    if (!mixedReady)
                    {
                        return;
                    }
                }
                else if (mode is null
                    && !_dialogService.ShowConfirm(
                        "未能确认 SQL Server 是否已启用混合验证。若仍是仅 Windows 验证，创建后的 SQL 登录无法用于远程连接。\n\n是否继续创建 docmgr_app？",
                        "验证模式未知"))
                {
                    return;
                }
            }
            else if (_dialogService.ShowConfirm(
                    "登录 docmgr_app 已存在。\n\n【是】修改密码，接下来输入新密码。\n【否】不改密码，只确认当前库用户属于 db_owner。",
                    "修改 docmgr_app 密码"))
            {
                password = _dialogService.PromptConfirmedPassword(
                    "修改 docmgr_app 密码",
                    "将把 SQL 登录 docmgr_app 改为新密码。密码须满足 Windows 密码策略，不会写入配置文件。各客户端需重新写入一次 Password=。");
                if (string.IsNullOrEmpty(password))
                {
                    return;
                }
            }

            await RunSqlServerSetupAsync(
                () => _sqlServerLanSetupService.EnsureDocMgrAppLoginAsync(password),
                "设置 docmgr_app 失败");
        }

        private async Task<bool> RunSqlServerSetupAsync(Func<Task<string>> action, string failureTitle)
        {
            try
            {
                IsBusy = true;
                _dialogService.SetBusyState(true);
                string message = await action();
                SqlServerSetupStatusText = message;
                _dialogService.ShowMessage(message, "SQL Server 设置");
                return true;
            }
            catch (Exception ex)
            {
                string detail = ex.GetBaseException().Message;
                SqlServerSetupStatusText = failureTitle + "：" + detail;
                _dialogService.ShowError(failureTitle + "：" + detail);
                return false;
            }
            finally
            {
                _dialogService.SetBusyState(false);
                IsBusy = false;
                RaiseCommandStateChanged();
            }
        }

        private async Task ExportToExcelAsync()
        {
            if (SelectedTable is not TableBrowseEntryDto selected)
            {
                _dialogService.ShowMessage("请先选择数据表。", "提示");
                return;
            }

            int? maxRows = null;
            if (TotalCount > ExportRowLimitPromptThreshold)
            {
                var exportLimited = _dialogService.ShowConfirm(
                    $"当前表共有 {TotalCount} 条记录，超过 {ExportRowLimitPromptThreshold} 行。\n\n是否仅导出前 {ExportRowLimitPromptThreshold} 行？\n\n【是】仅导出前 {ExportRowLimitPromptThreshold} 行\n【否】导出全部记录",
                    "导出确认");
                if (exportLimited)
                {
                    maxRows = ExportRowLimitPromptThreshold;
                }
            }

            var folderPath = _dialogService.PickFolder("选择导出文件夹");
            if (string.IsNullOrWhiteSpace(folderPath))
            {
                return;
            }

            var fileName = _dataService.BuildExportFileName(selected.EntityTypeName);
            var filePath = Path.Combine(folderPath, fileName);

            try
            {
                IsBusy = true;
                _dialogService.SetBusyState(true);

                await _dataService.ExportTableToExcelAsync(filePath, selected.EntityTypeName, maxRows);

                var exportedCount = maxRows.HasValue
                    ? Math.Min(maxRows.Value, TotalCount)
                    : TotalCount;
                _dialogService.ShowMessage(
                    $"导出完成：\n{filePath}\n\n共导出 {exportedCount} 条记录。",
                    "完成");
            }
            catch (IOException ex)
            {
                _dialogService.ShowError($"导出失败: {ex.Message}");
            }
            catch (UnauthorizedAccessException ex)
            {
                _dialogService.ShowError($"导出失败: {ex.Message}");
            }
            catch (Exception ex)
            {
                _dialogService.ShowError($"导出失败: {ex.Message}");
            }
            finally
            {
                _dialogService.SetBusyState(false);
                IsBusy = false;
                RaiseCommandStateChanged();
            }
        }

        private string? ResolveTargetDictionaryPath(bool allowSaveDialog)
        {
            if (SchemaDictionaryPathSupport.TryResolveDevelopmentDictionaryPath(out var developmentPath))
            {
                return developmentPath;
            }

            if (allowSaveDialog)
            {
                return _dialogService.SaveFileDialog(
                    "YAML 文件|*.yaml",
                    "选择数据字典文件",
                    "SchemaDictionary.yaml");
            }

            return SchemaDictionaryPathSupport.ResolvePreferredWritableDictionaryPath();
        }

        private async Task DeleteSelectedAsync()
        {
            if (!IsSystemAdministrator)
            {
                _dialogService.ShowError("仅系统管理员可删除记录。", "禁止操作");
                return;
            }

            if (SelectedRecord == null || SelectedTable is not TableBrowseEntryDto selected)
            {
                _dialogService.ShowMessage("请先选择一条记录。");
                return;
            }

            var entityTypeName = selected.EntityTypeName;

            if (!_dataService.CanMaintainTable(entityTypeName))
            {
                _dialogService.ShowError("当前表为只读浏览表，不允许执行删除操作。", "禁止操作");
                return;
            }

            if (selected.TableName == "Users")
            {
                var currentUserId = _userContext.CurrentUser?.Id;
                var selectedId = GetSelectedRecordIdValue();

                if (selectedId is int id && currentUserId == id)
                {
                    _dialogService.ShowError("非法操作：不允许删除当前登录的管理员账号！", "安全警告");
                    return;
                }
            }

            if (!_dialogService.ShowConfirm("确定要永久删除这条记录吗？此操作不可恢复！", "确认删除"))
            {
                return;
            }

            try
            {
                IsBusy = true;
                _dialogService.SetBusyState(true);

                var id = GetSelectedRecordIdValue() ?? throw new InvalidOperationException("无法定位数据主键(Id)");
                await _dataService.DeleteRecordAsync(entityTypeName, id!);

                await ExecutePagedActionAsync(LoadCurrentPageAsync);
                _dialogService.ShowMessage("删除成功。");
            }
            catch (Exception ex)
            {
                _dialogService.ShowError($"删除失败: {ex.Message}\n可能存在外键依赖，请先删除相关联的数据。");
            }
            finally
            {
                _dialogService.SetBusyState(false);
                IsBusy = false;
            }
        }

        private async Task ClearTableAsync()
        {
            if (!IsSystemAdministrator)
            {
                _dialogService.ShowError("仅系统管理员可清空数据表。", "禁止操作");
                return;
            }

            if (SelectedTable is not TableBrowseEntryDto selected)
            {
                return;
            }

            var entityTypeName = selected.EntityTypeName;
            var tableName = selected.TableName;

            if (!_dataService.CanMaintainTable(entityTypeName))
            {
                _dialogService.ShowError($"当前表 {tableName} 属于只读浏览，不允许清空。", "禁止操作");
                return;
            }

            if (!_dialogService.ShowConfirm(
                    $"严重警告：您即将清空【{selected.TableName}】表中的所有数据！\n\n数据一旦清空将无法找回！\n\n确认要继续吗？",
                    "高危操作确认"))
            {
                return;
            }

            if (!_dialogService.ShowConfirm("再次确认：真的要删除所有数据吗？", "最终确认"))
            {
                return;
            }

            try
            {
                IsBusy = true;
                _dialogService.SetBusyState(true);

                await _dataService.ClearTableAsync(entityTypeName);
                await RefreshGridAsync();
                _dialogService.ShowMessage("表已清空。", "完成");
            }
            catch (Exception ex)
            {
                _dialogService.ShowError($"清空失败: {ex.Message}\n通常是因为其他表存在对外键的引用，请按照依赖顺序清空数据。");
            }
            finally
            {
                _dialogService.SetBusyState(false);
                IsBusy = false;
                RaiseCommandStateChanged();
            }
        }

        private object? GetSelectedRecordIdValue()
        {
            if (SelectedRecord is not DataRowView rowView)
            {
                return null;
            }

            if (!rowView.Row.Table.Columns.Contains("Id"))
            {
                return null;
            }

            var idValue = rowView["Id"];
            return idValue == DBNull.Value ? null : idValue;
        }
    }
}
