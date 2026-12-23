using DocMgr.Models.YearlyArchive;
using DocMgr.Repositories.Interfaces;
using DocMgr.Services.Interfaces;
using NPOI.XSSF.UserModel;
using System.IO;

namespace DocMgr.Services.YearlyArchive
{
    /// <summary>
    /// 立档台账查询与导出。
    /// </summary>
    public sealed class ArchiveFilingLedgerService : IArchiveFilingLedgerService
    {
        private readonly IArchiveFilingFactRepository _filingFactRepository;
        private readonly IArchiveOutboundRepository _outboundRepository;

        public ArchiveFilingLedgerService(
            IArchiveFilingFactRepository filingFactRepository,
            IArchiveOutboundRepository outboundRepository)
        {
            _filingFactRepository = filingFactRepository;
            _outboundRepository = outboundRepository;
        }

        public async Task<IReadOnlyList<int>> GetExistingLedgerYearsAsync()
        {
            return await _filingFactRepository.GetDistinctLedgerArchiveYearsAsync();
        }

        /// <summary>库内已有立档资料所对应项目的实施年度。</summary>
        public async Task<IReadOnlyList<string>> GetExistingLedgerImplementYearsAsync()
        {
            return await _filingFactRepository.GetDistinctLedgerImplementYearsAsync();
        }

        /// <summary>已立档项目。可按档案年度或实施年度收窄。</summary>
        public async Task<IReadOnlyList<FilingLedgerProjectFilterItem>> GetFiledProjectOptionsAsync(
            string? archiveYear,
            string? implementYear)
        {
            return await _filingFactRepository.GetLedgerProjectsAsync(archiveYear, implementYear);
        }

        public async Task<FilingLedgerSearchPage> SearchPageAsync(FilingLedgerSearchCriteria criteria)
        {
            ArgumentNullException.ThrowIfNull(criteria);
            FilingLedgerMatchCounts counts = await _filingFactRepository.CountLedgerMatchesAsync(criteria);
            IReadOnlyList<FilingLedgerRow> rows = await SearchAsync(criteria);
            return new FilingLedgerSearchPage
            {
                Rows = rows,
                TotalCount = counts.TotalCount,
                SimulatedCount = counts.SimulatedCount,
                ElectronicCount = counts.ElectronicCount,
                BackupCount = counts.BackupCount
            };
        }

        public Task<int> CountRowsBeforeAsync(
            FilingLedgerSearchCriteria criteria,
            DateTime filedAt,
            int filingFactId)
        {
            return _filingFactRepository.CountLedgerRowsBeforeAsync(criteria, filedAt, filingFactId);
        }

        public async Task<IReadOnlyList<FilingLedgerRow>> SearchAsync(FilingLedgerSearchCriteria criteria)
        {
            ArgumentNullException.ThrowIfNull(criteria);

            var facts = await _filingFactRepository.SearchLedgerAsync(criteria);
            if (facts.Count == 0)
            {
                return Array.Empty<FilingLedgerRow>();
            }

            var mediaItemIds = facts
                .Select(fact => fact.MediaItemId)
                .Where(id => id > 0)
                .Distinct()
                .ToList();
            var registerMediaIds = facts
                .Select(fact => fact.RegisterMediaId)
                .Where(id => id > 0)
                .Distinct()
                .ToList();

            var mediaItems = await _filingFactRepository.GetRegisterMediaItemsWithSupplementsAsync(mediaItemIds);
            var registerMedias = await _filingFactRepository.GetRegisterMediasByIdsAsync(registerMediaIds);
            var registerRecordIds = facts
                .Select(fact => fact.RegisterRecordId)
                .Where(id => id > 0)
                .Distinct()
                .ToList();
            var archivePurposeByRegisterRecordId = await _filingFactRepository.GetArchivePurposesByRegisterRecordIdsAsync(
                registerRecordIds);
            var hasSourceNetworkOutboundByRegisterRecordId =
                await _filingFactRepository.GetHasSourceNetworkOutboundByRegisterRecordIdsAsync(registerRecordIds);
            IReadOnlyDictionary<int, int> registerRecordIdByFactId = await ResolveRegisterRecordIdsForHandlingFormAsync(facts);
            var handlingFormRegisterRecordIds = registerRecordIdByFactId.Values
                .Where(id => id > 0)
                .Distinct()
                .ToList();
            var stockDirectRegisterRecordIds = await _filingFactRepository.GetStockDirectRegisterRecordIdsAsync(
                handlingFormRegisterRecordIds);

            var supplementByMediaItemId = mediaItems.ToDictionary(
                item => item.Id,
                BuildRegisterSupplementFromMediaItem);
            var mediaTypeByRegisterMediaId = registerMedias.ToDictionary(
                media => media.Id,
                media => media.MediaType?.Trim() ?? string.Empty);

            var simulatedFactIds = facts
                .Where(fact => string.Equals(
                    fact.MediaKind,
                    ArchiveRegisterDomainValues.MediaKindSimulated,
                    StringComparison.Ordinal))
                .Select(fact => fact.Id)
                .ToList();
            var copySnapshots = simulatedFactIds.Count == 0
                ? new Dictionary<int, SimulatedFilingFactCopyCountSnapshot>()
                : await _outboundRepository.GetSimulatedFilingFactCopyCountSnapshotsByFilingFactIdsAsync(simulatedFactIds);

            var projectIds = facts
                .Where(fact => fact.ProjectId is > 0)
                .Select(fact => fact.ProjectId!.Value)
                .Distinct()
                .ToList();
            var projectYearByProjectId = await _filingFactRepository.GetProjectImplementYearsByIdsAsync(projectIds);

            return facts
                .Select(fact => MapRow(
                    fact,
                    supplementByMediaItemId,
                    mediaTypeByRegisterMediaId,
                    archivePurposeByRegisterRecordId,
                    hasSourceNetworkOutboundByRegisterRecordId,
                    registerRecordIdByFactId,
                    stockDirectRegisterRecordIds,
                    copySnapshots,
                    projectYearByProjectId))
                .ToList();
        }

        public async Task<IReadOnlyList<FilingLedgerContentEntryInfo>> GetContentEntriesByMediaItemIdAsync(
            int mediaItemId,
            string? filingStoragePath)
        {
            if (mediaItemId <= 0)
            {
                return Array.Empty<FilingLedgerContentEntryInfo>();
            }

            var entries = await _filingFactRepository.GetElectronicContentEntriesByMediaItemIdsAsync(
                new[] { mediaItemId });

            return entries
                .Select(entry => ContentEntrySearchSupport.ToLedgerInfo(entry, filingStoragePath))
                .ToList();
        }

        public Task ExportAsync(string filePath, IReadOnlyList<FilingLedgerRow> rows)
        {
            if (string.IsNullOrWhiteSpace(filePath))
            {
                throw new ArgumentException("导出文件路径不能为空。", nameof(filePath));
            }

            string? directoryPath = Path.GetDirectoryName(filePath);
            if (string.IsNullOrWhiteSpace(directoryPath))
            {
                throw new ArgumentException("导出文件目录无效。", nameof(filePath));
            }

            Directory.CreateDirectory(directoryPath);

            return Task.Run(() =>
            {
                using var workbook = new XSSFWorkbook();
                var sheet = workbook.CreateSheet("立档台账");
                string[] headers =
                [
                    "立档事实编号",
                    "介质类型",
                    "立档方式",
                    "办理形式",
                    "申请表单编号",
                    "资料名称",
                    "子项名称",
                    "密级",
                    "内容数量",
                    "库内/立档",
                    "灭失份数",
                    "待还份数",
                    "不还份数",
                    "项目年度",
                    "项目名称",
                    "提供单位",
                    "申请人",
                    "容器类型",
                    "容器编号",
                    "当前容器编号",
                    "立档位置",
                    "当前位置",
                    "档案柜",
                    "盒位置编码",
                    "盒规格",
                    "存储载体",
                    "介质编号",
                    "立档存储路径",
                    "数据量(MB)",
                    "立档时间",
                    "立档人",
                    "生命周期",
                    "借出提示",
                    "原件/备份",
                    "处置说明",
                    "生命周期备注",
                    "生命周期更新时间"
                ];

                var headerRow = sheet.CreateRow(0);
                for (int i = 0; i < headers.Length; i++)
                {
                    headerRow.CreateCell(i).SetCellValue(headers[i]);
                    sheet.SetColumnWidth(i, 18 * 256);
                }

                for (int rowIndex = 0; rowIndex < rows.Count; rowIndex++)
                {
                    var item = rows[rowIndex];
                    var row = sheet.CreateRow(rowIndex + 1);
                    int col = 0;
                    row.CreateCell(col++).SetCellValue(item.FilingFactNo);
                    row.CreateCell(col++).SetCellValue(item.MediaKind);
                    row.CreateCell(col++).SetCellValue(item.FilingMethod);
                    row.CreateCell(col++).SetCellValue(item.HandlingForm);
                    row.CreateCell(col++).SetCellValue(item.FormNo);
                    row.CreateCell(col++).SetCellValue(item.MaterialName);
                    row.CreateCell(col++).SetCellValue(item.ItemName);
                    row.CreateCell(col++).SetCellValue(item.ConfidentialLevel);
                    row.CreateCell(col++).SetCellValue(item.ContentCount);
                    row.CreateCell(col++).SetCellValue(item.CopyCountStatusDisplay);
                    row.CreateCell(col++).SetCellValue(item.IsSimulatedMedia ? item.LostCopyCount : 0);
                    row.CreateCell(col++).SetCellValue(item.IsSimulatedMedia ? item.PendingReturnCopyCount : 0);
                    row.CreateCell(col++).SetCellValue(item.IsSimulatedMedia ? item.NoReturnCopyCount : 0);
                    row.CreateCell(col++).SetCellValue(item.ProjectYear);
                    row.CreateCell(col++).SetCellValue(item.ProjectName);
                    row.CreateCell(col++).SetCellValue(item.ProvideUnit);
                    row.CreateCell(col++).SetCellValue(item.ApplicantName);
                    row.CreateCell(col++).SetCellValue(item.ContainerKindDisplay);
                    row.CreateCell(col++).SetCellValue(item.ContainerCode);
                    row.CreateCell(col++).SetCellValue(item.CurrentContainerCode);
                    row.CreateCell(col++).SetCellValue(item.StorageLocation);
                    row.CreateCell(col++).SetCellValue(item.CurrentStorageLocation);
                    row.CreateCell(col++).SetCellValue(item.CabinetName);
                    row.CreateCell(col++).SetCellValue(item.BoxLocationCode);
                    row.CreateCell(col++).SetCellValue(item.BoxSpecs);
                    row.CreateCell(col++).SetCellValue(item.StorageCarrierType);
                    row.CreateCell(col++).SetCellValue(item.MediumCode);
                    row.CreateCell(col++).SetCellValue(item.FilingStoragePath);
                    row.CreateCell(col++).SetCellValue((double)item.DataSizeMb);
                    row.CreateCell(col++).SetCellValue(item.FiledAtDisplay);
                    row.CreateCell(col++).SetCellValue(item.FiledBy);
                    row.CreateCell(col++).SetCellValue(item.LifecycleStatusDisplay);
                    row.CreateCell(col++).SetCellValue(item.BorrowHintDisplay);
                    row.CreateCell(col++).SetCellValue(item.ArchiveCopyRoleDisplay);
                    row.CreateCell(col++).SetCellValue(item.Disposition);
                    row.CreateCell(col++).SetCellValue(item.LifecycleRemark);
                    row.CreateCell(col).SetCellValue(
                        item.LifecycleUpdatedAt?.ToString("yyyy-MM-dd HH:mm") ?? string.Empty);
                }

                using var stream = File.Create(filePath);
                workbook.Write(stream);
            });
        }

        private static FilingLedgerRow MapRow(
            YearlyArchiveFilingFact fact,
            IReadOnlyDictionary<int, FilingLedgerRegisterSupplement> supplementByMediaItemId,
            IReadOnlyDictionary<int, string> mediaTypeByRegisterMediaId,
            IReadOnlyDictionary<int, string> archivePurposeByRegisterRecordId,
            IReadOnlyDictionary<int, bool> hasSourceNetworkOutboundByRegisterRecordId,
            IReadOnlyDictionary<int, int> registerRecordIdByFactId,
            IReadOnlySet<int> stockDirectRegisterRecordIds,
            IReadOnlyDictionary<int, SimulatedFilingFactCopyCountSnapshot> copySnapshots,
            IReadOnlyDictionary<int, string> projectYearByProjectId)
        {
            var supplement = fact.MediaItemId > 0 && supplementByMediaItemId.TryGetValue(fact.MediaItemId, out var resolvedSupplement)
                ? resolvedSupplement
                : FilingLedgerRegisterSupplement.Empty;
            string registerMediaType = !string.IsNullOrWhiteSpace(supplement.MediaType)
                ? supplement.MediaType
                : fact.RegisterMediaId > 0 && mediaTypeByRegisterMediaId.TryGetValue(fact.RegisterMediaId, out string? mediaType)
                    ? mediaType
                    : string.Empty;
            string archivePurpose = fact.RegisterRecordId > 0
                && archivePurposeByRegisterRecordId.TryGetValue(fact.RegisterRecordId, out string? purpose)
                ? purpose
                : string.Empty;
            bool hasSourceNetworkOutbound = fact.RegisterRecordId > 0
                && hasSourceNetworkOutboundByRegisterRecordId.TryGetValue(fact.RegisterRecordId, out bool linked)
                && linked;
            int handlingFormRegisterRecordId = registerRecordIdByFactId.TryGetValue(fact.Id, out int resolvedRegisterRecordId)
                ? resolvedRegisterRecordId
                : fact.RegisterRecordId;
            bool isStockDirectFiling = handlingFormRegisterRecordId > 0
                && stockDirectRegisterRecordIds.Contains(handlingFormRegisterRecordId);

            bool isSimulated = string.Equals(
                fact.MediaKind,
                ArchiveRegisterDomainValues.MediaKindSimulated,
                StringComparison.Ordinal);
            int currentInArchive = isSimulated
                ? SimulatedInArchiveCopyCountSupport.ResolveCurrentInArchiveCopyCount(
                    fact.ContentCount,
                    copySnapshots.GetValueOrDefault(fact.Id) ?? new SimulatedFilingFactCopyCountSnapshot())
                : Math.Max(1, fact.ContentCount);
            var snapshot = copySnapshots.GetValueOrDefault(fact.Id) ?? new SimulatedFilingFactCopyCountSnapshot();
            string projectYear = fact.ProjectId is > 0
                && projectYearByProjectId.TryGetValue(fact.ProjectId.Value, out string? year)
                ? year
                : string.Empty;

            return new FilingLedgerRow
            {
                FilingFactId = fact.Id,
                FilingFactNo = fact.FilingFactNo,
                MediaKind = fact.MediaKind,
                FilingMethod = FilingLedgerFilingMethod.ResolveDisplay(hasSourceNetworkOutbound),
                HandlingForm = FilingLedgerHandlingForm.ResolveDisplay(isStockDirectFiling),
                RegisterMediaType = registerMediaType,
                MaterialCategory = supplement.MaterialCategory,
                SubCategory = supplement.SubCategory,
                DataOrganizationForm = supplement.DataOrganizationForm,
                ArchivePurpose = archivePurpose,
                RegisterRecordId = fact.RegisterRecordId,
                RegisterMediaId = fact.RegisterMediaId,
                MediaItemId = fact.MediaItemId,
                FormNo = fact.FormNo,
                MaterialName = fact.MaterialName,
                ProjectName = fact.ProjectName,
                ProjectYear = projectYear,
                ProvideUnit = fact.ProvideUnit,
                ApplicantName = fact.ApplicantName,
                ItemName = fact.ItemName,
                ConfidentialLevel = fact.ConfidentialLevel,
                ContentCount = fact.ContentCount,
                CurrentInArchiveCopyCount = currentInArchive,
                LostCopyCount = isSimulated ? snapshot.LostCopyCount : 0,
                PendingReturnCopyCount = isSimulated ? snapshot.PendingReturnCopyCount : 0,
                NoReturnCopyCount = isSimulated ? snapshot.NoReturnCopyCount : 0,
                ContainerKind = fact.ContainerKind,
                ContainerCode = fact.ContainerCode,
                StorageLocation = fact.StorageLocation,
                CabinetName = fact.CabinetName,
                BoxLocationCode = fact.BoxLocationCode,
                BoxSpecs = fact.BoxSpecs,
                StorageCarrierType = fact.StorageCarrierType,
                Disposition = fact.Disposition,
                MediumCode = fact.MediumCode,
                FilingStoragePath = fact.FilingStoragePath,
                DataSizeMb = fact.DataSizeMb,
                FiledAt = fact.FiledAt,
                FiledBy = fact.FiledBy,
                LifecycleStatus = fact.LifecycleStatus,
                CurrentContainerCode = string.IsNullOrWhiteSpace(fact.CurrentContainerCode)
                    ? fact.ContainerCode
                    : fact.CurrentContainerCode,
                CurrentStorageLocation = string.IsNullOrWhiteSpace(fact.CurrentStorageLocation)
                    ? fact.StorageLocation
                    : fact.CurrentStorageLocation,
                LifecycleUpdatedAt = fact.LifecycleUpdatedAt,
                LifecycleRemark = fact.LifecycleRemark,
                BorrowHintLevel = fact.BorrowHintLevel,
                BorrowHintText = fact.BorrowHintText,
                PrimaryFilingFactId = fact.PrimaryFilingFactId,
                ArchiveCopyRole = string.IsNullOrWhiteSpace(fact.ArchiveCopyRole)
                    ? FilingFactArchiveCopyRole.Original
                    : fact.ArchiveCopyRole
            };
        }

        /// <summary>
        /// 办理形式按形成该立档结果的建档申请判断。备份副本若未带回申请 Id，则沿用原件申请。
        /// </summary>
        private async Task<IReadOnlyDictionary<int, int>> ResolveRegisterRecordIdsForHandlingFormAsync(
            IReadOnlyList<YearlyArchiveFilingFact> facts)
        {
            var registerRecordIdByFactId = facts.ToDictionary(fact => fact.Id, fact => fact.RegisterRecordId);
            var unresolvedPrimaryIds = facts
                .Where(fact => fact.RegisterRecordId <= 0 && fact.PrimaryFilingFactId is > 0)
                .Select(fact => fact.PrimaryFilingFactId!.Value)
                .Where(id => !registerRecordIdByFactId.TryGetValue(id, out int registerRecordId) || registerRecordId <= 0)
                .Distinct()
                .ToList();
            if (unresolvedPrimaryIds.Count > 0)
            {
                var primaryFacts = await _filingFactRepository.GetFactsByIdsAsync(unresolvedPrimaryIds);
                foreach (var primary in primaryFacts)
                {
                    registerRecordIdByFactId[primary.Id] = primary.RegisterRecordId;
                }
            }

            foreach (var fact in facts)
            {
                if (fact.RegisterRecordId > 0
                    || fact.PrimaryFilingFactId is not int primaryId
                    || !registerRecordIdByFactId.TryGetValue(primaryId, out int primaryRegisterRecordId)
                    || primaryRegisterRecordId <= 0)
                {
                    continue;
                }

                registerRecordIdByFactId[fact.Id] = primaryRegisterRecordId;
            }

            return registerRecordIdByFactId;
        }

        private static FilingLedgerRegisterSupplement BuildRegisterSupplementFromMediaItem(
            YearlyArchiveRegisterMediaItem mediaItem)
        {
            var detail = mediaItem.ElectronicDetail;
            return new FilingLedgerRegisterSupplement
            {
                MediaType = mediaItem.MediaEntry?.MediaType?.Trim() ?? string.Empty,
                MaterialCategory = SimulatedMediaItemClassificationSupport.ResolveMaterialCategory(mediaItem),
                SubCategory = SimulatedMediaItemClassificationSupport.ResolveSubCategory(mediaItem),
                DataOrganizationForm = SimulatedMediaItemClassificationSupport.ResolveOrganizationFormDisplay(mediaItem),
            };
        }

        private sealed class FilingLedgerRegisterSupplement
        {
            public static FilingLedgerRegisterSupplement Empty { get; } = new();

            public string MediaType { get; init; } = string.Empty;

            public string MaterialCategory { get; init; } = string.Empty;

            public string SubCategory { get; init; } = string.Empty;

            public string DataOrganizationForm { get; init; } = string.Empty;
        }
    }
}
