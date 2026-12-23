using DocMgr.Models.ArchiveContainers;
using DocMgr.Models.Cabinets;
using DocMgr.Models.HistoryArchive;
using DocMgr.Models.OpticalDiscMedia;
using DocMgr.Repositories.Interfaces;
using DocMgr.Services.Interfaces;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace DocMgr.Services.YearlyArchive
{
    public partial class ArchiveFilingService : IArchiveFilingService
    {
        private static readonly Regex ArchiveSequenceNoRegex = new("^年度模拟-(\\d{4})-(\\d{3})$", RegexOptions.Compiled);
        private static readonly Regex ElectronicArchiveNoRegex = new("^年度电子-(\\d{4})-(\\d{3})$", RegexOptions.Compiled);
        private readonly IArchiveFilingRepository _archiveFilingRepository;
        private readonly ICabinetRepository _cabinetRepository;
        private readonly IHardDiskMediaService _hardDiskMediaService;
        private readonly IFilingFactWriter _filingFactWriter;
        private ElectronicArchiveSubmissionChangeTracker? _submissionChangeTracker;

        public ArchiveFilingService(
            IArchiveFilingRepository archiveFilingRepository,
            ICabinetRepository cabinetRepository,
            IHardDiskMediaService hardDiskMediaService,
            IFilingFactWriter filingFactWriter)
        {
            _archiveFilingRepository = archiveFilingRepository;
            _cabinetRepository = cabinetRepository;
            _hardDiskMediaService = hardDiskMediaService;
            _filingFactWriter = filingFactWriter;
        }

        public async Task<List<YearlyArchiveRegisterRecord>> GetPendingRecordsAsync(string? year = null)
        {
            return await _archiveFilingRepository.GetPendingRecordsAsync(ParseYear(year));
        }

        public async Task<List<YearlyArchiveRegisterRecord>> GetPendingSimulatedRecordsAsync(string? year = null)
        {
            return await _archiveFilingRepository.GetPendingSimulatedRecordsAsync(ParseYear(year));
        }

        public async Task<List<YearlyArchiveRegisterRecord>> GetPendingElectronicRecordsAsync(string? year = null)
        {
            return await _archiveFilingRepository.GetPendingElectronicRecordsAsync(ParseYear(year));
        }

        /// <summary>
        /// 待立档申请的申请年度，按创建日期年份去重，新年度在前。
        /// </summary>
        public Task<List<int>> GetPendingApplicationYearsAsync()
        {
            return _archiveFilingRepository.GetDistinctPendingCreatedYearsAsync();
        }

        public Task<int> GetFiledSimulatedRecordCountAsync(string? year = null)
        {
            return _archiveFilingRepository.GetFiledSimulatedRecordCountAsync(ParseYear(year));
        }

        public Task<int> GetFiledElectronicRecordCountAsync(string? year = null)
        {
            return _archiveFilingRepository.GetFiledElectronicRecordCountAsync(ParseYear(year));
        }

        public async Task<List<YearlyArchiveBox>> GetExistingBoxesForProjectAsync(string projectName, string year)
        {
            if (string.IsNullOrWhiteSpace(projectName) || string.IsNullOrWhiteSpace(year))
            {
                return new List<YearlyArchiveBox>();
            }

            var boxes = await _archiveFilingRepository.GetExistingBoxesForProjectAsync(projectName, year);

            return OrderContainersByCode(boxes);
        }

        public async Task<List<YearlyElectronicArchiveUnit>> GetExistingElectronicUnitsForProjectAsync(string projectName, string year)
        {
            if (string.IsNullOrWhiteSpace(projectName) || string.IsNullOrWhiteSpace(year))
            {
                return new List<YearlyElectronicArchiveUnit>();
            }

            var units = await _archiveFilingRepository.GetExistingElectronicUnitsForProjectAsync(projectName, year);

            return OrderContainersByCode(units);
        }

        /// <inheritdoc/>
        public Task<List<HardDiskAppendCandidate>> GetHardDiskAppendCandidatesAsync(
            int? projectId,
            string? projectName,
            string? implementYear)
        {
            return _archiveFilingRepository.GetHardDiskAppendCandidatesAsync(projectId, projectName, implementYear);
        }

        /// <inheritdoc/>
        public Task<YearlyElectronicArchiveUnit?> FindElectronicArchiveUnitAsync(int unitId)
        {
            if (unitId <= 0)
            {
                return Task.FromResult<YearlyElectronicArchiveUnit?>(null);
            }

            return _archiveFilingRepository.GetElectronicArchiveUnitWithDetailsAsync(unitId);
        }

        /// <inheritdoc/>
        public async Task EnsureOutboundArchiveAppendTargetAsync(int unitId, string projectName, string year, string diskCode)
        {
            YearlyElectronicArchiveUnit? unit = await FindElectronicArchiveUnitAsync(unitId);
            if (unit == null)
            {
                throw new InvalidOperationException("预定的并档硬盘袋已不存在，请重新选择。");
            }

            if (!string.Equals(unit.UnitLifecycleStatus?.Trim(), ArchiveContainerLifecycleStatus.InUse, StringComparison.Ordinal))
            {
                throw new InvalidOperationException($"电子袋 [{unit.ElectronicArchiveNo}] 已不在用，不能作为并档目标。");
            }

            if (!ArchiveFilingBusinessRules.IsHardDiskArchiveCarrierType(unit.StorageCarrierType)
                || string.IsNullOrWhiteSpace(unit.LinkedMediumCodes))
            {
                throw new InvalidOperationException($"电子袋 [{unit.ElectronicArchiveNo}] 不是在用硬盘袋，不能作为并档目标。");
            }

            if (!string.Equals(unit.LinkedMediumCodes.Trim(), diskCode?.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    $"电子袋 [{unit.ElectronicArchiveNo}] 当前硬盘为 [{unit.LinkedMediumCodes}]，与申请时的 [{diskCode}] 不一致，请重新选择。");
            }
        }

        /// <inheritdoc/>
        public async Task<string> DescribeHardDiskAvailableCapacityAsync(string? diskCode)
        {
            string code = diskCode?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(code))
            {
                return string.Empty;
            }

            HardDiskMedium? medium = await _archiveFilingRepository.GetHardDiskMediumByDiskCodeWithLedgerAsync(code);
            if (medium == null)
            {
                return "未找到该硬盘的容量登记";
            }

            string assetPrefix = string.IsNullOrWhiteSpace(medium.AssetNumber)
                ? string.Empty
                : $"资产编号：{medium.AssetNumber.Trim()}；";
            decimal totalMb = ElectronicMediaCapacitySupport.ParseCapacityTextToMb(medium.Capacity);
            if (totalMb <= 0)
            {
                return string.IsNullOrEmpty(assetPrefix) ? "未登记容量" : assetPrefix + "未登记容量";
            }

            List<YearlyElectronicArchiveUnitMediaItemLink> links = await _archiveFilingRepository
                .GetElectronicArchiveUnitMediaItemLinksByMediumCodeAsync(code);
            decimal usedMb = links.Sum(link => link.DataSizeMb);
            decimal availableMb = Math.Max(0, totalMb - usedMb);
            return $"{assetPrefix}可用容量 {FormatCapacityMbOrZero(availableMb)}（总容量 {ElectronicMediaCapacitySupport.FormatCapacityMb(totalMb)}，已占用 {FormatCapacityMbOrZero(usedMb)}）";
        }

        private static string FormatCapacityMbOrZero(decimal capacityMb) =>
            capacityMb <= 0 ? "0 MB" : ElectronicMediaCapacitySupport.FormatCapacityMb(capacityMb);

        public async Task<string> GenerateNextArchiveSequenceNoAsync(string year)
        {
            if (string.IsNullOrWhiteSpace(year)) year = DateTime.Now.Year.ToString();
            string prefix = $"年度模拟-{year}-";
            var lastBox = await _archiveFilingRepository.GetLastArchiveBoxByPrefixAsync(prefix);
            int nextSeq = 1;
            if (lastBox != null) { string parts = lastBox.ArchiveSequenceNo.Substring(prefix.Length); if (int.TryParse(parts, out int current)) nextSeq = current + 1; }
            return $"{prefix}{nextSeq:D3}";
        }

        public async Task<string> GenerateNextElectronicArchiveNoAsync(string year)
        {
            if (string.IsNullOrWhiteSpace(year))
            {
                year = DateTime.Now.Year.ToString();
            }

            string prefix = $"年度电子-{year}-";
            var lastUnit = await _archiveFilingRepository.GetLastElectronicUnitByPrefixAsync(prefix);

            int nextSeq = 1;
            if (lastUnit != null)
            {
                string parts = lastUnit.ElectronicArchiveNo.Substring(prefix.Length);
                if (int.TryParse(parts, out int current))
                {
                    nextSeq = current + 1;
                }
            }

            return $"{prefix}{nextSeq:D3}";
        }

        /// <inheritdoc/>
        public async Task<ElectronicArchiveSubmissionResult> SubmitNewElectronicArchiveUnitAsync(ElectronicArchiveSubmissionRequest request, User? currentUser)
        {
            ArgumentNullException.ThrowIfNull(request);
            ArgumentNullException.ThrowIfNull(request.ArchiveUnit);

            List<int> mediaItemIds = NormalizeElectronicSubmissionMediaItemIds(request.MediaItemIds);
            var (resolvedItemIds, mediaItems, mediaEntries) = await ResolveElectronicSubmissionAsync(request);
            mediaItemIds = resolvedItemIds;
            EnrichBorrowedHardDiskSubmissionAsync(request, mediaEntries);
            ValidateElectronicSubmissionRequest(request, mediaItemIds, mediaEntries, requireExistingUnitId: false);
            await EnsureOutboundArchiveFilingCarrierAsync(request, mediaEntries, releaseBlankHold: false);
            await ValidateCopySubmissionMediumCapacityAsync(request, mediaItems);

            var archiveUnit = CreateSubmissionArchiveUnit(request.ArchiveUnit, currentUser);
            ApplyOpticalDiscSingleArchiveRules(request, archiveUnit, mediaEntries);
            var records = mediaEntries
                .Select(item => item.RegisterRecord!)
                .DistinctBy(item => item.Id)
                .ToList();

            ValidateNewElectronicArchiveConstraints(
                archiveUnit,
                records,
                request.IsStockOpticalDiscDirectFiling);

            bool exists = await IsElectronicArchiveNoExistsAsync(archiveUnit.ElectronicArchiveNo);
            if (exists)
            {
                throw new InvalidOperationException($"编号 {archiveUnit.ElectronicArchiveNo} 已存在，请重新生成或手动修改。");
            }

            await using var transaction = await _archiveFilingRepository.BeginTransactionAsync();
            var changeTracker = new ElectronicArchiveSubmissionChangeTracker();
            _submissionChangeTracker = changeTracker;
            try
            {
                changeTracker.BeginSection("提交概要");
                changeTracker.AddLine($"立档方式：新建电子介质袋 / 模式 [{request.SubmissionMode}]");
                changeTracker.AddLine($"目标电子袋编号：{archiveUnit.ElectronicArchiveNo}");
                changeTracker.AddLine($"本次入袋明细数：{mediaItemIds.Count}");
                AppendRetainedHardDiskUsageSummary(changeTracker, request, archiveUnit);

                await PersistPendingExternalHardDiskAsync(request.PendingExternalHardDisk, currentUser);
                await EnsureOutboundArchiveFilingCarrierAsync(request, mediaEntries, releaseBlankHold: true);
                var borrowedHardDiskCandidate = await ResolveBorrowedHardDiskCandidateForSubmissionAsync(request, mediaEntries);
                await CreateElectronicArchiveUnitCoreAsync(
                    archiveUnit,
                    mediaItems,
                    request.FilingStoragePathByMediaItemId,
                    ResolveSubmissionMediumCode(request),
                    borrowedHardDiskCandidate,
                    currentUser,
                    request.PendingExternalHardDisk,
                    request.AutoNumberYear,
                    request.PreferredOpticalDiscCode);
                var filingMediaEntryIds = mediaEntries.Select(entry => entry.Id).ToList();
                await FinalizeRetainedHardDiskAfterSubmissionAsync(
                    request with { BorrowedHardDiskCandidate = borrowedHardDiskCandidate },
                    archiveUnit,
                    filingMediaEntryIds,
                    currentUser,
                    archiveUnit.ArchivedDate);
                await transaction.CommitAsync();
            }
            catch
            {
                await transaction.RollbackAsync();
                throw;
            }
            finally
            {
                _submissionChangeTracker = null;
            }

            return new ElectronicArchiveSubmissionResult(archiveUnit.ElectronicArchiveNo, mediaItemIds.Count, false, changeTracker.BuildReport());
        }

        /// <inheritdoc/>
        public async Task<ElectronicArchiveSubmissionResult> SubmitAppendElectronicArchiveUnitAsync(ElectronicArchiveSubmissionRequest request, User? currentUser)
        {
            ArgumentNullException.ThrowIfNull(request);
            ArgumentNullException.ThrowIfNull(request.ArchiveUnit);

            var (mediaItemIds, mediaItems, mediaEntries) = await ResolveElectronicSubmissionAsync(request);
            EnrichBorrowedHardDiskSubmissionAsync(request, mediaEntries);
            ValidateElectronicSubmissionRequest(request, mediaItemIds, mediaEntries, requireExistingUnitId: true);
            await EnsureOutboundArchiveFilingCarrierAsync(request, mediaEntries, releaseBlankHold: false);
            await ValidateCopySubmissionMediumCapacityAsync(request, mediaItems);

            var archiveUnit = CreateSubmissionArchiveUnit(request.ArchiveUnit, currentUser);
            ApplyOpticalDiscSingleArchiveRules(request, archiveUnit, mediaEntries);

            await using var transaction = await _archiveFilingRepository.BeginTransactionAsync();
            var changeTracker = new ElectronicArchiveSubmissionChangeTracker();
            _submissionChangeTracker = changeTracker;
            try
            {
                changeTracker.BeginSection("提交概要");
                changeTracker.AddLine($"立档方式：并入既有电子介质袋 / 模式 [{request.SubmissionMode}]");
                changeTracker.AddLine($"目标电子袋编号：{archiveUnit.ElectronicArchiveNo}");
                changeTracker.AddLine($"本次入袋明细数：{mediaItemIds.Count}");
                AppendRetainedHardDiskUsageSummary(changeTracker, request, archiveUnit);

                await PersistPendingExternalHardDiskAsync(request.PendingExternalHardDisk, currentUser);
                await EnsureOutboundArchiveFilingCarrierAsync(request, mediaEntries, releaseBlankHold: true);
                var borrowedHardDiskCandidate = await ResolveBorrowedHardDiskCandidateForSubmissionAsync(request, mediaEntries);
                await AppendToElectronicArchiveUnitCoreAsync(
                    request.ExistingElectronicArchiveUnitId!.Value,
                    archiveUnit,
                    mediaItems,
                    request.FilingStoragePathByMediaItemId,
                    ResolveSubmissionMediumCode(request),
                    borrowedHardDiskCandidate,
                    currentUser,
                    request.PendingExternalHardDisk);
                var appendFilingMediaEntryIds = mediaEntries.Select(entry => entry.Id).ToList();
                await FinalizeRetainedHardDiskAfterSubmissionAsync(
                    request with { BorrowedHardDiskCandidate = borrowedHardDiskCandidate },
                    archiveUnit,
                    appendFilingMediaEntryIds,
                    currentUser,
                    archiveUnit.ArchivedDate == default ? DateTime.Now : archiveUnit.ArchivedDate);
                await transaction.CommitAsync();
            }
            catch
            {
                await transaction.RollbackAsync();
                throw;
            }
            finally
            {
                _submissionChangeTracker = null;
            }

            return new ElectronicArchiveSubmissionResult(archiveUnit.ElectronicArchiveNo, mediaItemIds.Count, true, changeTracker.BuildReport());
        }

        private static void AppendRetainedHardDiskUsageSummary(
            ElectronicArchiveSubmissionChangeTracker changeTracker,
            ElectronicArchiveSubmissionRequest request,
            YearlyElectronicArchiveUnit archiveUnit)
        {
            ArgumentNullException.ThrowIfNull(changeTracker);
            ArgumentNullException.ThrowIfNull(request);
            ArgumentNullException.ThrowIfNull(archiveUnit);

            if (!request.IsRetainedHardDiskScenario)
            {
                return;
            }

            string borrowedDiskCode = request.BorrowedHardDiskCandidate?.DiskCode?.Trim() ?? string.Empty;
            string appendTargetLocation = string.IsNullOrWhiteSpace(request.AppendTargetStorageLocation)
                ? archiveUnit.StorageLocation?.Trim() ?? string.Empty
                : request.AppendTargetStorageLocation.Trim();
            string returnedLocation = ResolveBorrowedRetainedDiskReturnLocationDescription(request.BorrowedHardDiskCandidate);

            switch (request.SubmissionMode)
            {
                case ElectronicArchiveSubmissionMode.RetainedHardDiskAppendExistingHardDisk:
                    changeTracker.AddLine(
                        $"介质处置说明：登记介质来源为资料室借出硬盘 [{EmptyAsDash(borrowedDiskCode)}]；本次并档将资料拷贝并并入所选非空硬盘（目标档口：{EmptyAsDash(appendTargetLocation)}）；原借出硬盘后续将格式化并归还至 {returnedLocation}。");
                    if (!string.IsNullOrWhiteSpace(borrowedDiskCode))
                    {
                        changeTracker.AddLine(
                            $"归还与解锁说明：借出硬盘 [{borrowedDiskCode}] 将自动办理归还登记，完成格式化空盘归位，并解除 HardDiskRegisterLock 占用锁。"
                        );
                    }
                    break;
                case ElectronicArchiveSubmissionMode.RetainedHardDiskCopyToOpticalDisc:
                    changeTracker.AddLine(
                        $"介质处置说明：登记介质来源为资料室借出硬盘 [{EmptyAsDash(borrowedDiskCode)}]；本次将资料拷贝至光盘立档；原借出硬盘后续将格式化并归还至 {returnedLocation}。");
                    if (!string.IsNullOrWhiteSpace(borrowedDiskCode))
                    {
                        changeTracker.AddLine(
                            $"归还与解锁说明：借出硬盘 [{borrowedDiskCode}] 将自动办理归还登记，完成格式化空盘归位，并解除 HardDiskRegisterLock 占用锁。"
                        );
                    }
                    break;
                case ElectronicArchiveSubmissionMode.RetainedHardDiskDirectNew:
                    changeTracker.AddLine(
                        $"介质处置说明：登记介质来源为资料室借出硬盘 [{EmptyAsDash(borrowedDiskCode)}]；本次直接将该硬盘作为数据盘立档，不执行格式化归还。"
                    );
                    break;
                default:
                    if (request.RequiresFormatRetainedHardDisk)
                    {
                        changeTracker.AddLine(
                            $"介质处置说明：登记介质来源为资料室借出硬盘 [{EmptyAsDash(borrowedDiskCode)}]；立档完成后原借出硬盘将格式化并归还至 {returnedLocation}。"
                        );
                    }
                    break;
            }
        }

        private static string ResolveBorrowedRetainedDiskReturnLocationDescription(HardDiskMediaReturnCandidate? candidate)
        {
            if (candidate == null)
            {
                return "空白硬盘专用档口";
            }

            if (!string.IsNullOrWhiteSpace(candidate.OriginalLocation))
            {
                return $"原存放档口 [{candidate.OriginalLocation.Trim()}]";
            }

            if (!string.IsNullOrWhiteSpace(candidate.BorrowedLocation))
            {
                return $"借出时位置 [{candidate.BorrowedLocation.Trim()}]";
            }

            return "空白硬盘专用档口";
        }

        private static string EmptyAsDash(string value)
            => string.IsNullOrWhiteSpace(value) ? "—" : value;

        public async Task<int> GetBoxCountInCellAsync(string cabinetName, string side, int row, int col)
        {
            string slotKey = BuildArchiveSlotKey(cabinetName, side, row, col);
            if (string.IsNullOrWhiteSpace(slotKey))
            {
                return 0;
            }

            var occupiedSlotBoxCounts = await LoadOccupiedArchiveSlotBoxCountsAsync();
            return occupiedSlotBoxCounts.TryGetValue(slotKey, out int count)
                ? count
                : 0;
        }

        /// <inheritdoc/>
        public async Task<int> GetMinimumAvailableBoxSequenceInCellAsync(
            string cabinetName,
            string side,
            int row,
            int col,
            int? excludeBoxId = null)
        {
            var occupiedIndexes = await CollectOccupiedBoxSequenceIndexesInSlotAsync(
                cabinetName,
                side,
                row,
                col,
                excludeBoxId);
            return ArchiveSlotLocationSupport.ResolveMinimumAvailableSequence(occupiedIndexes);
        }

        /// <inheritdoc/>
        public async Task<int> GetElectronicUnitCountInCellAsync(string cabinetName, string side, int row, int col)
        {
            string slotCode = BuildElectronicUnitSlotCode(cabinetName, side, row, col);
            if (string.IsNullOrWhiteSpace(slotCode))
            {
                return 0;
            }

            string slotPrefix = slotCode + "-";
            return await _archiveFilingRepository.CountElectronicUnitsInSlotAsync(slotCode, slotPrefix);
        }

        public async Task<int> GetMinimumAvailableElectronicSequenceInCellAsync(
            string cabinetName,
            string side,
            int row,
            int col,
            int? excludeUnitId = null)
        {
            string slotCode = BuildElectronicUnitSlotCode(cabinetName, side, row, col);
            if (string.IsNullOrWhiteSpace(slotCode))
            {
                return 1;
            }

            string slotPrefix = slotCode + "-";
            var occupiedIndexes = await _archiveFilingRepository.GetElectronicUnitSequenceIndexesInSlotAsync(
                slotCode,
                slotPrefix,
                excludeUnitId);
            return ArchiveSlotLocationSupport.ResolveMinimumAvailableSequence(occupiedIndexes);
        }

        public async Task<IReadOnlyList<ArchiveBoxTargetLocationOption>> GetArchiveBoxTargetLocationOptionsAsync(
            string projectName,
            string year,
            string boxSpecification)
        {
            var enumeration = await EnumerateArchiveBoxLocationCandidatesAsync(projectName, year, boxSpecification);
            if (enumeration == null)
            {
                return Array.Empty<ArchiveBoxTargetLocationOption>();
            }

            return enumeration.AllCandidates
                .OrderBy(item => item.Priority)
                .ThenBy(item => CabinetSelectionSupport.GetTraditionalCabinetNameOrder(item.CabinetName))
                .ThenBy(item => item.CabinetName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(item => item.Side, StringComparer.OrdinalIgnoreCase)
                .ThenBy(item => item.Row)
                .ThenBy(item => item.Column)
                .Select(item => new ArchiveBoxTargetLocationOption
                {
                    // 注意：此处必须用可解析的档口键（如 甲A-1-2），供 IsSameSlot 匹配与下拉展示；
                    // 不能用内部 pipe 键 BuildArchiveSlotKey，否则选中项无法回填。
                    Location = ArchiveSlotLocationSupport.BuildSlotKey(item.CabinetName, item.Side, item.Row, item.Column),
                    CabinetName = item.CabinetName,
                    Side = item.Side,
                    Row = item.Row,
                    Column = item.Column,
                    ExistingBoxCount = item.ExistingCount,
                    Priority = item.Priority,
                    FitsCapacity = item.FitsCapacity
                })
                .ToList();
        }

        public async Task<ArchiveBoxLocationSuggestion?> SuggestArchiveBoxLocationAsync(string projectName, string year, string boxSpecification)
        {
            var enumeration = await EnumerateArchiveBoxLocationCandidatesAsync(projectName, year, boxSpecification);
            if (enumeration == null || enumeration.AllCandidates.Count == 0)
            {
                return null;
            }

            var selectedCandidate = enumeration.CapacityCandidates
                .OrderBy(item => item.Priority)
                .ThenBy(item => CabinetSelectionSupport.GetTraditionalCabinetNameOrder(item.CabinetName))
                .ThenBy(item => item.CabinetName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(item => item.Side, StringComparer.OrdinalIgnoreCase)
                .ThenBy(item => item.Row)
                .ThenBy(item => item.Column)
                .FirstOrDefault();

            string summarySuffix = string.Empty;
            if (string.IsNullOrWhiteSpace(selectedCandidate.CabinetName))
            {
                selectedCandidate = enumeration.AllCandidates
                    .OrderBy(item => item.Priority)
                    .ThenBy(item => item.ExistingCount)
                    .ThenBy(item => CabinetSelectionSupport.GetTraditionalCabinetNameOrder(item.CabinetName))
                    .ThenBy(item => item.CabinetName, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(item => item.Side, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(item => item.Row)
                    .ThenBy(item => item.Column)
                    .FirstOrDefault();
                summarySuffix = " 当前未找到严格满足容量规则的档口，已回退为占用最少的可用档口建议，请人工确认。";
            }

            if (string.IsNullOrWhiteSpace(selectedCandidate.CabinetName))
            {
                return null;
            }

            return new ArchiveBoxLocationSuggestion(
                selectedCandidate.CabinetName,
                selectedCandidate.Side,
                selectedCandidate.Row,
                selectedCandidate.Column,
                selectedCandidate.ExistingCount,
                selectedCandidate.SuggestedCode,
                selectedCandidate.Summary + summarySuffix);
        }

        private async Task<ArchiveBoxLocationCandidateEnumeration?> EnumerateArchiveBoxLocationCandidatesAsync(
            string projectName,
            string year,
            string boxSpecification)
        {
            if (string.IsNullOrWhiteSpace(boxSpecification))
            {
                return null;
            }

            string normalizedSpecification = NormalizeArchiveBoxSpecification(boxSpecification);
            var specificationLookup = (await _archiveFilingRepository.GetArchiveBoxSpecificationsAsync())
                .ToDictionary(item => item.Name, item => item, StringComparer.OrdinalIgnoreCase);
            EnsureDefaultArchiveBoxSpecifications(specificationLookup);

            var slotSpecificationLookup = (await _archiveFilingRepository.GetCabinetSlotSpecificationsAsync())
                .ToDictionary(item => item.CabinetTypeCode, item => item, StringComparer.OrdinalIgnoreCase);
            var specialRules = await _archiveFilingRepository.GetEnabledCabinetSlotSpecialRulesBySpecificationAsync(normalizedSpecification);
            var cabinets = (await _archiveFilingRepository.GetNonMagneticCabinetsAsync())
                .OrderBy(item => item.Type)
                .ThenBy(item => CabinetSelectionSupport.GetTraditionalCabinetNameOrder(item.Name))
                .ThenBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
            var archiveCategoryLookup = await _archiveFilingRepository.GetArchiveSlotCategoryLookupForCabinetsAsync(
                cabinets.Where(item => item.Type == CabinetType.Standard).Select(item => item.Id).ToList());
            var existingBoxes = await _archiveFilingRepository.GetExistingYearlyArchiveBoxesWithCabinetAsync();
            var occupiedSlotBoxCounts = await LoadOccupiedArchiveSlotBoxCountsAsync();
            var occupiedSlotSequenceIndexes = await LoadOccupiedArchiveSlotSequenceIndexesAsync();

            string normalizedProjectName = projectName?.Trim() ?? string.Empty;
            string normalizedYear = year?.Trim() ?? string.Empty;
            var sameYearSameProjectSlotKeys = existingBoxes
                .Where(item => string.Equals(item.Year, normalizedYear, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(item.ProjectName, normalizedProjectName, StringComparison.OrdinalIgnoreCase))
                .Select(item => TryBuildArchiveSlotKeyFromBoxCode(item.BoxLocationCode, out string slotKey) ? slotKey : string.Empty)
                .Where(key => !string.IsNullOrWhiteSpace(key))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            string sameYearLastProjectSlotKey = ResolveLatestSlotKey(existingBoxes
                .Where(item => string.Equals(item.Year, normalizedYear, StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(item.ProjectName, normalizedProjectName, StringComparison.OrdinalIgnoreCase)));
            string recentLastProjectSlotKey = ResolveLatestSlotKey(existingBoxes
                .Where(item => !string.Equals(item.ProjectName, normalizedProjectName, StringComparison.OrdinalIgnoreCase)));
            string firstFullyEmptyStackBottomSlotKey = existingBoxes.Count == 0
                ? ResolveFirstFullyEmptyStackBottomSlotKey(cabinets, occupiedSlotBoxCounts.Keys)
                : string.Empty;

            var allCandidates = new List<ArchiveBoxLocationCandidate>();
            var capacityCandidates = new List<ArchiveBoxLocationCandidate>();

            foreach (var cabinet in cabinets)
            {
                decimal slotWidth = ResolveSlotWidth(cabinet.Type, slotSpecificationLookup);

                var sides = cabinet.FaceCount > 1 ? new[] { "A", "B" } : new[] { "A" };
                for (int row = 1; row <= cabinet.LayerCount; row++)
                {
                    for (int column = 1; column <= cabinet.ColumnCount; column++)
                    {
                        foreach (var side in sides)
                        {
                            if (!TryResolvePlacementMode(cabinet.Name, side, row, column, normalizedSpecification, specialRules, out string placementMode))
                            {
                                continue;
                            }

                            if (!IsYearlyMaterialsSlotCandidate(cabinet, side, row, column, archiveCategoryLookup))
                            {
                                continue;
                            }

                            string currentSlotKey = BuildArchiveSlotKey(cabinet.Name, side, row, column);
                            var slotBoxes = existingBoxes
                                .Where(item => TryBuildArchiveSlotKeyFromBoxCode(item.BoxLocationCode, out string itemSlotKey)
                                    && string.Equals(itemSlotKey, currentSlotKey, StringComparison.OrdinalIgnoreCase))
                                .ToList();

                            double occupiedWidth = slotBoxes.Sum(box => ResolveOccupiedWidthForBox(box, specificationLookup));
                            double nextBoxWidth = ResolveOccupiedWidth(placementMode, normalizedSpecification, specificationLookup);

                            int stagePriority = ResolveSuggestionStagePriority(
                                currentSlotKey,
                                sameYearSameProjectSlotKeys,
                                sameYearLastProjectSlotKey,
                                recentLastProjectSlotKey,
                                firstFullyEmptyStackBottomSlotKey);
                            int physicalBoxCount = occupiedSlotBoxCounts.TryGetValue(currentSlotKey, out int slotBoxCount)
                                ? slotBoxCount
                                : 0;
                            int priority = stagePriority * 10 + (physicalBoxCount == 0 ? 0 : 1);
                            var occupiedIndexes = occupiedSlotSequenceIndexes.TryGetValue(currentSlotKey, out var indexes)
                                ? indexes
                                : (IEnumerable<int>)Array.Empty<int>();
                            // 同档口年度在用盒位置编码序号一并纳入占用集合。
                            var slotBoxIndexes = slotBoxes
                                .Select(box => ArchiveSlotLocationSupport.TryParseSequenceIndex(box.BoxLocationCode, out int idx) ? idx : 0)
                                .Where(index => index > 0)
                                .Concat(occupiedIndexes);
                            int nextIndex = ArchiveSlotLocationSupport.ResolveMinimumAvailableSequence(slotBoxIndexes);
                            string suggestedCode = $"{cabinet.Name}{side}-{row}-{column}-{nextIndex:D2}";
                            string summary = stagePriority switch
                            {
                                0 => $"建议优先使用同年度同项目档口 {cabinet.Name}{side}-{row}-{column}。",
                                1 => $"建议使用同年度最近项目档口 {cabinet.Name}{side}-{row}-{column}。",
                                2 => $"建议使用近期最近项目档口 {cabinet.Name}{side}-{row}-{column}。",
                                3 => $"当前尚无年度资料立档，建议使用首个上下所有层均为空的底层档口 {cabinet.Name}{side}-{row}-{column}。",
                                _ => physicalBoxCount == 0
                                    ? $"建议使用空档口 {cabinet.Name}{side}-{row}-{column}。"
                                    : $"建议使用仍有余量的档口 {cabinet.Name}{side}-{row}-{column}。"
                            };

                            bool fitsCapacity = occupiedWidth + nextBoxWidth <= (double)slotWidth;
                            var slotCandidate = new ArchiveBoxLocationCandidate(
                                priority,
                                cabinet.Name,
                                side,
                                row,
                                column,
                                physicalBoxCount,
                                suggestedCode,
                                summary,
                                fitsCapacity);

                            allCandidates.Add(slotCandidate);
                            if (fitsCapacity)
                            {
                                capacityCandidates.Add(slotCandidate);
                            }
                        }
                    }
                }
            }

            return new ArchiveBoxLocationCandidateEnumeration(allCandidates, capacityCandidates);
        }

        private readonly record struct ArchiveBoxLocationCandidate(
            int Priority,
            string CabinetName,
            string Side,
            int Row,
            int Column,
            int ExistingCount,
            string SuggestedCode,
            string Summary,
            bool FitsCapacity);

        private sealed record ArchiveBoxLocationCandidateEnumeration(
            IReadOnlyList<ArchiveBoxLocationCandidate> AllCandidates,
            IReadOnlyList<ArchiveBoxLocationCandidate> CapacityCandidates);

        public async Task CreateArchiveBoxAsync(YearlyArchiveBox newBox, List<int> mediaItemIds, int? numberingYear = null)
        {
            await using var transaction = await _archiveFilingRepository.BeginTransactionAsync();
            try
            {
                ArgumentNullException.ThrowIfNull(newBox);
                ValidateArchiveBox(newBox);
                await ValidateYearlyArchiveBoxStorageLocationSlotCategoryAsync(newBox);
                await EnsureArchiveBoxLocationCodeAvailableAsync(newBox);

                DateTime archivedAt = DateTime.Now;
                var mediaItems = await LoadSimulatedMediaItemsForArchivingAsync(mediaItemIds);
                var records = await LoadRegisterRecordsForSimulatedArchivingAsync(mediaItems);

                _archiveFilingRepository.AddArchiveBox(newBox);

                await _archiveFilingRepository.SaveChangesAsync();

                var createdLinks = AddMediaItemLinks(newBox.Id, mediaItems.Select(item => item.Id), archivedAt);
                NormalizeBoxPlacementMode(newBox);
                await _archiveFilingRepository.SaveChangesAsync();

                await _filingFactWriter.WriteForSimulatedLinksAsync(
                    newBox,
                    createdLinks,
                    mediaItems,
                    archivedAt,
                    newBox.ArchivedBy,
                    numberingYear);

                await UpdateSimulatedArchiveStatusesAsync(records.Select(item => item.Id), archivedAt);

                await _archiveFilingRepository.SaveChangesAsync();
                await transaction.CommitAsync();
            }
            catch
            {
                await transaction.RollbackAsync();
                throw;
            }
        }

        public async Task CreateElectronicArchiveUnitAsync(YearlyElectronicArchiveUnit newUnit, List<int> mediaEntryIds)
        {
            await using var transaction = await _archiveFilingRepository.BeginTransactionAsync();
            try
            {
                var entries = await _archiveFilingRepository.GetElectronicMediaEntriesForArchivingAsync(mediaEntryIds);
                var mediaItemIds = entries.SelectMany(entry => entry.Items).Select(item => item.Id).Distinct().ToList();
                var mediaItems = await LoadElectronicMediaItemsForArchivingAsync(mediaItemIds);
                await CreateElectronicArchiveUnitCoreAsync(
                    newUnit,
                    mediaItems,
                    new Dictionary<int, string>(),
                    newUnit.LinkedMediumCodes?.Trim() ?? string.Empty);
                await transaction.CommitAsync();
            }
            catch
            {
                await transaction.RollbackAsync();
                throw;
            }
        }

        public async Task AppendToArchiveBoxAsync(int boxId, List<int> mediaItemIds)
        {
            await using var transaction = await _archiveFilingRepository.BeginTransactionAsync();
            try
            {
                DateTime archivedAt = DateTime.Now;
                var box = await _archiveFilingRepository.GetArchiveBoxWithRegisterRecordsAsync(boxId);

                if (box == null)
                {
                    throw new InvalidOperationException($"未找到指定档案盒：{boxId}");
                }

                ValidateArchiveBox(box);

                var mediaItems = await LoadSimulatedMediaItemsForArchivingAsync(mediaItemIds);
                var records = await LoadRegisterRecordsForSimulatedArchivingAsync(mediaItems);

                var createdLinks = AddMediaItemLinks(box.Id, mediaItems.Select(item => item.Id), archivedAt);
                NormalizeBoxPlacementMode(box);
                await _archiveFilingRepository.SaveChangesAsync();

                await _filingFactWriter.WriteForSimulatedLinksAsync(
                    box,
                    createdLinks,
                    mediaItems,
                    archivedAt,
                    box.ArchivedBy);

                await UpdateSimulatedArchiveStatusesAsync(records.Select(item => item.Id), archivedAt);

                await _archiveFilingRepository.SaveChangesAsync();
                await transaction.CommitAsync();
            }
            catch
            {
                await transaction.RollbackAsync();
                throw;
            }
        }

        public async Task AppendToElectronicArchiveUnitAsync(int unitId, YearlyElectronicArchiveUnit updatedUnit, List<int> mediaEntryIds, HardDiskMediaReturnCandidate? borrowedHardDiskCandidate = null, User? currentUser = null)
        {
            await using var transaction = await _archiveFilingRepository.BeginTransactionAsync();
            try
            {
                var entries = await _archiveFilingRepository.GetElectronicMediaEntriesForArchivingAsync(mediaEntryIds);
                var mediaItemIds = entries.SelectMany(entry => entry.Items).Select(item => item.Id).Distinct().ToList();
                var mediaItems = await LoadElectronicMediaItemsForArchivingAsync(mediaItemIds);
                await AppendToElectronicArchiveUnitCoreAsync(
                    unitId,
                    updatedUnit,
                    mediaItems,
                    new Dictionary<int, string>(),
                    updatedUnit.LinkedMediumCodes?.Trim() ?? string.Empty,
                    borrowedHardDiskCandidate,
                    currentUser);
                await transaction.CommitAsync();
            }
            catch
            {
                await transaction.RollbackAsync();
                throw;
            }
        }

        public Task AppendToElectronicArchiveUnitAsync(int unitId, YearlyElectronicArchiveUnit updatedUnit, List<int> mediaEntryIds)
            => AppendToElectronicArchiveUnitAsync(unitId, updatedUnit, mediaEntryIds, null, null);

        private async Task AppendToElectronicArchiveUnitCoreAsync(
            int unitId,
            YearlyElectronicArchiveUnit updatedUnit,
            List<YearlyArchiveRegisterMediaItem> mediaItems,
            IReadOnlyDictionary<int, string> filingStoragePathByMediaItemId,
            string mediumCode,
            HardDiskMediaReturnCandidate? borrowedHardDiskCandidate,
            User? currentUser,
            PendingExternalHardDiskRegistration? pendingExternalHardDisk = null)
        {
            ArgumentNullException.ThrowIfNull(updatedUnit);
            ArgumentNullException.ThrowIfNull(mediaItems);

            var unit = await _archiveFilingRepository.GetElectronicArchiveUnitWithDetailsAsync(unitId);

            if (unit == null)
            {
                throw new InvalidOperationException($"未找到指定电子立档单元：{unitId}");
            }

            var mediaEntries = mediaItems
                .Select(item => item.MediaEntry!)
                .DistinctBy(item => item.Id)
                .ToList();
            var records = mediaEntries
                .Select(item => item.RegisterRecord!)
                .DistinctBy(item => item.Id)
                .ToList();
            DateTime archivedAt = DateTime.Now;
            ValidateElectronicAppendConstraints(unit, updatedUnit, records);
            var mergedUnit = MergeElectronicArchiveUnit(unit, updatedUnit, archivedAt);
            var linkedMedia = await PrepareElectronicArchiveUnitAsync(mergedUnit, archivedAt, borrowedHardDiskCandidate, pendingExternalHardDisk);

            ApplyElectronicArchiveUnitUpdates(unit, mergedUnit);
            MergeElectronicArchiveMediumLinks(unit, linkedMedia);
            await UpsertElectronicArchiveDiscLinksAsync(unit, archivedAt);
            var createdItemLinks = AddElectronicMediaItemLinks(unit, mediaItems, filingStoragePathByMediaItemId, mediumCode, archivedAt);

            _submissionChangeTracker?.BeginSection("电子介质袋（YearlyElectronicArchiveUnit）");
            _submissionChangeTracker?.AddLine(
                $"并入电子介质袋 [{unit.ElectronicArchiveNo}]；本次新增关联 {mediaItems.Count} 条资料明细；"
                + $"档口 [{unit.StorageLocation}]；关联硬盘 [{unit.LinkedMediumCodes}]");
            foreach (var item in mediaItems)
            {
                string formNo = item.MediaEntry?.RegisterRecord?.FormNo?.Trim() ?? "-";
                _submissionChangeTracker?.AddLine(
                    $"资料子项 Id={item.Id}（单号 {formNo} / {item.ContentDesc}）已并入电子袋");
            }

            var filingMediaEntryIds = mediaEntries.Select(entry => entry.Id).ToList();
            await MaintainBorrowedHardDiskReturnAsync(
                unit,
                linkedMedia,
                borrowedHardDiskCandidate,
                currentUser,
                archivedAt,
                filingMediaEntryIds);

            await _archiveFilingRepository.SaveChangesAsync();

            await _filingFactWriter.WriteForElectronicLinksAsync(
                unit,
                createdItemLinks,
                archivedAt,
                unit.ArchivedBy);

            await UpdateElectronicArchiveStatusesAsync(records.Select(item => item.Id), archivedAt);
            TrackRegisterRecordStatusUpdates(records, archivedAt);

            await _archiveFilingRepository.SaveChangesAsync();
        }

        public async Task<bool> IsArchiveSequenceExistsAsync(string sequenceNo)
        {
            return await _archiveFilingRepository.IsArchiveSequenceExistsAsync(sequenceNo);
        }

        public async Task<bool> IsElectronicArchiveNoExistsAsync(string sequenceNo)
        {
            return await _archiveFilingRepository.IsElectronicArchiveNoExistsAsync(sequenceNo);
        }

        public async Task<IReadOnlyList<HardDiskElectronicArchiveLinkInfo>> GetElectronicArchiveLinkInfosAsync(IEnumerable<int> mediumIds)
        {
            ArgumentNullException.ThrowIfNull(mediumIds);

            var targetIds = mediumIds.Distinct().ToList();
            if (targetIds.Count == 0)
            {
                return Array.Empty<HardDiskElectronicArchiveLinkInfo>();
            }

            return await _archiveFilingRepository.GetElectronicArchiveLinkInfosAsync(targetIds);
        }

        public async Task DeleteRecordAsync(int id)
        {
            var record = await _archiveFilingRepository.GetRegisterRecordForDeletionAsync(id);

            if (record != null)
            {
                var attachments = await _archiveFilingRepository.GetRegisterAttachmentsByBusinessIdAsync(id);
                _archiveFilingRepository.RemoveAttachments(attachments);
                _archiveFilingRepository.RemoveRegisterRecord(record);
                await _archiveFilingRepository.SaveChangesAsync();
            }
        }

        private static int? ParseYear(string? year)
        {
            return int.TryParse(year, out int parsedYear) ? parsedYear : null;
        }

        private async Task<List<YearlyArchiveRegisterRecord>> LoadRegisterRecordsForArchivingAsync(List<int> recordIds)
        {
            if (recordIds == null || recordIds.Count == 0)
            {
                throw new ArgumentException("至少需要一个登记单ID。", nameof(recordIds));
            }

            var records = await _archiveFilingRepository.GetRegisterRecordsForArchivingAsync(recordIds);

            if (records.Count != recordIds.Distinct().Count())
            {
                throw new InvalidOperationException("One or more archive register records were not found.");
            }

            return records;
        }

        private async Task<List<YearlyArchiveRegisterMediaItem>> LoadSimulatedMediaItemsForArchivingAsync(List<int> mediaItemIds)
        {
            if (mediaItemIds == null || mediaItemIds.Count == 0)
            {
                throw new ArgumentException("至少需要一个资料子项。", nameof(mediaItemIds));
            }

            var items = await _archiveFilingRepository.GetSimulatedMediaItemsForArchivingAsync(mediaItemIds);

            if (items.Count != mediaItemIds.Distinct().Count())
            {
                throw new InvalidOperationException("One or more archive media items were not found.");
            }

            if (items.Any(item => item.MediaEntry == null || item.MediaEntry.RegisterRecord == null))
            {
                throw new InvalidOperationException(
                    "资料子项缺少登记单关联信息。常见原因是登记单保存后介质明细已重建，但立档操作台仍引用旧子项。请先从操作台移除该登记单并重新加入，或刷新待立档列表后重试。");
            }

            if (items.Any(item => !string.Equals(item.MediaEntry!.MediaKind, ArchiveRegisterDomainValues.MediaKindSimulated, StringComparison.OrdinalIgnoreCase)))
            {
                throw new InvalidOperationException("仅模拟介质资料子项允许归入档案盒。");
            }

            if (items.Any(item => item.ArchiveBoxLinks.Any()))
            {
                throw new InvalidOperationException("所选资料子项中包含已立档内容，请刷新后重试。");
            }

            return items;
        }

        private async Task<List<YearlyArchiveRegisterMedia>> LoadElectronicMediaEntriesForArchivingAsync(List<int> mediaEntryIds)
        {
            if (mediaEntryIds == null || mediaEntryIds.Count == 0)
            {
                throw new ArgumentException("至少需要一个电子介质条目。", nameof(mediaEntryIds));
            }

            var entries = await _archiveFilingRepository.GetElectronicMediaEntriesForArchivingAsync(mediaEntryIds);

            if (entries.Count != mediaEntryIds.Distinct().Count())
            {
                throw new InvalidOperationException("One or more archive register media entries were not found.");
            }

            if (entries.Any(item => item.RegisterRecord == null))
            {
                throw new InvalidOperationException("电子介质条目缺少登记单关联信息。");
            }

            if (entries.Any(item => !string.Equals(item.MediaKind, ArchiveRegisterDomainValues.MediaKindElectronic, StringComparison.OrdinalIgnoreCase)))
            {
                throw new InvalidOperationException("仅电子介质条目允许归入电子介质袋。");
            }

            var archivedEntries = entries
                .Where(ArchiveContainerRegisterRecordProjectionSupport.IsMediaEntryArchived)
                .Select(item => item.RegisterRecord!.FormNo + "/" + item.MediaType)
                .ToList();

            if (archivedEntries.Count > 0)
            {
                throw new InvalidOperationException($"所选电子介质中包含已立档内容，请刷新后重试：{string.Join("；", archivedEntries)}");
            }

            return entries;
        }

        private async Task<List<YearlyArchiveRegisterRecord>> LoadRegisterRecordsForSimulatedArchivingAsync(IEnumerable<YearlyArchiveRegisterMediaItem> mediaItems)
        {
            ArgumentNullException.ThrowIfNull(mediaItems);

            var recordIds = mediaItems
                .Select(item => item.MediaEntry?.RegisterRecord?.Id ?? 0)
                .Where(id => id > 0)
                .Distinct()
                .ToList();

            if (recordIds.Count == 0)
            {
                throw new InvalidOperationException("未找到需要更新的登记单。");
            }

            return await _archiveFilingRepository.GetRegisterRecordsForSimulatedArchivingAsync(recordIds);
        }

        private static void ValidateArchiveBox(YearlyArchiveBox box)
        {
            ArgumentNullException.ThrowIfNull(box);

            if (string.IsNullOrWhiteSpace(box.ArchiveSequenceNo))
            {
                throw new ArgumentException("模拟立档编号不能为空。", nameof(box));
            }

            if (string.IsNullOrWhiteSpace(box.Year) || box.Year.Length != 4 || !box.Year.All(char.IsDigit))
            {
                throw new ArgumentException("模拟立档年度必须是四位年份。", nameof(box));
            }

            Match match = ArchiveSequenceNoRegex.Match(box.ArchiveSequenceNo);
            if (!match.Success || !string.Equals(match.Groups[1].Value, box.Year, StringComparison.Ordinal))
            {
                throw new InvalidOperationException($"模拟立档编号 [{box.ArchiveSequenceNo}] 不符合 年度模拟-年份-顺序号 规则。");
            }
        }

        /// <summary>
        /// 校验年度模拟档案盒落位：标准滑道式档案柜须为「年度资料专用档口」或「混用档口」。
        /// </summary>
        private async Task ValidateYearlyArchiveBoxStorageLocationSlotCategoryAsync(YearlyArchiveBox box)
        {
            ArgumentNullException.ThrowIfNull(box);

            string locationCode = box.BoxLocationCode?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(locationCode)
                || !ArchiveSlotLocationSupport.TryParseSlotLocation(locationCode, out string cabinetName, out string faceCode, out int row, out int column))
            {
                throw new InvalidOperationException("档案盒存放位置不完整，请重新选择档口。");
            }

            var cabinets = await _cabinetRepository.GetAllAsync();
            var cabinet = cabinets.FirstOrDefault(item =>
                string.Equals(item.Name, cabinetName, StringComparison.OrdinalIgnoreCase));
            string slotCode = ArchiveStorageSlotCategorySupport.BuildSlotCode(row, column);
            string? storedCategory = cabinet == null || cabinet.Type != CabinetType.Standard
                ? null
                : await _archiveFilingRepository.GetArchiveSlotCategoryNameAsync(cabinet.Id, faceCode, slotCode);

            string? issue = ArchiveStorageSlotCategorySupport.TryValidateStandardSlotCategory(
                cabinet,
                faceCode,
                slotCode,
                storedCategory,
                ArchiveStorageSlotCategorySupport.ExpectedYearlyMaterialsCategory,
                locationCode);
            if (!string.IsNullOrWhiteSpace(issue))
            {
                throw new InvalidOperationException(issue);
            }
        }

        /// <summary>
        /// 新建档案盒前校验完整盒位编码未被占用（含历史图件同码）。
        /// </summary>
        private async Task EnsureArchiveBoxLocationCodeAvailableAsync(YearlyArchiveBox box)
        {
            ArgumentNullException.ThrowIfNull(box);

            string locationCode = box.BoxLocationCode?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(locationCode))
            {
                throw new InvalidOperationException("档案盒物理位置编码不能为空，请重新选择档口。");
            }

            var yearlyCodes = await _archiveFilingRepository.GetYearlyArchiveBoxLocationCodesAsync();
            if (yearlyCodes.Any(code =>
                    string.Equals(code?.Trim(), locationCode, StringComparison.OrdinalIgnoreCase)))
            {
                throw new InvalidOperationException(
                    $"物理位置编码 [{locationCode}] 已被其他在用档案盒占用，请刷新档口后重试。");
            }

            var historyCodes = (await _archiveFilingRepository.GetInStockHistoryArchiveBoxCodesAsync())
                .SelectMany(SplitArchiveBoxCodes);

            if (historyCodes.Any(code =>
                    string.Equals(code.Trim(), locationCode, StringComparison.OrdinalIgnoreCase)))
            {
                throw new InvalidOperationException(
                    $"物理位置编码 [{locationCode}] 已被历史资料占用，请刷新档口后重试。");
            }
        }

        /// <summary>
        /// 新建电子介质袋前校验完整存放位置未被占用。
        /// </summary>
        private async Task EnsureElectronicStorageLocationAvailableAsync(YearlyElectronicArchiveUnit unit)
        {
            ArgumentNullException.ThrowIfNull(unit);

            string location = unit.StorageLocation?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(location))
            {
                return;
            }

            if (!ArchiveSlotLocationSupport.TryParseSlotLocation(
                    location,
                    out string cabinetName,
                    out string side,
                    out int row,
                    out int column)
                || !ArchiveSlotLocationSupport.TryParseSequenceIndex(location, out int sequenceIndex))
            {
                throw new InvalidOperationException(
                    $"无法解析电子介质存放位置 [{location}]，请重新选择物理存放位置。");
            }

            string slotCode = ArchiveSlotLocationSupport.BuildSlotKey(cabinetName, side, row, column);
            string slotPrefix = slotCode + "-";
            int? excludeUnitId = unit.Id > 0 ? unit.Id : null;
            var occupiedIndexes = await _archiveFilingRepository.GetElectronicUnitSequenceIndexesInSlotAsync(
                slotCode,
                slotPrefix,
                excludeUnitId);

            if (occupiedIndexes.Contains(sequenceIndex))
            {
                throw new InvalidOperationException(
                    $"存放位置 [{location}] 已被占用，请刷新档口后重试。");
            }
        }

        private static bool IsYearlyMaterialsSlotCandidate(
            Cabinet cabinet,
            string faceCode,
            int row,
            int column,
            IReadOnlyDictionary<string, string> archiveCategoryLookup)
        {
            if (cabinet.Type != CabinetType.Standard)
            {
                return true;
            }

            string key = ArchiveStorageSlotCategorySupport.BuildCategoryLookupKey(
                cabinet.Id,
                faceCode,
                ArchiveStorageSlotCategorySupport.BuildSlotCode(row, column));
            archiveCategoryLookup.TryGetValue(key, out string? storedCategory);
            return ArchiveStorageSlotCategorySupport.MatchesCompatibleLandingCategory(
                storedCategory,
                ArchiveStorageSlotCategorySupport.ExpectedYearlyMaterialsCategory);
        }

        private static void UpdateSimulatedArchiveStatuses(IEnumerable<YearlyArchiveRegisterRecord> records, DateTime archivedAt)
        {
            foreach (var record in records)
            {
                bool allSimulatedItemsArchived = record.MediaEntries
                    .Where(media => string.Equals(media.MediaKind, ArchiveRegisterDomainValues.MediaKindSimulated, StringComparison.OrdinalIgnoreCase))
                    .SelectMany(media => media.Items)
                    .All(item => item.ArchiveBoxLinks.Any());

                if (allSimulatedItemsArchived)
                {
                    record.MarkSimulatedAsArchived();
                }
                else
                {
                    record.SimulatedArchiveStatus = YearlyArchiveRegisterRecord.TrackPending;
                    record.RefreshOverallArchiveStatus();
                }

                UpdateArchivedDate(record, archivedAt);
            }
        }

        private static void UpdateElectronicArchiveStatuses(IEnumerable<YearlyArchiveRegisterRecord> records, DateTime archivedAt)
        {
            foreach (var record in records)
            {
                bool allElectronicItemsArchived = record.MediaEntries
                    .Where(media => string.Equals(media.MediaKind, ArchiveRegisterDomainValues.MediaKindElectronic, StringComparison.OrdinalIgnoreCase))
                    .SelectMany(media => media.Items)
                    .All(item => item.ElectronicArchiveUnitMediaItemLinks.Any());

                if (allElectronicItemsArchived)
                {
                    record.MarkElectronicAsArchived();
                }
                else
                {
                    record.ElectronicArchiveStatus = YearlyArchiveRegisterRecord.TrackPending;
                    record.RefreshOverallArchiveStatus();
                }

                UpdateArchivedDate(record, archivedAt);
            }
        }

        private static void UpdateArchivedDate(YearlyArchiveRegisterRecord record, DateTime archivedAt)
        {
            // 归档时间以"双轨立档进度"为准：模拟轨与电子轨均已立档才落归档日期，
            // 与 RefreshOverallArchiveStatus 保持同口径，避免仅单轨完成时被登记办结状态误置。
            record.ArchivedDate = record.IsElectronicArchived && record.IsSimulatedArchived
                ? record.ArchivedDate ?? archivedAt
                : null;
        }

        private void TrackRegisterRecordStatusUpdates(IEnumerable<YearlyArchiveRegisterRecord> records, DateTime archivedAt)
        {
            if (_submissionChangeTracker == null)
            {
                return;
            }

            _submissionChangeTracker.BeginSection("登记单状态（YearlyArchiveRegisterRecord）");
            foreach (var record in records)
            {
                bool allElectronicArchived = record.MediaEntries
                    .Where(media => string.Equals(media.MediaKind, ArchiveRegisterDomainValues.MediaKindElectronic, StringComparison.OrdinalIgnoreCase))
                    .SelectMany(media => media.Items)
                    .All(item => item.ElectronicArchiveUnitMediaItemLinks.Any());

                string electronicStatus = allElectronicArchived
                    ? YearlyArchiveRegisterRecord.TrackArchived.ToString()
                    : YearlyArchiveRegisterRecord.TrackPending.ToString();

                _submissionChangeTracker.AddLine(
                    $"登记单 [{record.FormNo}]：ElectronicArchiveStatus={electronicStatus}；Status={record.Status}；ArchivedDate={(record.ArchivedDate?.ToString("yyyy-MM-dd") ?? "—")}");
            }
        }

    }
}
