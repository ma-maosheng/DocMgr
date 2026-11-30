using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using DocMgr.Models.Shared;
using DocMgr.Models.YearlyArchive;
using DocMgr.Services.Interfaces;
using DocMgr.ViewModels.Base;

namespace DocMgr.ViewModels.YearlyArchive
{
    public class ArchiveSearchViewModel : ViewModelBase
    {
        private readonly IArchiveRegisterService _archiveRegisterService;
        private readonly IDialogService _dialogService;
        private readonly IProjectService _projectService;

        private bool _isInitialized;

        public event Action<YearlyArchiveRegisterRecord>? ViewDetailRequested;

        public class StatusOption
        {
            public string Label { get; set; } = string.Empty;
            public int Value { get; set; }
        }

        private ObservableCollection<string> _years = new() { "全部年份" };
        public ObservableCollection<string> Years
        {
            get => _years;
            set => SetProperty(ref _years, value);
        }

        private string _selectedYear = "全部年份";
        private string _selectedImplementYear = ProjectFilterOptionFactory.AllImplementYearsOption;

        public string SelectedYear
        {
            get => _selectedYear;
            set => SetProperty(ref _selectedYear, value);
        }

        public ObservableCollection<string> ImplementYears { get; } = new()
        {
            ProjectFilterOptionFactory.AllImplementYearsOption
        };

        public string SelectedImplementYear
        {
            get => _selectedImplementYear;
            set
            {
                if (!SetProperty(ref _selectedImplementYear, value))
                {
                    return;
                }

                SelectedProjectId = null;
                LoadProjectOptions();
            }
        }

        private string _searchKeyword = string.Empty;
        public string SearchKeyword
        {
            get => _searchKeyword;
            set => SetProperty(ref _searchKeyword, value);
        }

        public ObservableCollection<StatusOption> StatusOptions { get; } =
        [
            new StatusOption { Label = "全部", Value = -1 },
            new StatusOption { Label = ApplicationWorkflowStatus.TextDraft, Value = ApplicationWorkflowStatus.Draft },
            new StatusOption { Label = ApplicationWorkflowStatus.TextSubmitted, Value = ApplicationWorkflowStatus.Submitted },
            new StatusOption { Label = ApplicationWorkflowStatus.TextApproved, Value = ApplicationWorkflowStatus.Approved },
            new StatusOption { Label = ApplicationWorkflowStatus.TextSignedUploaded, Value = ApplicationWorkflowStatus.SignedUploaded },
            new StatusOption { Label = ApplicationWorkflowStatus.TextCompleted, Value = ApplicationWorkflowStatus.Completed },
            new StatusOption { Label = ApplicationWorkflowStatus.TextWithdrawn, Value = ApplicationWorkflowStatus.Withdrawn },
            new StatusOption { Label = ApplicationWorkflowStatus.TextForceWithdrawn, Value = ApplicationWorkflowStatus.ForceWithdrawn }
        ];

        private int _selectedStatusValue = -1;
        public int SelectedStatusValue
        {
            get => _selectedStatusValue;
            set => SetProperty(ref _selectedStatusValue, value);
        }

        private ObservableCollection<YearlyArchiveRegisterRecord> _searchResults = new();
        public ObservableCollection<YearlyArchiveRegisterRecord> SearchResults
        {
            get => _searchResults;
            set => SetProperty(ref _searchResults, value);
        }

        private YearlyArchiveRegisterRecord? _selectedResult;
        public YearlyArchiveRegisterRecord? SelectedResult
        {
            get => _selectedResult;
            set => SetProperty(ref _selectedResult, value);
        }

        private int? _selectedProjectId;
        public int? SelectedProjectId
        {
            get => _selectedProjectId;
            set => SetProperty(ref _selectedProjectId, value);
        }

        public ObservableCollection<ProjectFilterOption> ProjectOptions { get; } = new();

        public RelayCommand SearchCommand { get; }
        public RelayCommand ResetCommand { get; }
        public RelayCommand<YearlyArchiveRegisterRecord> ViewDetailCommand { get; }

        public ArchiveSearchViewModel(
            IArchiveRegisterService archiveRegisterService,
            IDialogService dialogService,
            IProjectService projectService)
        {
            _archiveRegisterService = archiveRegisterService;
            _dialogService = dialogService;
            _projectService = projectService;

            SearchCommand = new RelayCommand(async _ => await SearchAsync());
            ResetCommand = new RelayCommand(async _ => await ResetAsync());
            ViewDetailCommand = new RelayCommand<YearlyArchiveRegisterRecord>(ViewDetail);
        }

        public async Task InitializeAsync()
        {
            if (_isInitialized)
            {
                return;
            }

            _isInitialized = true;
            await LoadYearsAsync();
            LoadImplementYears();
            await SearchAsync();
        }

        private async Task LoadYearsAsync()
        {
            try
            {
                var yearsList = await _archiveRegisterService.GetExistingYearsAsync();

                Years.Clear();
                Years.Add("全部年份");
                foreach (var y in yearsList)
                {
                    Years.Add(y.ToString());
                }

                SelectedYear = Years.FirstOrDefault(x => x != "全部年份") ?? "全部年份";
            }
            catch (Exception ex)
            {
                _dialogService.ShowError($"加载年份失败：{ex.Message}");
            }
        }

        private void LoadImplementYears()
        {
            try
            {
                ImplementYears.Clear();
                ImplementYears.Add(ProjectFilterOptionFactory.AllImplementYearsOption);
                foreach (string year in ProjectFilterOptionFactory.ListImplementYears(_projectService))
                {
                    ImplementYears.Add(year);
                }

                if (!ImplementYears.Contains(_selectedImplementYear))
                {
                    SelectedImplementYear = ProjectFilterOptionFactory.AllImplementYearsOption;
                }
                else
                {
                    LoadProjectOptions();
                }
            }
            catch (Exception ex)
            {
                _dialogService.ShowError($"加载实施年度失败：{ex.Message}");
            }
        }

        private void LoadProjectOptions()
        {
            try
            {
                ProjectFilterOptionFactory.Reload(ProjectOptions, _projectService, SelectedImplementYear);
            }
            catch (Exception ex)
            {
                _dialogService.ShowError($"加载项目列表失败：{ex.Message}");
            }
        }

        private async Task SearchAsync()
        {
            try
            {
                int? year = int.TryParse(SelectedYear, out var y) ? y : null;
                int? status = SelectedStatusValue == -1 ? null : SelectedStatusValue;

                var results = await _archiveRegisterService.SearchRecordsAsync(
                    SearchKeyword?.Trim() ?? string.Empty,
                    year,
                    status,
                    SelectedProjectId);
                RegisterRecordImplementYearSupport.Apply(results, _projectService.GetAllProjects());

                SearchResults = new ObservableCollection<YearlyArchiveRegisterRecord>(results);
                SelectedResult = null;
            }
            catch (Exception ex)
            {
                _dialogService.ShowError($"查询失败：{ex.Message}");
            }
        }

        private async Task ResetAsync()
        {
            SearchKeyword = string.Empty;
            SelectedStatusValue = -1;
            SelectedYear = Years.FirstOrDefault(x => x != "全部年份") ?? "全部年份";
            SelectedImplementYear = ProjectFilterOptionFactory.AllImplementYearsOption;
            SelectedProjectId = null;

            await SearchAsync();
        }

        private void ViewDetail(YearlyArchiveRegisterRecord? record)
        {
            if (record == null)
            {
                return;
            }

            SelectedResult = record;
            ViewDetailRequested?.Invoke(record);
        }
    }
}
