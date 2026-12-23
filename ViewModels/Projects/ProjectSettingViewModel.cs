using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Input;
using DocMgr.Services.Projects;
using DocMgr.ViewModels.Base;

namespace DocMgr.ViewModels.Projects
{
    public class ProjectSettingViewModel : ViewModelBase
    {
        private readonly IProjectService _projectService;
        private readonly IDialogService _dialogService;
        private readonly IUserContextService _userContextService;
        private readonly List<ProjectSettingRow> _filteredProjects = new();
        private int _pageSize = 100;
        private int _currentPage = 1;

        // === Properties ===

        private ObservableCollection<ProjectSettingRow> _projects = new();
        public ObservableCollection<ProjectSettingRow> Projects
        {
            get => _projects;
            set => SetProperty(ref _projects, value);
        }

        private ProjectSettingRow? _selectedProject;
        public ProjectSettingRow? SelectedProject
        {
            get => _selectedProject;
            set
            {
                if (SetProperty(ref _selectedProject, value))
                {
                    CommandManager.InvalidateRequerySuggested();
                }
            }
        }

        private const string AllYearsOption = "全部年度";

        private string _searchYear = string.Empty;

        /// <summary>库内已登记项目的实施年度，供年度下拉使用。</summary>
        public ObservableCollection<string> SearchYears { get; } = new();

        /// <summary>当前筛选的实施年度。</summary>
        public string SearchYear
        {
            get => _searchYear;
            set => SetProperty(ref _searchYear, value);
        }

        private string _searchKeyword = string.Empty;
        public string SearchKeyword
        {
            get => _searchKeyword;
            set => SetProperty(ref _searchKeyword, value);
        }

        /// <summary>资料管理员可新增、编辑、删除；其他人仅浏览与检索。</summary>
        public bool CanMaintainProjects =>
            ProjectSettingPermissionSupport.CanMaintain(_userContextService.CurrentUser);

        public IReadOnlyList<int> PageSizeOptions { get; } = new[] { 50, 100, 200, 500 };

        /// <summary>每页显示条数。</summary>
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
                _currentPage = 1;
                ShowCurrentPage();
            }
        }

        /// <summary>当前页码，从 1 开始。</summary>
        public int CurrentPage => _currentPage;

        /// <summary>当前筛选结果的总条数。</summary>
        public int TotalCount => _filteredProjects.Count;

        public int TotalPages => TotalCount == 0 ? 1 : (int)Math.Ceiling(TotalCount / (double)PageSize);

        /// <summary>分页说明。只读展示，界面须 OneWay 绑定。</summary>
        public string PageInfo => TotalCount == 0
            ? "暂无记录"
            : $"第 {CurrentPage} / {TotalPages} 页，本页 {Projects.Count} 条，共 {TotalCount} 条";

        public bool CanGoPrevious => CurrentPage > 1;

        public bool CanGoNext => CurrentPage < TotalPages;

        public bool ShowPaginationBar => TotalCount > 0;

        // === Commands ===
        public RelayCommand SearchCommand { get; }
        public RelayCommand RefreshCommand { get; }
        public RelayCommand FirstPageCommand { get; }
        public RelayCommand PreviousPageCommand { get; }
        public RelayCommand NextPageCommand { get; }
        public RelayCommand LastPageCommand { get; }
        public RelayCommand AddCommand { get; }
        public RelayCommand EditCommand { get; }
        public RelayCommand DeleteCommand { get; }
        public RelayCommand CopyProjectNameCommand { get; }
        public RelayCommand ExportCommand { get; }
        public RelayCommand ImportCommand { get; }

        public ProjectSettingViewModel(
            IProjectService projectService,
            IDialogService dialogService,
            IUserContextService userContextService)
        {
            _projectService = projectService;
            _dialogService = dialogService;
            _userContextService = userContextService;

            Projects = new ObservableCollection<ProjectSettingRow>();

            SearchCommand = new RelayCommand(_ => LoadData(resetPage: true));
            RefreshCommand = new RelayCommand(_ => Refresh());
            FirstPageCommand = new RelayCommand(_ => GoToPage(1), _ => CanGoPrevious);
            PreviousPageCommand = new RelayCommand(_ => GoToPage(CurrentPage - 1), _ => CanGoPrevious);
            NextPageCommand = new RelayCommand(_ => GoToPage(CurrentPage + 1), _ => CanGoNext);
            LastPageCommand = new RelayCommand(_ => GoToPage(TotalPages), _ => CanGoNext);
            AddCommand = new RelayCommand(_ => AddProject(), _ => CanMaintainProjects);
            EditCommand = new RelayCommand(_ => EditProject(), _ => CanMaintainProjects && SelectedProject != null);
            DeleteCommand = new RelayCommand(_ => DeleteProject(), _ => CanMaintainProjects && SelectedProject != null);
            CopyProjectNameCommand = new RelayCommand(_ => CopyProjectName(), _ => CanCopyProjectName());
            ExportCommand = new RelayCommand(async _ => await ExportProjectsAsync());
            ImportCommand = new RelayCommand(async _ => await ImportProjectsAsync(), _ => CanMaintainProjects);

            ReloadSearchYears(selectDefault: true);
            LoadData(resetPage: true);
        }

        private void LoadData(bool resetPage = false)
        {
            string? yearFilter = string.Equals(SearchYear, AllYearsOption, StringComparison.Ordinal)
                ? null
                : SearchYear;
            List<ProjectInfo> list = _projectService.SearchProjects(yearFilter, SearchKeyword);
            IReadOnlySet<int> referencedIds = _projectService.FindReferencedProjectIds(list);
            _filteredProjects.Clear();
            _filteredProjects.AddRange(
                list.Select(project => new ProjectSettingRow(project, referencedIds.Contains(project.Id))));

            if (resetPage)
            {
                _currentPage = 1;
            }

            ShowCurrentPage();
        }

        private void Refresh()
        {
            SearchKeyword = "";
            ReloadSearchYears(selectDefault: true);
            LoadData(resetPage: true);
        }

        /// <summary>按当前页码截取筛选结果，并刷新分页状态。</summary>
        private void ShowCurrentPage()
        {
            int clampedPage = Math.Clamp(_currentPage, 1, TotalPages);
            _currentPage = clampedPage;

            IEnumerable<ProjectSettingRow> pageRows = _filteredProjects;
            if (_filteredProjects.Count > 0)
            {
                pageRows = _filteredProjects
                    .Skip((_currentPage - 1) * PageSize)
                    .Take(PageSize);
            }

            Projects = new ObservableCollection<ProjectSettingRow>(pageRows);
            SelectedProject = null;
            OnPropertyChanged(nameof(CurrentPage));
            OnPropertyChanged(nameof(TotalCount));
            OnPropertyChanged(nameof(TotalPages));
            OnPropertyChanged(nameof(PageInfo));
            OnPropertyChanged(nameof(CanGoPrevious));
            OnPropertyChanged(nameof(CanGoNext));
            OnPropertyChanged(nameof(ShowPaginationBar));
            CommandManager.InvalidateRequerySuggested();
        }

        private void GoToPage(int page)
        {
            _currentPage = Math.Clamp(page, 1, TotalPages);
            ShowCurrentPage();
        }

        /// <summary>重新读取已登记项目的实施年度。需要默认值时，选中离当前年度最近的年度。</summary>
        private void ReloadSearchYears(bool selectDefault)
        {
            List<string> years = _projectService.SearchProjects(null, keyword: null)
                .Select(project => project.ImplementYear?.Trim() ?? string.Empty)
                .Where(year => year.Length > 0)
                .Distinct(StringComparer.Ordinal)
                .OrderByDescending(year => year, StringComparer.Ordinal)
                .ToList();

            SearchYears.Clear();
            SearchYears.Add(AllYearsOption);
            foreach (string year in years)
            {
                SearchYears.Add(year);
            }

            if (selectDefault || string.IsNullOrWhiteSpace(SearchYear) || !SearchYears.Contains(SearchYear))
            {
                string closestYear = ResolveClosestYear(years);
                SearchYear = string.IsNullOrEmpty(closestYear) ? AllYearsOption : closestYear;
            }
        }

        /// <summary>年度列表中与今年相差最小的年度；一样近时取较新的年度。</summary>
        private static string ResolveClosestYear(IEnumerable<string> years)
        {
            int currentYear = DateTime.Now.Year;
            string closestYear = string.Empty;
            int bestDistance = int.MaxValue;
            int bestYear = int.MinValue;

            foreach (string yearText in years)
            {
                if (!int.TryParse(yearText, out int year))
                {
                    continue;
                }

                int distance = Math.Abs(year - currentYear);
                if (distance < bestDistance || (distance == bestDistance && year > bestYear))
                {
                    bestDistance = distance;
                    bestYear = year;
                    closestYear = yearText;
                }
            }

            return closestYear;
        }

        private void AddProject()
        {
            if (!EnsureCanMaintainProjects())
            {
                return;
            }

            if (_dialogService.ShowProjectEditDialog(null))
            {
                ReloadSearchYears(selectDefault: false);
                LoadData(resetPage: true);
            }
        }

        private void EditProject()
        {
            if (SelectedProject == null)
            {
                return;
            }

            if (!EnsureCanMaintainProjects())
            {
                return;
            }

            if (_dialogService.ShowProjectEditDialog(SelectedProject.Project))
            {
                LoadData();
            }
        }

        private void DeleteProject()
        {
            if (SelectedProject == null)
            {
                return;
            }

            if (!EnsureCanMaintainProjects())
            {
                return;
            }

            if (_dialogService.ShowConfirm($"确定要删除项目 [{SelectedProject.ProjectName}] 吗？", "警告"))
            {
                try
                {
                    _projectService.DeleteProject(SelectedProject.Id);
                    ReloadSearchYears(selectDefault: false);
                    LoadData();
                    _dialogService.ShowMessage("删除成功。");
                }
                catch (Exception ex)
                {
                    _dialogService.ShowError($"删除失败: {ex.Message}");
                }
            }
        }

        private async Task ExportProjectsAsync()
        {
            List<ProjectInfo> projects = _filteredProjects
                .Select(row => new ProjectInfo
                {
                    ProjectName = row.ProjectName,
                    ProjectCode = row.ProjectCode,
                    ImplementYear = row.ImplementYear,
                    CapitalMgrDept = row.CapitalMgrDept,
                    Remark = row.Remark
                })
                .ToList();
            if (projects.Count == 0)
            {
                _dialogService.ShowMessage("当前筛选结果没有可导出的项目。");
                return;
            }

            string? filePath = _dialogService.SaveFileDialog(
                "Excel Files|*.xlsx",
                "导出项目信息",
                $"项目信息_{DateTime.Now:yyyyMMddHHmmss}.xlsx");
            if (string.IsNullOrWhiteSpace(filePath))
            {
                return;
            }

            _dialogService.SetBusyState(true);
            try
            {
                await Task.Run(() => _projectService.ExportProjects(filePath, projects));
                _dialogService.ShowMessage($"已导出当前筛选结果 {projects.Count} 条：\n{filePath}", "完成");
            }
            catch (Exception ex)
            {
                _dialogService.ShowError($"导出失败: {ex.Message}");
            }
            finally
            {
                _dialogService.SetBusyState(false);
            }
        }

        private async Task ImportProjectsAsync()
        {
            if (!EnsureCanMaintainProjects())
            {
                return;
            }

            string? filePath = _dialogService.OpenFileDialog("Excel Files|*.xlsx;*.xls", "选择项目信息 Excel");
            if (string.IsNullOrWhiteSpace(filePath))
            {
                return;
            }

            try
            {
                IReadOnlyList<string> sheetNames = await Task.Run(() => _projectService.GetProjectExcelSheetNames(filePath));
                if (sheetNames.Count == 0)
                {
                    _dialogService.ShowMessage("所选文件没有可导入的工作表。");
                    return;
                }

                string? sheetName = sheetNames.Count == 1
                    ? sheetNames[0]
                    : _dialogService.ShowSheetSelectionDialog(sheetNames.ToList(), "选择项目信息工作表")?.SheetName;
                if (string.IsNullOrWhiteSpace(sheetName))
                {
                    return;
                }

                if (!_dialogService.ShowConfirm(
                        "只新增库内还没有的项目。\n同一实施年度下，项目名称已存在且内容完全相同的行会跳过。\n内容不一致，或文件里同一项目互相矛盾的行不会导入，也不会修改库内记录。\n实施年度若合并了多行，这些行都按该合并单元格中的年度导入。",
                        "导入项目信息"))
                {
                    return;
                }

                string message;
                _dialogService.SetBusyState(true);
                try
                {
                    message = await Task.Run(() => _projectService.ImportProjects(filePath, sheetName));
                    ReloadSearchYears(selectDefault: false);
                    LoadData(resetPage: true);
                }
                finally
                {
                    _dialogService.SetBusyState(false);
                }

                _dialogService.ShowMessage(message, "导入项目信息");
            }
            catch (Exception ex)
            {
                _dialogService.ShowError($"导入失败: {ex.Message}");
            }
        }

        private bool CanCopyProjectName() =>
            !string.IsNullOrWhiteSpace(SelectedProject?.ProjectName);

        /// <summary>把当前选中项目的名称写入剪贴板。</summary>
        private void CopyProjectName()
        {
            string projectName = SelectedProject?.ProjectName?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(projectName))
            {
                _dialogService.ShowMessage("请先选中要拷贝名称的项目。");
                return;
            }

            try
            {
                Clipboard.SetText(projectName);
                _dialogService.ShowMessage($"已拷贝项目名称：{projectName}");
            }
            catch (Exception ex)
            {
                _dialogService.ShowError($"拷贝项目名称失败: {ex.Message}");
            }
        }

        private bool EnsureCanMaintainProjects()
        {
            if (CanMaintainProjects)
            {
                return true;
            }

            _dialogService.ShowMessage(ProjectSettingPermissionSupport.MaintainDeniedMessage);
            return false;
        }
    }
}
