using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using DocMgr.Models.Cabinets;
using DocMgr.Models.HardDiskMedia;
using DocMgr.Models.OpticalDiscMedia;
using DocMgr.Models.Projects;
using DocMgr.Models.SystemSettings;
using DocMgr.Models.YearlyArchive;
using DocMgr.Repositories.Interfaces;
using DocMgr.Services.Interfaces;

namespace DocMgr.Services.YearlyArchive
{
    /// <summary>
    /// 存量光盘直办立档服务。编目路径按年度/项目/资料/子项生成，盘上目录原样记入存储目录。
    /// </summary>
    public sealed class StockOpticalDiscDirectFilingService : IStockOpticalDiscDirectFilingService
    {
        private readonly IProjectService _projectService;
        private readonly IHardDiskMediaService _hardDiskMediaService;
        private readonly IArchiveRegisterService _archiveRegisterService;
        private readonly IArchiveRegisterRepository _archiveRegisterRepository;
        private readonly IArchiveFilingService _archiveFilingService;
        private readonly IArchiveFilingRepository _archiveFilingRepository;
        private readonly IArchiveFilingFactRepository _filingFactRepository;
        private readonly IStockDirectFilingYearProjectCatalog _yearProjectCatalog;

        public StockOpticalDiscDirectFilingService(
            IProjectService projectService,
            IHardDiskMediaService hardDiskMediaService,
            IArchiveRegisterService archiveRegisterService,
            IArchiveRegisterRepository archiveRegisterRepository,
            IArchiveFilingService archiveFilingService,
            IArchiveFilingRepository archiveFilingRepository,
            IArchiveFilingFactRepository filingFactRepository,
            IStockDirectFilingYearProjectCatalog yearProjectCatalog)
        {
            _projectService = projectService;
            _hardDiskMediaService = hardDiskMediaService;
            _archiveRegisterService = archiveRegisterService;
            _archiveRegisterRepository = archiveRegisterRepository;
            _archiveFilingService = archiveFilingService;
            _archiveFilingRepository = archiveFilingRepository;
            _filingFactRepository = filingFactRepository;
            _yearProjectCatalog = yearProjectCatalog;
        }

        /// <inheritdoc/>
        public StockOpticalDiscDirectoryScanResult ScanDirectory(string? rootPath)
            => StockOpticalDiscDirectFilingDirectorySupport.ScanRoot(rootPath);

        /// <inheritdoc/>
        public ProjectInfo? FindProject(string year, string projectName)
        {
            string normalizedYear = year?.Trim() ?? string.Empty;
            string normalizedName = projectName?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(normalizedYear) || string.IsNullOrWhiteSpace(normalizedName))
            {
                return null;
            }

            return _projectService.SearchProjects(normalizedYear, normalizedName)
                .FirstOrDefault(item =>
                    string.Equals(item.ImplementYear?.Trim(), normalizedYear, StringComparison.Ordinal)
                    && string.Equals(item.ProjectName?.Trim(), normalizedName, StringComparison.Ordinal));
        }

        /// <inheritdoc/>
        public IReadOnlyList<string> ListRegisteredYears()
            => _yearProjectCatalog.ListRegisteredYears();

        /// <inheritdoc/>
        public IReadOnlyList<string> ListRegisteredProjectNames(string year)
            => _yearProjectCatalog.ListRegisteredProjectNames(year);

        /// <inheritdoc/>
        public IReadOnlyList<ProjectInfo> ListProjectsByYear(string year)
            => _yearProjectCatalog.ListRegisteredProjects(year);

        /// <inheritdoc/>
        public async Task<int> CountExistingOpticalDiscBagsAsync(string projectName, string year)
        {
            var units = await _archiveFilingService.GetExistingElectronicUnitsForProjectAsync(projectName, year);
            return units.Count(unit => ArchiveFilingBusinessRules.IsOpticalDiscArchiveCarrierType(unit.StorageCarrierType));
        }

        /// <inheritdoc/>
        public Task<OpticalDiscMedium?> FindDiscByCodeAsync(string? discCode)
        {
            if (string.IsNullOrWhiteSpace(discCode))
            {
                return Task.FromResult<OpticalDiscMedium?>(null);
            }

            return _archiveFilingRepository.GetOpticalDiscMediumByCodeAsync(discCode.Trim());
        }

        /// <inheritdoc/>
        public Task<string?> RecommendDataSlotLocationAsync()
            => _hardDiskMediaService.AllocateNextDedicatedFullLocationAsync(CabinetHardDiskSlotCategoryAssignment.CategoryDataOpticalDisc);

        /// <inheritdoc/>
        public Task<IReadOnlyList<HardDiskMediaReturnTargetLocationOption>> GetDataSlotOptionsAsync()
            => _hardDiskMediaService.GetDedicatedTargetLocationOptionsAsync(CabinetHardDiskSlotCategoryAssignment.CategoryDataOpticalDisc);

        /// <inheritdoc/>
        public Task<string> ResolveDataFullLocationAsync(string? requestedLocation)
            => _hardDiskMediaService.ResolveDataInStockFullLocationAsync(
                requestedLocation,
                CabinetHardDiskSlotCategoryAssignment.CategoryDataOpticalDisc);

        /// <inheritdoc/>
        public Task<string> PeekNextElectronicArchiveNoAsync(string year)
            => _archiveFilingService.GenerateNextElectronicArchiveNoAsync(year);

        /// <inheritdoc/>
        public async Task<string> PeekNextFilingFactNoAsync()
        {
            int year = DateTime.Now.Year;
            string prefix = FilingFactNoSupport.BuildPrefix(ArchiveRegisterDomainValues.MediaKindElectronic, year);
            string? lastNo = await _filingFactRepository.GetLastFilingFactNoByPrefixAsync(prefix);
            int nextSequence = FilingFactNoSupport.ResolveNextSequence(lastNo, prefix);
            return FilingFactNoSupport.Build(ArchiveRegisterDomainValues.MediaKindElectronic, year, nextSequence);
        }

        /// <inheritdoc/>
        public async Task<StockOpticalDiscDirectFilingResult> CommitAsync(
            StockOpticalDiscDirectFilingRequest request,
            User? currentUser)
        {
            ArgumentNullException.ThrowIfNull(request);

            if (!ArchiveRegisterBusinessRules.IsArchiveAdminUser(currentUser))
            {
                return StockOpticalDiscDirectFilingResult.Fail("仅资料管理员可执行存量光盘直办立档。");
            }

            var errors = await CollectCommitErrorsAsync(request, currentUser);
            if (errors.Count > 0)
            {
                return StockOpticalDiscDirectFilingResult.Fail(string.Join(Environment.NewLine, errors));
            }

            try
            {
                string electronicNo = await _archiveFilingService.GenerateNextElectronicArchiveNoAsync(DateTime.Now.Year.ToString());
                string discCode = electronicNo;
                var existingDisc = await FindDiscByCodeAsync(discCode);
                if (existingDisc != null)
                {
                    return StockOpticalDiscDirectFilingResult.Fail($"电子袋号 [{discCode}] 已作为光盘编号登记，请稍后重试。");
                }

                var distinctProjects = request.Materials
                    .Select(material => EffectiveProjectName(material, request))
                    .Where(name => !string.IsNullOrWhiteSpace(name))
                    .Distinct(StringComparer.Ordinal)
                    .ToList();
                bool singleProject = distinctProjects.Count <= 1;
                var projectCache = new Dictionary<string, ProjectInfo>(StringComparer.Ordinal);
                string fullLocation = await _hardDiskMediaService.ResolveDataInStockFullLocationAsync(
                    request.StorageLocation,
                    CabinetHardDiskSlotCategoryAssignment.CategoryDataOpticalDisc);
                int existingBagCount = singleProject && distinctProjects.Count == 1
                    ? await CountExistingOpticalDiscBagsAsync(distinctProjects[0], request.Year.Trim())
                    : 0;
                var savedRecords = new List<YearlyArchiveRegisterRecord>();
                var pathByMediaItemId = new Dictionary<int, string>();

                foreach (var group in GroupMaterialsByProject(request))
                {
                    if (!projectCache.TryGetValue(group.ProjectName, out ProjectInfo? cachedProject))
                    {
                        cachedProject = RequireExistingProject(request.Year, group.ProjectName);
                        projectCache[group.ProjectName] = cachedProject;
                    }

                    ProjectInfo project = cachedProject;
                    var record = await CreateRegisterRecordAsync(request, project, currentUser, group.Materials);
                    await _archiveRegisterRepository.SaveOrUpdateRecordGraphAsync(record);
                    var persisted = await _archiveRegisterRepository.GetByFormNoWithDetailsAsync(record.FormNo)
                        ?? throw new InvalidOperationException($"保存建档记录 [{record.FormNo}] 后未能重新加载。");
                    savedRecords.Add(persisted);

                    var items = persisted.MediaEntries
                        .SelectMany(entry => entry.Items)
                        .OrderBy(item => item.Id)
                        .ToList();
                    var drafts = group.Materials
                        .SelectMany(material => material.Items.Select(item => (material.MaterialName, item)))
                        .ToList();
                    if (items.Count != drafts.Count)
                    {
                        throw new InvalidOperationException($"建档记录 [{persisted.FormNo}] 的子项数量与指派结果不一致。");
                    }

                    for (int index = 0; index < items.Count; index++)
                    {
                        if (!string.Equals(items[index].ContentDesc, drafts[index].item.ItemName.Trim(), StringComparison.Ordinal))
                        {
                            throw new InvalidOperationException($"建档记录 [{persisted.FormNo}] 的子项顺序与指派结果不一致。");
                        }

                        pathByMediaItemId[items[index].Id] = StockOpticalDiscDirectFilingDirectorySupport.BuildCatalogPath(
                            request.Year,
                            project.ProjectName,
                            drafts[index].MaterialName,
                            drafts[index].item.ItemName);
                    }
                }

                string operatorName = currentUser?.RealName?.Trim() ?? "资料管理员";
                string bagRemark = !singleProject
                    ? $"{ArchiveRegisterDomainValues.SourceTypeStockDirect}；含项目 {string.Join("、", distinctProjects)}。"
                    : existingBagCount > 0
                        ? $"{ArchiveRegisterDomainValues.SourceTypeStockDirect}；同项目第 {existingBagCount + 1} 袋。"
                        : ArchiveRegisterDomainValues.SourceTypeStockDirect;
                string contentSummary = !singleProject
                    ? string.Join("；", request.Materials.Select(item =>
                        $"{EffectiveProjectName(item, request)}/{item.MaterialName.Trim()}"))
                    : string.Join("；", request.Materials.Select(item => item.MaterialName.Trim()));
                string bagProjectName = singleProject && distinctProjects.Count == 1
                    ? distinctProjects[0]
                    : string.Empty;
                var mediaItemIds = pathByMediaItemId.Keys.ToList();

                var submission = new ElectronicArchiveSubmissionRequest
                {
                    ArchiveUnit = new YearlyElectronicArchiveUnit
                    {
                        ElectronicArchiveNo = electronicNo,
                        Year = DateTime.Now.Year.ToString(),
                        StorageCarrierType = ArchiveFilingBusinessRules.DefaultOpticalDiscBagCarrierType,
                        StoragePath = string.IsNullOrWhiteSpace(bagProjectName)
                            ? string.Join("\\", new[]
                            {
                                string.Empty,
                                ElectronicFilingStoragePathSupport.SanitizePathSegment(request.Year, "未知年度"),
                                string.Empty
                            })
                            : string.Join("\\", new[]
                            {
                                string.Empty,
                                ElectronicFilingStoragePathSupport.SanitizePathSegment(request.Year, "未知年度"),
                                ElectronicFilingStoragePathSupport.SanitizePathSegment(bagProjectName, "未知项目"),
                                string.Empty
                            }),
                        StorageLocation = fullLocation,
                        LinkedMediumCodes = string.Empty,
                        Disposition = ArchiveRegisterDomainValues.ElectronicDispositionRetain,
                        MediaCount = 1,
                        ContentSummary = contentSummary,
                        ArchivedBy = operatorName,
                        SourceType = ArchiveRegisterDomainValues.SourceTypeStockDirect,
                        SourceRecordKey = discCode,
                        Remarks = bagRemark
                    },
                    MediaItemIds = mediaItemIds,
                    FilingStoragePathByMediaItemId = pathByMediaItemId,
                    SubmissionMode = ElectronicArchiveSubmissionMode.RetainedOpticalDiscSingleNew,
                    IsRetainedHardDiskScenario = false,
                    RequiresFormatRetainedHardDisk = false,
                    IsOpticalDiscArchiveScenario = true,
                    IsStockOpticalDiscDirectFiling = true,
                    PreferredOpticalDiscCode = discCode,
                    FilingMode = "存量光盘直办"
                };

                var filingResult = await _archiveFilingService.SubmitNewElectronicArchiveUnitAsync(submission, currentUser);
                return new StockOpticalDiscDirectFilingResult
                {
                    Succeeded = true,
                    Message = existingBagCount > 0
                        ? $"已完成存量光盘直办立档（第 {existingBagCount + 1} 袋）。电子袋 [{filingResult.ElectronicArchiveNo}]，光盘编号与电子袋号相同，物理位置编号 [{fullLocation}]。"
                        : $"已完成存量光盘直办立档。电子袋 [{filingResult.ElectronicArchiveNo}]，光盘编号与电子袋号相同，物理位置编号 [{fullLocation}]。",
                    ElectronicArchiveNo = filingResult.ElectronicArchiveNo,
                    DiscCode = discCode,
                    StorageLocation = fullLocation,
                    FormNos = savedRecords.Select(item => item.FormNo).ToList()
                };
            }
            catch (Exception ex)
            {
                return StockOpticalDiscDirectFilingResult.Fail(ex.Message);
            }
        }

        /// <inheritdoc/>
        public async Task<IReadOnlyList<string>> CollectCommitErrorsAsync(
            StockOpticalDiscDirectFilingRequest request,
            User? currentUser)
        {
            ArgumentNullException.ThrowIfNull(request);

            var errors = new List<string>();
            if (!ArchiveRegisterBusinessRules.IsArchiveAdminUser(currentUser))
            {
                errors.Add("仅资料管理员可执行存量光盘直办立档。");
                return errors;
            }

            if (string.IsNullOrWhiteSpace(request.Year) || request.Year.Trim().Length != 4
                || !request.Year.Trim().All(char.IsDigit))
            {
                errors.Add("年度必须是四位数字。");
            }

            if (!request.AssignByYear && string.IsNullOrWhiteSpace(request.ProjectName))
            {
                errors.Add("项目名称不能为空。");
            }

            if (string.IsNullOrWhiteSpace(request.StorageLocation))
            {
                errors.Add("请推荐或选择年度数据光盘专用档口。");
            }
            else if (!ArchiveSlotLocationSupport.TryParseSlotLocation(request.StorageLocation, out _, out _, out _, out _)
                     || !ArchiveSlotLocationSupport.TryParseSequenceIndex(request.StorageLocation, out _))
            {
                errors.Add("数据档口必须是带档内序号的完整位置，请使用「推荐空位」或从列表选择后确认。");
            }

            var pageOptions = await _archiveRegisterService.GetPageDomainOptionsAsync();
            var allowedArchivePurposes = ArchiveRegisterDomainValues.FilterDirectFilingArchivePurposes(pageOptions.ArchivePurposes);
            if (string.IsNullOrWhiteSpace(request.ArchivePurpose))
            {
                errors.Add("库管模式不能为空。");
            }
            else if (ArchiveRegisterDomainValues.IsExternalEntrustedArchivePurpose(request.ArchivePurpose))
            {
                errors.Add(
                    $"直办立档不支持库管模式「{ArchiveRegisterDomainValues.ArchivePurposeExternalEntrusted}」。");
            }
            else if (!ArchiveRegisterBusinessRules.IsAllowedDomainValue(request.ArchivePurpose, allowedArchivePurposes))
            {
                errors.Add("请选择有效的库管模式。");
            }

            if ((request.AssignByFolder || request.AssignByProject || request.AssignByYear)
                && (request.ExcludedFolderCount > 0 || request.LooseFileCount > 0)
                && !request.IgnoredContentAcknowledged)
            {
                errors.Add(request.AssignByYear
                    ? "还有未纳入的子项或年度、项目、资料目录中的散文件。请纳入，或勾选确认忽略后再立档。"
                    : request.AssignByProject
                        ? "还有未纳入的子项或项目目录、资料目录中的散文件。请纳入，或勾选确认忽略后再立档。"
                        : "还有未纳入的文件夹或资料所属目录散文件。请纳入，或勾选确认忽略后再立档。");
            }

            if (request.AssignByExtension
                && (request.ExcludedExtensionCount > 0 || request.ExtensionlessFileCount > 0)
                && !request.IgnoredContentAcknowledged)
            {
                errors.Add("还有未纳入的后缀或无后缀文件。请纳入，或勾选确认忽略后再立档。");
            }

            if (request.Materials == null || request.Materials.Count == 0)
            {
                errors.Add(request.AssignByExtension
                    ? "请至少纳入一个后缀作为资料子项。"
                    : request.AssignByFolder
                        ? "请至少纳入一个文件夹作为资料子项。"
                        : request.AssignByProject || request.AssignByYear
                            ? "请至少纳入一个资料子项。"
                            : "请先扫描光盘目录。");
            }
            else if (request.Materials.Any(material => string.IsNullOrWhiteSpace(material.MaterialName)))
            {
                errors.Add("资料名称不能为空。");
            }
            else if (request.AssignByYear
                && request.Materials.Any(material => string.IsNullOrWhiteSpace(EffectiveProjectName(material, request))))
            {
                errors.Add("项目名称不能为空。");
            }
            else if (request.Materials.Any(material => material.Items == null || material.Items.Count == 0))
            {
                errors.Add("存在没有子项的资料名称。");
            }
            else
            {
                var catalogPaths = new List<string>();
                foreach (var material in request.Materials)
                {
                    string projectName = EffectiveProjectName(material, request);
                    var itemNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var item in material.Items)
                    {
                        string prefix = request.AssignByYear
                            ? $"项目「{projectName}」资料「{material.MaterialName}」子项「{item.ItemName}」"
                            : $"资料「{material.MaterialName}」子项「{item.ItemName}」";
                        if (string.IsNullOrWhiteSpace(item.ItemName))
                        {
                            errors.Add($"{prefix}：子项名称不能为空。");
                        }
                        else if (!itemNames.Add(item.ItemName.Trim()))
                        {
                            errors.Add(request.AssignByYear
                                ? $"项目「{projectName}」资料「{material.MaterialName.Trim()}」下子项名称「{item.ItemName.Trim()}」重复。"
                                : $"资料「{material.MaterialName.Trim()}」下子项名称「{item.ItemName.Trim()}」重复。");
                        }

                        catalogPaths.Add(StockOpticalDiscDirectFilingDirectorySupport.BuildCatalogPath(
                            request.Year,
                            projectName,
                            material.MaterialName,
                            item.ItemName));

                        string confidential = ArchiveRegisterDomainValues.NormalizeConfidentialLevel(item.ConfidentialLevel);
                        if (!ArchiveRegisterBusinessRules.IsAllowedDomainValue(confidential, pageOptions.ConfidentialLevels))
                        {
                            errors.Add($"{prefix}：请选择有效的密级。");
                        }

                        if (!ArchiveRegisterBusinessRules.IsAllowedDomainValue(item.MaterialCategory, pageOptions.ElectronicMaterialCategories))
                        {
                            errors.Add($"{prefix}：请选择有效的资料类型。");
                        }
                        else
                        {
                            IReadOnlyList<string> subCategoryOptions = ResolveElectronicSubCategoryOptions(
                                pageOptions,
                                item.MaterialCategory);
                            if (!ArchiveRegisterBusinessRules.IsAllowedDomainValue(item.SubCategory, subCategoryOptions))
                            {
                                errors.Add($"{prefix}：请选择与资料类型匹配的所属子类。");
                            }
                        }

                        string itemSourceType = ResolveItemSourceType(item, request);
                        if (!string.Equals(itemSourceType, ArchiveRegisterDomainValues.SourceTypeInternal, StringComparison.Ordinal)
                            && !ArchiveRegisterBusinessRules.IsExternalSourceType(itemSourceType))
                        {
                            errors.Add($"{prefix}：资料来源须为「内部」或「外来」。");
                        }

                        if (string.IsNullOrWhiteSpace(ResolveItemProvideUnit(item, request)))
                        {
                            errors.Add($"{prefix}：提供单位不能为空。");
                        }

                        var mappedEntries = (item.Entries ?? Array.Empty<ElectronicMediaContentScanEntry>())
                            .Select(entry => new YearlyArchiveRegisterElectronicMediaItemEntry
                            {
                                EntryKind = entry.EntryKind,
                                EntryName = entry.EntryName
                            })
                            .ToList();
                        errors.AddRange(ElectronicMediaItemSupport.CollectDataOrganizationEntryErrors(
                            item.DataOrganizationForm,
                            mappedEntries,
                            prefix,
                            requireEntries: true));
                    }
                }

                if (catalogPaths.Distinct(StringComparer.OrdinalIgnoreCase).Count() != catalogPaths.Count)
                {
                    errors.Add("编目路径重复，请调整资料名称或子项名称。");
                }
            }

            AppendMissingProjectErrors(request, errors);
            return errors;
        }

        /// <summary>
        /// 拟立档资料所属项目必须已在项目信息中。本业务不新建项目。
        /// </summary>
        private void AppendMissingProjectErrors(StockOpticalDiscDirectFilingRequest request, List<string> errors)
        {
            string year = request.Year?.Trim() ?? string.Empty;
            if (year.Length != 4 || !year.All(char.IsDigit) || request.Materials == null)
            {
                return;
            }

            var missing = request.Materials
                .Select(material => EffectiveProjectName(material, request))
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .Distinct(StringComparer.Ordinal)
                .Where(name => FindProject(year, name) == null)
                .ToList();
            if (missing.Count == 0)
            {
                return;
            }

            string names = string.Join("、", missing.Select(name => $"「{name}」"));
            errors.Add(
                $"项目信息中没有实施年度 {year} 的项目：{names}。请先在「项目信息」中登记后再立档，本操作不会新建项目。");
        }

        private static string EffectiveProjectName(
            StockOpticalDiscMaterialDraft material,
            StockOpticalDiscDirectFilingRequest request)
        {
            return string.IsNullOrWhiteSpace(material.ProjectName)
                ? request.ProjectName?.Trim() ?? string.Empty
                : material.ProjectName.Trim();
        }

        private static List<OpticalDiscProjectGroup> GroupMaterialsByProject(StockOpticalDiscDirectFilingRequest request)
        {
            var groups = new List<OpticalDiscProjectGroup>();
            foreach (StockOpticalDiscMaterialDraft material in request.Materials)
            {
                string projectName = EffectiveProjectName(material, request);
                OpticalDiscProjectGroup? group = groups.FirstOrDefault(item =>
                    string.Equals(item.ProjectName, projectName, StringComparison.Ordinal));
                if (group == null)
                {
                    group = new OpticalDiscProjectGroup(projectName);
                    groups.Add(group);
                }

                group.Materials.Add(material);
            }

            return groups;
        }

        private ProjectInfo RequireExistingProject(string year, string projectName)
        {
            return FindProject(year, projectName)
                ?? throw new InvalidOperationException(
                    $"项目信息中没有实施年度 {year.Trim()}、项目名称「{projectName.Trim()}」的项目。存量光盘直办立档不会新建项目。");
        }

        private async Task<YearlyArchiveRegisterRecord> CreateRegisterRecordAsync(
            StockOpticalDiscDirectFilingRequest request,
            ProjectInfo project,
            User? currentUser,
            IReadOnlyList<StockOpticalDiscMaterialDraft> materials)
        {
            DateTime archiveYearDate = ResolveArchiveYearDate(request.Year);
            string formNo = await _archiveRegisterService.GenerateNextFormNoAsync();
            string operatorName = currentUser?.RealName?.Trim() ?? string.Empty;

            var media = new YearlyArchiveRegisterMedia
            {
                MediaKind = ArchiveRegisterDomainValues.MediaKindElectronic,
                MediaType = ArchiveRegisterDomainValues.ElectronicMediaTypeOpticalDisc,
                MediaCount = 1,
                Disposition = ArchiveRegisterDomainValues.ElectronicDispositionRetain,
                IsBorrowedHardDisk = false
            };

            int sortOrder = 1;
            foreach (StockOpticalDiscMaterialDraft materialDraft in materials)
            {
                var material = new YearlyArchiveRegisterMaterial
                {
                    SortOrder = sortOrder++,
                    MaterialName = materialDraft.MaterialName.Trim(),
                    MediaEntry = media
                };

                foreach (StockOpticalDiscItemDraft item in materialDraft.Items)
                {
                    string confidential = ArchiveRegisterDomainValues.NormalizeConfidentialLevel(item.ConfidentialLevel);
                    if (string.IsNullOrWhiteSpace(confidential))
                    {
                        confidential = ArchiveRegisterDomainValues.ConfidentialLevelDefault;
                    }

                    var mediaItem = new YearlyArchiveRegisterMediaItem
                    {
                        ContentDesc = item.ItemName.Trim(),
                        ContentCount = 1,
                        StoragePath = item.StoragePath?.Trim() ?? item.FullPath,
                        ConfidentialLevel = confidential,
                        SourceType = ResolveItemSourceType(item, request),
                        ProvideUnit = ResolveItemProvideUnit(item, request),
                        RegisterMaterial = material,
                        MediaEntry = media,
                        ElectronicDetail = new YearlyArchiveRegisterElectronicMediaItemDetail
                        {
                            MaterialCategory = string.IsNullOrWhiteSpace(item.MaterialCategory)
                                ? ArchiveRegisterDomainValues.ElectronicMaterialCategoryData
                                : item.MaterialCategory.Trim(),
                            SubCategory = string.IsNullOrWhiteSpace(item.SubCategory)
                                ? ArchiveRegisterDomainValues.DefaultStockDirectSubCategory
                                : item.SubCategory.Trim(),
                            DataOrganizationForm = item.DataOrganizationForm,
                            DataSizeMb = item.DataSizeMb,
                            Entries = item.Entries.Select((entry, index) => new YearlyArchiveRegisterElectronicMediaItemEntry
                            {
                                EntryKind = entry.EntryKind,
                                EntryName = entry.EntryName,
                                SizeMb = entry.SizeMb,
                                CreatedAt = entry.CreatedAt,
                                ModifiedAt = entry.ModifiedAt,
                                SortOrder = index + 1
                            }).ToList()
                        }
                    };
                    material.Items.Add(mediaItem);
                    media.Items.Add(mediaItem);
                }

                media.Materials.Add(material);
            }

            return new YearlyArchiveRegisterRecord
            {
                FormNo = formNo,
                Status = YearlyArchiveRegisterRecord.Completed,
                CreatedDate = archiveYearDate,
                ApplicantDate = archiveYearDate,
                ProjectId = project.Id,
                ProjectName = project.ProjectName,
                MaterialName = ArchiveRegisterMaterialSummarySupport.Build([media]),
                ArchivePurpose = string.IsNullOrWhiteSpace(request.ArchivePurpose)
                    ? ArchiveOutboundDomainValues.ArchivePurposeLongTermStorage
                    : request.ArchivePurpose.Trim(),
                ProofMaterialNote = ArchiveRegisterDomainValues.ProofMaterialNoneText,
                ApplicantName = operatorName,
                ApplicantDept = currentUser?.Department?.Trim() ?? "资料室",
                Administrator = operatorName,
                AdminDate = DateTime.Now.Date,
                MediaEntries = [media]
            };
        }

        private static string ResolveItemSourceType(
            StockOpticalDiscItemDraft item,
            StockOpticalDiscDirectFilingRequest request)
        {
            string sourceType = string.IsNullOrWhiteSpace(item.SourceType)
                ? request.SourceType?.Trim() ?? string.Empty
                : item.SourceType.Trim();
            return string.IsNullOrWhiteSpace(sourceType)
                ? ArchiveRegisterDomainValues.SourceTypeInternal
                : sourceType;
        }

        private static string ResolveItemProvideUnit(
            StockOpticalDiscItemDraft item,
            StockOpticalDiscDirectFilingRequest request)
        {
            string provideUnit = string.IsNullOrWhiteSpace(item.ProvideUnit)
                ? request.ProvideUnit?.Trim() ?? string.Empty
                : item.ProvideUnit.Trim();

            string sourceType = ResolveItemSourceType(item, request);
            if (!ArchiveRegisterBusinessRules.IsExternalSourceType(sourceType))
            {
                return string.IsNullOrWhiteSpace(provideUnit)
                    ? ArchiveRegisterDomainValues.ProvideUnitArchiveRoom
                    : provideUnit;
            }

            return provideUnit;
        }

        private static DateTime ResolveArchiveYearDate(string year)
        {
            if (!int.TryParse(year.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int parsed)
                || parsed < 1900
                || parsed > 2100)
            {
                return DateTime.Now;
            }

            return new DateTime(parsed, 12, 31);
        }

        private static IReadOnlyList<string> ResolveElectronicSubCategoryOptions(
            ArchiveRegisterPageDomainOptions pageOptions,
            string? materialCategory)
        {
            if (string.Equals(materialCategory, ArchiveRegisterDomainValues.ElectronicMaterialCategoryDocument, StringComparison.Ordinal))
            {
                return pageOptions.ElectronicDocumentSubCategories;
            }

            if (string.Equals(materialCategory, ArchiveRegisterDomainValues.ElectronicMaterialCategoryData, StringComparison.Ordinal))
            {
                return pageOptions.ElectronicDataSubCategories;
            }

            if (string.Equals(materialCategory, ArchiveRegisterDomainValues.ElectronicMaterialCategorySoftware, StringComparison.Ordinal))
            {
                return pageOptions.ElectronicSoftwareSubCategories;
            }

            return Array.Empty<string>();
        }

        private sealed class OpticalDiscProjectGroup
        {
            public OpticalDiscProjectGroup(string projectName)
            {
                ProjectName = projectName;
            }

            public string ProjectName { get; }

            public List<StockOpticalDiscMaterialDraft> Materials { get; } = new();
        }
    }
}
