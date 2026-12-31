using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using DocMgr.Models.Cabinets;
using DocMgr.Models.HardDiskMedia;
using DocMgr.Models.Projects;
using DocMgr.Models.SystemSettings;
using DocMgr.Models.YearlyArchive;
using DocMgr.Repositories.Interfaces;
using DocMgr.Services.Interfaces;

namespace DocMgr.Services.YearlyArchive
{
    /// <summary>
    /// 存量硬盘直办立档服务。
    /// </summary>
    public sealed class StockHardDiskDirectFilingService : IStockHardDiskDirectFilingService
    {
        private readonly IProjectService _projectService;
        private readonly IHardDiskMediaService _hardDiskMediaService;
        private readonly IArchiveRegisterService _archiveRegisterService;
        private readonly IArchiveRegisterRepository _archiveRegisterRepository;
        private readonly IArchiveFilingService _archiveFilingService;
        private readonly IArchiveFilingFactRepository _filingFactRepository;
        private readonly IStockDirectFilingYearProjectCatalog _yearProjectCatalog;

        public StockHardDiskDirectFilingService(
            IProjectService projectService,
            IHardDiskMediaService hardDiskMediaService,
            IArchiveRegisterService archiveRegisterService,
            IArchiveRegisterRepository archiveRegisterRepository,
            IArchiveFilingService archiveFilingService,
            IArchiveFilingFactRepository filingFactRepository,
            IStockDirectFilingYearProjectCatalog yearProjectCatalog)
        {
            _projectService = projectService;
            _hardDiskMediaService = hardDiskMediaService;
            _archiveRegisterService = archiveRegisterService;
            _archiveRegisterRepository = archiveRegisterRepository;
            _archiveFilingService = archiveFilingService;
            _filingFactRepository = filingFactRepository;
            _yearProjectCatalog = yearProjectCatalog;
        }

        /// <inheritdoc/>
        public StockHardDiskDirectoryScanResult ScanDirectory(string? rootPath)
            => StockHardDiskDirectFilingDirectorySupport.ScanRoot(rootPath);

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
        public void RegisterScannedProject(string year, string projectName)
            => EnsureProject(year, projectName, string.Empty);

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
        public async Task<int> CountExistingHardDiskBagsAsync(string projectName, string year)
        {
            var units = await _archiveFilingService.GetExistingElectronicUnitsForProjectAsync(projectName, year);
            return units.Count(unit => ArchiveFilingBusinessRules.IsHardDiskArchiveCarrierType(unit.StorageCarrierType));
        }

        /// <inheritdoc/>
        public Task<HardDiskMedium?> FindMediumBySerialNumberAsync(string? serialNumber)
        {
            if (string.IsNullOrWhiteSpace(serialNumber))
            {
                return Task.FromResult<HardDiskMedium?>(null);
            }

            return _hardDiskMediaService.FindRegisteredMediumBySerialNumberAsync(0, serialNumber.Trim());
        }

        /// <inheritdoc/>
        public Task<string?> RecommendDataSlotLocationAsync()
            => _hardDiskMediaService.AllocateNextDedicatedFullLocationAsync(CabinetHardDiskSlotCategoryAssignment.CategoryData);

        /// <inheritdoc/>
        public Task<IReadOnlyList<HardDiskMediaReturnTargetLocationOption>> GetDataSlotOptionsAsync()
            => _hardDiskMediaService.GetDedicatedTargetLocationOptionsAsync(CabinetHardDiskSlotCategoryAssignment.CategoryData);

        /// <inheritdoc/>
        public Task<string> ResolveDataFullLocationAsync(string? requestedLocation)
            => _hardDiskMediaService.ResolveDataInStockFullLocationAsync(requestedLocation);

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
        public async Task<StockHardDiskDirectFilingResult> CommitAsync(StockHardDiskDirectFilingRequest request, User? currentUser)
        {
            ArgumentNullException.ThrowIfNull(request);

            if (!ArchiveRegisterBusinessRules.IsArchiveAdminUser(currentUser))
            {
                return StockHardDiskDirectFilingResult.Fail("仅资料管理员可执行存量硬盘直办立档。");
            }

            var errors = await CollectCommitErrorsAsync(request, currentUser);
            if (errors.Count > 0)
            {
                return StockHardDiskDirectFilingResult.Fail(string.Join(Environment.NewLine, errors));
            }

            try
            {
                var projectGroups = ResolveProjectGroups(request);
                if (projectGroups.Count == 0)
                {
                    return StockHardDiskDirectFilingResult.Fail("未扫描到可立档的项目资料。");
                }

                HardDiskMedium medium = await EnsureHardDiskMediumAsync(request, currentUser);
                if (medium.Id > 0)
                {
                    var links = await _archiveFilingService.GetElectronicArchiveLinkInfosAsync([medium.Id]);
                    if (links.Count > 0)
                    {
                        return StockHardDiskDirectFilingResult.Fail(BuildAlreadyLinkedElectronicBagMessage(medium));
                    }
                }

                string fullLocation = ArchiveSlotLocationSupport.TryParseSequenceIndex(medium.Ledger?.StorageLocation, out _)
                    ? medium.Ledger!.StorageLocation.Trim()
                    : await _hardDiskMediaService.ResolveDataInStockFullLocationAsync(
                        string.IsNullOrWhiteSpace(medium.Ledger?.StorageLocation)
                            ? request.StorageLocation
                            : medium.Ledger.StorageLocation);
                var savedRecords = new List<YearlyArchiveRegisterRecord>();
                var pathByMediaItemId = new Dictionary<int, string>();

                foreach (var group in projectGroups)
                {
                    ProjectInfo project = EnsureProject(group.Year, group.ProjectName, projectGroups.Count == 1 ? request.ProjectCode : string.Empty);
                    var record = await CreateRegisterRecordAsync(request, project, currentUser, medium.DiskCode, group.Materials);
                    await _archiveRegisterRepository.SaveOrUpdateRecordGraphAsync(record);
                    var persisted = await _archiveRegisterRepository.GetByFormNoWithDetailsAsync(record.FormNo)
                        ?? throw new InvalidOperationException($"保存建档记录 [{record.FormNo}] 后未能重新加载。");
                    savedRecords.Add(persisted);

                    var items = persisted.MediaEntries
                        .SelectMany(entry => entry.Items)
                        .OrderBy(item => item.Id)
                        .ToList();
                    var drafts = group.Materials.SelectMany(material => material.Items).ToList();
                    if (items.Count != drafts.Count)
                    {
                        throw new InvalidOperationException($"建档记录 [{persisted.FormNo}] 的子项数量与扫描结果不一致。");
                    }

                    for (int index = 0; index < items.Count; index++)
                    {
                        if (!string.Equals(items[index].ContentDesc, drafts[index].ItemName.Trim(), StringComparison.Ordinal))
                        {
                            throw new InvalidOperationException($"建档记录 [{persisted.FormNo}] 的子项顺序与扫描结果不一致。");
                        }

                        pathByMediaItemId[items[index].Id] = drafts[index].FilingStoragePath?.Trim()
                            ?? items[index].StoragePath;
                    }
                }

                string electronicNo = await _archiveFilingService.GenerateNextElectronicArchiveNoAsync(DateTime.Now.Year.ToString());
                string operatorName = currentUser?.RealName?.Trim() ?? "资料管理员";
                string bagRemark = projectGroups.Count > 1
                    ? $"{ArchiveRegisterDomainValues.SourceTypeStockDirect}；混装 {projectGroups.Count} 个项目。"
                    : ArchiveRegisterDomainValues.SourceTypeStockDirect;
                string contentSummary = string.Join("；", request.Materials.Select(item => item.MaterialName.Trim()));
                string storagePath = string.Join("；", projectGroups.Select(group => $"{group.Year}\\{group.ProjectName}"));
                var mediaItemIds = pathByMediaItemId.Keys.ToList();

                var submission = new ElectronicArchiveSubmissionRequest
                {
                    ArchiveUnit = new YearlyElectronicArchiveUnit
                    {
                        ElectronicArchiveNo = electronicNo,
                        Year = DateTime.Now.Year.ToString(),
                        StorageCarrierType = ArchiveFilingBusinessRules.DefaultElectronicBagCarrierType,
                        StoragePath = storagePath,
                        StorageLocation = fullLocation,
                        LinkedMediumCodes = medium.DiskCode.Trim(),
                        Disposition = ArchiveRegisterDomainValues.ElectronicDispositionRetain,
                        MediaCount = 1,
                        ContentSummary = contentSummary,
                        ArchivedBy = operatorName,
                        SourceType = ArchiveRegisterDomainValues.SourceTypeStockDirect,
                        SourceRecordKey = medium.DiskCode.Trim(),
                        Remarks = bagRemark
                    },
                    MediaItemIds = mediaItemIds,
                    FilingStoragePathByMediaItemId = pathByMediaItemId,
                    SubmissionMode = ElectronicArchiveSubmissionMode.RetainedHardDiskDirectNew,
                    IsRetainedHardDiskScenario = false,
                    RequiresFormatRetainedHardDisk = false,
                    FilingMode = ArchiveFilingBusinessRules.DirectRetainedHardDiskSourceOption
                };

                var filingResult = await _archiveFilingService.SubmitNewElectronicArchiveUnitAsync(submission, currentUser);

                return new StockHardDiskDirectFilingResult
                {
                    Succeeded = true,
                    Message = $"已完成存量直办立档。电子袋 [{filingResult.ElectronicArchiveNo}]，硬盘 [{medium.DiskCode}]，物理位置编号 [{fullLocation}]。",
                    ElectronicArchiveNo = filingResult.ElectronicArchiveNo,
                    DiskCode = medium.DiskCode,
                    StorageLocation = fullLocation,
                    FormNos = savedRecords.Select(item => item.FormNo).ToList()
                };
            }
            catch (Exception ex)
            {
                return StockHardDiskDirectFilingResult.Fail(ex.Message);
            }
        }

        /// <inheritdoc/>
        public async Task<IReadOnlyList<string>> CollectCommitErrorsAsync(
            StockHardDiskDirectFilingRequest request,
            User? currentUser)
        {
            ArgumentNullException.ThrowIfNull(request);

            var errors = new List<string>();
            if (!ArchiveRegisterBusinessRules.IsArchiveAdminUser(currentUser))
            {
                errors.Add("仅资料管理员可执行存量硬盘直办立档。");
                return errors;
            }

            if (string.IsNullOrWhiteSpace(request.Year) || request.Year.Trim().Length != 4
                || !request.Year.Trim().All(char.IsDigit))
            {
                errors.Add("年度必须是四位数字。");
            }

            if (string.IsNullOrWhiteSpace(request.ProjectName))
            {
                errors.Add("项目名称不能为空。");
            }

            if (string.IsNullOrWhiteSpace(request.DiskCode))
            {
                errors.Add("请填写或生成硬盘编号。");
            }

            if (string.IsNullOrWhiteSpace(request.SerialNumber))
            {
                errors.Add("请读取或填写硬盘序列号。");
            }

            if (string.IsNullOrWhiteSpace(request.DiskType))
            {
                errors.Add("请选择或填写硬盘类型。");
            }

            if (string.IsNullOrWhiteSpace(request.Brand))
            {
                errors.Add("请选择或填写硬盘品牌。");
            }

            if (string.IsNullOrWhiteSpace(request.InterfaceType))
            {
                errors.Add("请选择或填写接口类型。");
            }

            if (string.IsNullOrWhiteSpace(request.Capacity)
                || ElectronicMediaCapacitySupport.ParseCapacityTextToMb(request.Capacity) <= 0)
            {
                errors.Add("请填写有效的硬盘容量。");
            }

            if (!request.FactoryDate.HasValue)
            {
                errors.Add("请选择或确认出厂日期（读取本机硬盘后若未能解析，请手工补全）。");
            }

            if (string.IsNullOrWhiteSpace(request.StorageLocation))
            {
                errors.Add("请推荐或选择年度数据硬盘专用档口。");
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

            if (request.Materials == null || request.Materials.Count == 0)
            {
                errors.Add("请先扫描硬盘目录并确认资料明细。");
            }
            else
            {
                if (!ProjectCardMatchesPreview(request, out string consistencyError))
                {
                    errors.Add(consistencyError);
                }

                if (request.Materials.Any(material => material.Items == null || material.Items.Count == 0))
                {
                    errors.Add("存在没有子项的资料名称，请检查目录或从预览中删除。");
                }
                else
                {
                    foreach (var material in request.Materials)
                    {
                        foreach (var item in material.Items)
                        {
                            string prefix = $"资料「{material.MaterialName}」子项「{item.ItemName}」";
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
                }
            }

            if (!string.IsNullOrWhiteSpace(request.SerialNumber))
            {
                var existing = await FindMediumBySerialNumberAsync(request.SerialNumber);
                if (existing != null)
                {
                    if (HardDiskMedium.IsTerminalUnavailableStatus(existing.Ledger?.MediaStatus))
                    {
                        errors.Add($"硬盘 [{existing.DiskCode}] 当前状态为 {existing.Ledger?.MediaStatus}，不能直办立档。");
                    }
                    else
                    {
                        bool isBlank = string.Equals(existing.Ledger?.MediaStatus, HardDiskMedium.StatusInStockBlank, StringComparison.Ordinal)
                            || string.Equals(existing.Ledger?.MediaNature, HardDiskMedium.NatureBlank, StringComparison.Ordinal);
                        bool isUnlinkedData = string.Equals(existing.Ledger?.MediaStatus, HardDiskMedium.StatusInStockData, StringComparison.Ordinal);
                        if (!isBlank && !isUnlinkedData)
                        {
                            errors.Add($"序列号已登记为硬盘 [{existing.DiskCode}]，当前状态 [{existing.Ledger?.MediaStatus}]，不能用于存量直办。");
                        }
                        else if (!string.IsNullOrWhiteSpace(request.DiskCode)
                                 && !string.Equals(existing.DiskCode.Trim(), request.DiskCode.Trim(), StringComparison.Ordinal))
                        {
                            errors.Add($"序列号已对应库内硬盘 [{existing.DiskCode}]，请使用该编号。");
                        }
                        else if (existing.Id > 0)
                        {
                            var links = await _archiveFilingService.GetElectronicArchiveLinkInfosAsync([existing.Id]);
                            if (links.Count > 0)
                            {
                                errors.Add(BuildAlreadyLinkedElectronicBagMessage(existing));
                            }
                        }
                    }
                }
            }

            return errors;
        }

        private static string BuildAlreadyLinkedElectronicBagMessage(HardDiskMedium medium)
        {
            string diskCode = medium.DiskCode?.Trim() ?? string.Empty;
            string serial = string.IsNullOrWhiteSpace(medium.SerialNumber)
                ? "（序列号未登记）"
                : $"（序列号 [{medium.SerialNumber.Trim()}]）";
            return $"硬盘 [{diskCode}]{serial} 已关联电子立档袋，不能再次直办立档。";
        }

        private ProjectInfo EnsureProject(string year, string projectName, string? projectCode)
        {
            var existing = FindProject(year, projectName);
            if (existing != null)
            {
                return existing;
            }

            var project = new ProjectInfo
            {
                ProjectName = projectName.Trim(),
                ProjectCode = projectCode?.Trim() ?? string.Empty,
                ImplementYear = year.Trim(),
                Remark = ArchiveRegisterDomainValues.SourceTypeStockDirect
            };
            _projectService.AddProject(project);
            return FindProject(year, projectName)
                ?? throw new InvalidOperationException("新建项目后未能读取到项目信息。");
        }

        private static List<StockProjectGroup> ResolveProjectGroups(StockHardDiskDirectFilingRequest request)
        {
            var groups = new List<StockProjectGroup>();
            foreach (var material in request.Materials)
            {
                string year = string.IsNullOrWhiteSpace(material.Year) ? request.Year.Trim() : material.Year.Trim();
                string name = string.IsNullOrWhiteSpace(material.ProjectName) ? request.ProjectName.Trim() : material.ProjectName.Trim();
                StockProjectGroup? group = groups.FirstOrDefault(item =>
                    string.Equals(item.Year, year, StringComparison.Ordinal)
                    && string.Equals(item.ProjectName, name, StringComparison.Ordinal));
                if (group == null)
                {
                    group = new StockProjectGroup(year, name);
                    groups.Add(group);
                }

                group.Materials.Add(material);
            }

            return groups;
        }

        /// <summary>
        /// 目录扫描卡片中的年度、项目须与扫描预览还原出的项目信息一致。
        /// </summary>
        private static bool ProjectCardMatchesPreview(StockHardDiskDirectFilingRequest request, out string error)
        {
            error = string.Empty;
            if (!StockHardDiskDirectFilingDirectorySupport.TryDescribeDirectoryCardProject(
                    request.Materials,
                    out string previewYear,
                    out string previewProject,
                    out IReadOnlyList<string> projectLabels))
            {
                return true;
            }

            string cardYear = request.Year?.Trim() ?? string.Empty;
            string cardProject = request.ProjectName?.Trim() ?? string.Empty;
            if (string.Equals(cardYear, previewYear, StringComparison.Ordinal)
                && string.Equals(cardProject, previewProject, StringComparison.Ordinal))
            {
                return true;
            }

            string previewText = projectLabels.Count == 1
                ? $"{previewYear} / {previewProject}"
                : string.Join("、", projectLabels);
            error = $"目录扫描中的年度、项目与扫描预览不一致。目录扫描为「{cardYear} / {cardProject}」，扫描预览为「{previewText}」。请改回与扫描预览一致后再确认立档。";
            return false;
        }

        private sealed class StockProjectGroup
        {
            public StockProjectGroup(string year, string projectName, List<StockHardDiskMaterialDraft>? materials = null)
            {
                Year = year;
                ProjectName = projectName;
                Materials = materials ?? new List<StockHardDiskMaterialDraft>();
            }

            public string Year { get; }

            public string ProjectName { get; }

            public List<StockHardDiskMaterialDraft> Materials { get; }
        }

        private async Task<HardDiskMedium> EnsureHardDiskMediumAsync(StockHardDiskDirectFilingRequest request, User? currentUser)
        {
            var existing = await FindMediumBySerialNumberAsync(request.SerialNumber);
            if (existing != null)
            {
                if (HardDiskMedium.IsTerminalUnavailableStatus(existing.Ledger?.MediaStatus))
                {
                    throw new InvalidOperationException($"硬盘 [{existing.DiskCode}] 当前状态为 {existing.Ledger?.MediaStatus}，不能直办立档。");
                }

                bool isBlank = string.Equals(existing.Ledger?.MediaStatus, HardDiskMedium.StatusInStockBlank, StringComparison.Ordinal)
                    || string.Equals(existing.Ledger?.MediaNature, HardDiskMedium.NatureBlank, StringComparison.Ordinal);
                bool isUnlinkedData = string.Equals(existing.Ledger?.MediaStatus, HardDiskMedium.StatusInStockData, StringComparison.Ordinal);
                if (!isBlank && !isUnlinkedData)
                {
                    throw new InvalidOperationException(
                        $"序列号 [{request.SerialNumber.Trim()}] 已登记为硬盘 [{existing.DiskCode}]，当前状态 [{existing.Ledger?.MediaStatus}]，不能用于存量直办。");
                }

                if (!string.Equals(existing.DiskCode.Trim(), request.DiskCode.Trim(), StringComparison.Ordinal)
                    && !string.IsNullOrWhiteSpace(request.DiskCode))
                {
                    throw new InvalidOperationException(
                        $"序列号已对应库内硬盘 [{existing.DiskCode}]，请使用该编号，不要另编 [{request.DiskCode.Trim()}]。");
                }

                string assetNumber = request.AssetNumber?.Trim() ?? string.Empty;
                if (!string.IsNullOrWhiteSpace(assetNumber)
                    && string.IsNullOrWhiteSpace(existing.AssetNumber))
                {
                    existing.AssetNumber = assetNumber;
                    await _hardDiskMediaService.SaveMediumAsync(existing, currentUser);
                }

                return existing;
            }

            var medium = new HardDiskMedium
            {
                DiskCode = request.DiskCode.Trim(),
                SerialNumber = request.SerialNumber.Trim(),
                AssetNumber = request.AssetNumber?.Trim() ?? string.Empty,
                DiskType = request.DiskType.Trim(),
                Brand = request.Brand.Trim(),
                Capacity = request.Capacity?.Trim() ?? string.Empty,
                InterfaceType = request.InterfaceType?.Trim() ?? string.Empty,
                FactoryDate = request.FactoryDate,
                RegistrationMethod = HardDiskMedium.RegistrationMethodArchive,
                RegisterPerson = currentUser?.RealName?.Trim() ?? string.Empty,
                RegisterDate = DateTime.Now,
                Remark = ArchiveRegisterDomainValues.SourceTypeStockDirect,
                Ledger = new HardDiskLedger
                {
                    DiskCode = request.DiskCode.Trim(),
                    MediaStatus = HardDiskMedium.StatusInStockData,
                    MediaNature = HardDiskMedium.NatureDataCarrier,
                    StorageLocation = request.StorageLocation.Trim(),
                    HolderOrOrganization = "资料室",
                    NeedReturn = false,
                    RegisterPerson = currentUser?.RealName?.Trim() ?? string.Empty,
                    RegisterDate = DateTime.Now,
                    Remark = ArchiveRegisterDomainValues.SourceTypeStockDirect
                }
            };

            await _hardDiskMediaService.SaveMediumAsync(medium, currentUser);
            return await FindMediumBySerialNumberAsync(request.SerialNumber)
                ?? throw new InvalidOperationException("硬盘登记后未能读取到介质记录。");
        }

        private async Task<YearlyArchiveRegisterRecord> CreateRegisterRecordAsync(
            StockHardDiskDirectFilingRequest request,
            ProjectInfo project,
            User? currentUser,
            string diskCode,
            IReadOnlyList<StockHardDiskMaterialDraft> materials)
        {
            DateTime archiveYearDate = ResolveArchiveYearDate(project.ImplementYear);
            string formNo = await _archiveRegisterService.GenerateNextFormNoAsync();
            string operatorName = currentUser?.RealName?.Trim() ?? string.Empty;

            var media = new YearlyArchiveRegisterMedia
            {
                MediaKind = ArchiveRegisterDomainValues.MediaKindElectronic,
                MediaType = ArchiveRegisterDomainValues.ElectronicMediaTypeHardDisk,
                MediaCount = 1,
                Disposition = ArchiveRegisterDomainValues.ElectronicDispositionRetain,
                IsBorrowedHardDisk = false,
                BorrowedHardDiskCode = diskCode
            };

            int sortOrder = 1;
            foreach (StockHardDiskMaterialDraft materialDraft in materials)
            {
                var material = new YearlyArchiveRegisterMaterial
                {
                    SortOrder = sortOrder++,
                    MaterialName = materialDraft.MaterialName.Trim(),
                    MediaEntry = media
                };

                foreach (StockHardDiskItemDraft item in materialDraft.Items)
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
            StockHardDiskItemDraft item,
            StockHardDiskDirectFilingRequest request)
        {
            string sourceType = string.IsNullOrWhiteSpace(item.SourceType)
                ? request.SourceType?.Trim() ?? string.Empty
                : item.SourceType.Trim();
            return string.IsNullOrWhiteSpace(sourceType)
                ? ArchiveRegisterDomainValues.SourceTypeInternal
                : sourceType;
        }

        private static string ResolveItemProvideUnit(
            StockHardDiskItemDraft item,
            StockHardDiskDirectFilingRequest request)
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
    }
}
