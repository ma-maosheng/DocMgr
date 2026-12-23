using DocMgr.Data;
using DocMgr.Models.ArchiveContainers;
using DocMgr.Models.YearlyArchive;
using DocMgr.Repositories.Interfaces;
using DocMgr.Services.YearlyArchive;
using Microsoft.EntityFrameworkCore;

namespace DocMgr.Repositories.YearlyArchive;

public sealed class ArchiveFilingFactRepository : IArchiveFilingFactRepository
{
    private readonly AppDbContext _dbContext;

    public ArchiveFilingFactRepository(AppDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public Task<string?> GetLastFilingFactNoByPrefixAsync(string prefix)
    {
        return _dbContext.YearlyArchiveFilingFacts
            .AsNoTracking()
            .Where(fact => fact.FilingFactNo.StartsWith(prefix))
            .OrderByDescending(fact => fact.FilingFactNo)
            .Select(fact => fact.FilingFactNo)
            .FirstOrDefaultAsync();
    }

    public void AddFilingFacts(IEnumerable<YearlyArchiveFilingFact> facts)
    {
        ArgumentNullException.ThrowIfNull(facts);
        _dbContext.YearlyArchiveFilingFacts.AddRange(facts);
    }

    public Task<bool> ExistsBySourceLinkAsync(string sourceLinkType, int sourceLinkId)
    {
        return _dbContext.YearlyArchiveFilingFacts
            .AsNoTracking()
            .AnyAsync(fact => fact.SourceLinkType == sourceLinkType && fact.SourceLinkId == sourceLinkId);
    }

    public Task<int> SaveChangesAsync()
    {
        return _dbContext.SaveChangesAsync();
    }

    public Task<List<YearlyArchiveFilingFact>> SearchByRegisterCriteriaAsync(
        string mediaKind,
        RegisterDirectionSearchCriteria criteria)
    {
        ArgumentNullException.ThrowIfNull(criteria);

        IQueryable<YearlyArchiveFilingFact> query = _dbContext.YearlyArchiveFilingFacts
            .AsNoTracking()
            .Where(fact => fact.MediaKind == mediaKind);

        if (!string.IsNullOrWhiteSpace(criteria.Year))
        {
            string year = criteria.Year.Trim();
            query = query.Where(fact => fact.FiledAt.Year.ToString() == year
                                        || fact.ContainerCode.Contains(year));
        }

        if (criteria.ProjectId.HasValue)
        {
            query = query.Where(fact => fact.ProjectId == criteria.ProjectId.Value);
        }

        if (!string.IsNullOrWhiteSpace(criteria.LifecycleStatus))
        {
            string lifecycleStatus = criteria.LifecycleStatus.Trim();
            query = query.Where(fact => fact.LifecycleStatus == lifecycleStatus);

            // 「在库」兜底：所属容器已非 InUse（已清空/销号等）时不作为在库命中。
            if (string.Equals(lifecycleStatus, FilingFactLifecycleStatus.InArchive, StringComparison.Ordinal))
            {
                if (string.Equals(mediaKind, ArchiveRegisterDomainValues.MediaKindSimulated, StringComparison.Ordinal))
                {
                    query = query.Where(fact =>
                        fact.ContainerId <= 0
                        || !_dbContext.YearlyArchiveBoxes.Any(box =>
                            box.Id == fact.ContainerId
                            && box.ContainerLifecycleStatus != ArchiveContainerLifecycleStatus.InUse));
                }
                else if (string.Equals(mediaKind, ArchiveRegisterDomainValues.MediaKindElectronic, StringComparison.Ordinal))
                {
                    query = query.Where(fact =>
                        fact.ContainerId <= 0
                        || !_dbContext.YearlyElectronicArchiveUnits.Any(unit =>
                            unit.Id == fact.ContainerId
                            && unit.UnitLifecycleStatus != ArchiveContainerLifecycleStatus.InUse));
                }
            }
        }

        if (criteria.FiledFrom.HasValue)
        {
            query = query.Where(fact => fact.FiledAt >= criteria.FiledFrom.Value);
        }

        if (criteria.FiledTo.HasValue)
        {
            DateTime end = criteria.FiledTo.Value.Date.AddDays(1);
            query = query.Where(fact => fact.FiledAt < end);
        }

        if (!string.IsNullOrWhiteSpace(criteria.Keyword))
        {
            string keyword = criteria.Keyword.Trim();
            query = query.Where(fact =>
                fact.FormNo.Contains(keyword) ||
                fact.MaterialName.Contains(keyword) ||
                fact.ItemName.Contains(keyword) ||
                fact.ConfidentialLevel.Contains(keyword) ||
                fact.ProjectName.Contains(keyword) ||
                fact.ProvideUnit.Contains(keyword) ||
                fact.ApplicantName.Contains(keyword) ||
                fact.ContainerCode.Contains(keyword) ||
                fact.StorageLocation.Contains(keyword) ||
                fact.MediumCode.Contains(keyword));
        }

        if (!string.IsNullOrWhiteSpace(criteria.ConfidentialLevel))
        {
            string confidentialLevel = ArchiveRegisterDomainValues.NormalizeConfidentialLevel(criteria.ConfidentialLevel);
            query = query.Where(fact => fact.ConfidentialLevel == confidentialLevel);
        }

        if (!string.IsNullOrWhiteSpace(criteria.ContentEntryKeyword)
            && string.Equals(mediaKind, ArchiveRegisterDomainValues.MediaKindElectronic, StringComparison.Ordinal))
        {
            string likePattern = SearchWildcardPatternSupport.ToSqlLikePattern(criteria.ContentEntryKeyword);
            string entryKindFilter = criteria.ContentEntryKindFilter?.Trim() ?? string.Empty;

            query = query.Where(fact =>
                _dbContext.YearlyArchiveRegisterElectronicMediaItemEntries.Any(entry =>
                    entry.ElectronicMediaItemDetailId == fact.MediaItemId
                    && (entryKindFilter == string.Empty || entry.EntryKind == entryKindFilter)
                    && EF.Functions.Like(
                        entry.EntryName,
                        likePattern,
                        SearchWildcardPatternSupport.EscapeCharacterString)));
        }

        return query
            .OrderByDescending(fact => fact.FiledAt)
            .ThenByDescending(fact => fact.Id)
            .ToListAsync();
    }

    public async Task<List<YearlyArchiveFilingFact>> SearchLedgerAsync(FilingLedgerSearchCriteria criteria)
    {
        ArgumentNullException.ThrowIfNull(criteria);

        if (criteria.FilingFactId is int filingFactId and > 0)
        {
            return await _dbContext.YearlyArchiveFilingFacts
                .AsNoTracking()
                .Where(fact => fact.Id == filingFactId)
                .OrderByDescending(fact => fact.FiledAt)
                .ThenByDescending(fact => fact.Id)
                .ToListAsync();
        }

        IQueryable<YearlyArchiveFilingFact> ordered = BuildLedgerQuery(criteria)
            .OrderByDescending(fact => fact.FiledAt)
            .ThenByDescending(fact => fact.Id);
        if (criteria.PageSize > 0)
        {
            int page = Math.Max(1, criteria.PageNumber);
            ordered = ordered.Skip((page - 1) * criteria.PageSize).Take(criteria.PageSize);
        }

        return await ordered.ToListAsync();
    }

    public async Task<FilingLedgerMatchCounts> CountLedgerMatchesAsync(FilingLedgerSearchCriteria criteria)
    {
        ArgumentNullException.ThrowIfNull(criteria);

        if (criteria.FilingFactId is int filingFactId and > 0)
        {
            var matched = await _dbContext.YearlyArchiveFilingFacts
                .AsNoTracking()
                .Where(fact => fact.Id == filingFactId)
                .Select(fact => new { fact.MediaKind, fact.ArchiveCopyRole })
                .ToListAsync();
            return new FilingLedgerMatchCounts
            {
                TotalCount = matched.Count,
                SimulatedCount = matched.Count(fact => fact.MediaKind == ArchiveRegisterDomainValues.MediaKindSimulated),
                ElectronicCount = matched.Count(fact => fact.MediaKind == ArchiveRegisterDomainValues.MediaKindElectronic),
                BackupCount = matched.Count(fact => fact.ArchiveCopyRole == FilingFactArchiveCopyRole.Backup)
            };
        }

        IQueryable<YearlyArchiveFilingFact> query = BuildLedgerQuery(criteria);
        var counts = await query
            .GroupBy(_ => 1)
            .Select(group => new
            {
                TotalCount = group.Count(),
                SimulatedCount = group.Count(fact => fact.MediaKind == ArchiveRegisterDomainValues.MediaKindSimulated),
                ElectronicCount = group.Count(fact => fact.MediaKind == ArchiveRegisterDomainValues.MediaKindElectronic),
                BackupCount = group.Count(fact => fact.ArchiveCopyRole == FilingFactArchiveCopyRole.Backup)
            })
            .FirstOrDefaultAsync();

        return counts == null
            ? new FilingLedgerMatchCounts()
            : new FilingLedgerMatchCounts
            {
                TotalCount = counts.TotalCount,
                SimulatedCount = counts.SimulatedCount,
                ElectronicCount = counts.ElectronicCount,
                BackupCount = counts.BackupCount
            };
    }

    public Task<int> CountLedgerRowsBeforeAsync(
        FilingLedgerSearchCriteria criteria,
        DateTime filedAt,
        int filingFactId)
    {
        ArgumentNullException.ThrowIfNull(criteria);
        return BuildLedgerQuery(criteria).CountAsync(fact =>
            fact.FiledAt > filedAt
            || (fact.FiledAt == filedAt && fact.Id > filingFactId));
    }

    private IQueryable<YearlyArchiveFilingFact> BuildLedgerQuery(FilingLedgerSearchCriteria criteria)
    {
        IQueryable<YearlyArchiveFilingFact> query = _dbContext.YearlyArchiveFilingFacts.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(criteria.MediaKind))
        {
            string mediaKind = criteria.MediaKind.Trim();
            query = query.Where(fact => fact.MediaKind == mediaKind);
        }

        if (!string.IsNullOrWhiteSpace(criteria.FilingMethod))
        {
            string filingMethod = criteria.FilingMethod.Trim();
            if (string.Equals(filingMethod, FilingLedgerFilingMethod.OnNetwork, StringComparison.Ordinal))
            {
                query = query.Where(fact =>
                    fact.RegisterRecordId > 0
                    && _dbContext.YearlyArchiveRegisterRecords.Any(record =>
                        record.Id == fact.RegisterRecordId
                        && record.SourceNetworkOutboundRecordId != null
                        && record.SourceNetworkOutboundRecordId > 0));
            }
            else if (string.Equals(filingMethod, FilingLedgerFilingMethod.OffNetwork, StringComparison.Ordinal))
            {
                query = query.Where(fact =>
                    fact.RegisterRecordId <= 0
                    || !_dbContext.YearlyArchiveRegisterRecords.Any(record =>
                        record.Id == fact.RegisterRecordId
                        && record.SourceNetworkOutboundRecordId != null
                        && record.SourceNetworkOutboundRecordId > 0));
            }
        }

        query = ApplyHandlingFormFilter(query, criteria.HandlingForm);

        if (!string.IsNullOrWhiteSpace(criteria.FormNo))
        {
            string formNo = criteria.FormNo.Trim();
            query = query.Where(fact => fact.FormNo == formNo);
        }

        if (!string.IsNullOrWhiteSpace(criteria.Year))
        {
            string year = criteria.Year.Trim();
            if (int.TryParse(year, out int archiveYear))
            {
                string likePattern = FilingFactNoSupport.BuildArchiveYearLikePattern(archiveYear);
                query = query.Where(fact =>
                    EF.Functions.Like(
                        fact.FilingFactNo,
                        likePattern,
                        SearchWildcardPatternSupport.EscapeCharacterString));
            }
        }

        if (criteria.ProjectId.HasValue)
        {
            query = query.Where(fact => fact.ProjectId == criteria.ProjectId.Value);
        }

        if (!string.IsNullOrWhiteSpace(criteria.LifecycleStatus))
        {
            query = query.Where(fact => fact.LifecycleStatus == criteria.LifecycleStatus);
        }

        if (!string.IsNullOrWhiteSpace(criteria.ArchiveCopyRole))
        {
            query = query.Where(fact => fact.ArchiveCopyRole == criteria.ArchiveCopyRole);
        }

        if (!string.IsNullOrWhiteSpace(criteria.Keyword))
        {
            string keyword = criteria.Keyword.Trim();
            query = query.Where(fact =>
                fact.FilingFactNo.Contains(keyword) ||
                fact.FormNo.Contains(keyword) ||
                fact.MaterialName.Contains(keyword) ||
                fact.ItemName.Contains(keyword) ||
                fact.ConfidentialLevel.Contains(keyword) ||
                fact.ProjectName.Contains(keyword) ||
                fact.ProvideUnit.Contains(keyword) ||
                fact.ApplicantName.Contains(keyword) ||
                fact.ContainerCode.Contains(keyword) ||
                fact.CurrentContainerCode.Contains(keyword) ||
                fact.StorageLocation.Contains(keyword) ||
                fact.CurrentStorageLocation.Contains(keyword) ||
                fact.MediumCode.Contains(keyword) ||
                fact.FilingStoragePath.Contains(keyword) ||
                fact.CabinetName.Contains(keyword) ||
                fact.BoxLocationCode.Contains(keyword));
        }

        if (!string.IsNullOrWhiteSpace(criteria.ContentEntryKeyword))
        {
            if (string.Equals(
                    criteria.MediaKind?.Trim(),
                    ArchiveRegisterDomainValues.MediaKindSimulated,
                    StringComparison.Ordinal))
            {
                query = query.Where(fact => false);
            }
            else
            {
                string likePattern = SearchWildcardPatternSupport.ToSqlLikePattern(criteria.ContentEntryKeyword);
                query = query.Where(fact =>
                    fact.MediaKind == ArchiveRegisterDomainValues.MediaKindElectronic
                    && fact.MediaItemId > 0
                    && _dbContext.YearlyArchiveRegisterElectronicMediaItemEntries.Any(entry =>
                        entry.ElectronicMediaItemDetailId == fact.MediaItemId
                        && EF.Functions.Like(
                            entry.EntryName,
                            likePattern,
                            SearchWildcardPatternSupport.EscapeCharacterString)));
            }
        }

        return query;
    }

    public async Task<List<int>> GetDistinctLedgerArchiveYearsAsync()
    {
        var years = await _dbContext.Database.SqlQueryRaw<int>(
                """
                SELECT DISTINCT y AS [Value]
                FROM (
                    SELECT TRY_CAST(PARSENAME(REPLACE([FilingFactNo], N'-', N'.'), 2) AS int) AS y
                    FROM [YearlyArchiveFilingFacts]
                    WHERE [FilingFactNo] <> N''
                ) AS parsed
                WHERE y BETWEEN 1900 AND 2100
                """)
            .ToListAsync();
        return years
            .Distinct()
            .OrderByDescending(year => year)
            .ToList();
    }

    /// <summary>库内已有立档资料所对应项目的实施年度。</summary>
    public async Task<List<string>> GetDistinctLedgerImplementYearsAsync()
    {
        List<int> projectIds = await _dbContext.YearlyArchiveFilingFacts
            .AsNoTracking()
            .Where(fact => fact.ProjectId != null && fact.ProjectId > 0)
            .Select(fact => fact.ProjectId!.Value)
            .Distinct()
            .ToListAsync();

        if (projectIds.Count == 0)
        {
            return new List<string>();
        }

        List<string> years = await _dbContext.ProjectInfos
            .AsNoTracking()
            .Where(project => projectIds.Contains(project.Id))
            .Select(project => project.ImplementYear)
            .ToListAsync();

        return years
            .Select(year => year?.Trim() ?? string.Empty)
            .Where(year => year.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .OrderByDescending(year => year, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>已立档项目。可按档案年度或实施年度收窄；只返回带项目编号的项目。</summary>
    public async Task<List<FilingLedgerProjectFilterItem>> GetLedgerProjectsAsync(string? archiveYear, string? implementYear)
    {
        IQueryable<YearlyArchiveFilingFact> query = _dbContext.YearlyArchiveFilingFacts.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(archiveYear)
            && int.TryParse(archiveYear.Trim(), out int year))
        {
            string likePattern = FilingFactNoSupport.BuildArchiveYearLikePattern(year);
            query = query.Where(fact =>
                EF.Functions.Like(
                    fact.FilingFactNo,
                    likePattern,
                    SearchWildcardPatternSupport.EscapeCharacterString));
        }

        List<int> projectIds = await query
            .Where(fact => fact.ProjectId != null && fact.ProjectId > 0)
            .Select(fact => fact.ProjectId!.Value)
            .Distinct()
            .ToListAsync();

        if (projectIds.Count == 0)
        {
            return new List<FilingLedgerProjectFilterItem>();
        }

        var projects = await _dbContext.ProjectInfos
            .AsNoTracking()
            .Where(project => projectIds.Contains(project.Id))
            .Select(project => new { project.Id, project.ProjectName, project.ImplementYear })
            .ToListAsync();

        string? normalizedImplementYear = string.IsNullOrWhiteSpace(implementYear) ? null : implementYear.Trim();

        return projects
            .Select(project => new FilingLedgerProjectFilterItem
            {
                ProjectId = project.Id,
                ProjectName = project.ProjectName?.Trim() ?? string.Empty,
                ImplementYear = project.ImplementYear?.Trim() ?? string.Empty
            })
            .Where(project => project.ProjectId > 0 && !string.IsNullOrWhiteSpace(project.ProjectName))
            .Where(project => normalizedImplementYear == null
                || string.Equals(project.ImplementYear, normalizedImplementYear, StringComparison.Ordinal))
            .OrderBy(project => project.ProjectName, StringComparer.Ordinal)
            .ThenByDescending(project => project.ImplementYear, StringComparer.Ordinal)
            .ThenBy(project => project.ProjectId)
            .ToList();
    }

    public Task<List<YearlyArchiveRegisterMediaItem>> GetRegisterMediaItemsWithSupplementsAsync(
        IReadOnlyCollection<int> mediaItemIds)
    {
        if (mediaItemIds == null || mediaItemIds.Count == 0)
        {
            return Task.FromResult(new List<YearlyArchiveRegisterMediaItem>());
        }

        return _dbContext.YearlyArchiveRegisterMediaItems
            .AsNoTracking()
            .Where(item => mediaItemIds.Contains(item.Id))
            .Include(item => item.RegisterMaterial)
            .Include(item => item.MediaEntry)
                .ThenInclude(media => media!.Materials)
            .Include(item => item.ElectronicDetail)
            .Include(item => item.SimulatedDetail)
            .ToListAsync();
    }

    public Task<List<YearlyArchiveRegisterMedia>> GetRegisterMediasByIdsAsync(
        IReadOnlyCollection<int> registerMediaIds)
    {
        if (registerMediaIds == null || registerMediaIds.Count == 0)
        {
            return Task.FromResult(new List<YearlyArchiveRegisterMedia>());
        }

        return _dbContext.YearlyArchiveRegisterMedias
            .AsNoTracking()
            .Where(media => registerMediaIds.Contains(media.Id))
            .ToListAsync();
    }

    public async Task<IReadOnlyDictionary<int, string>> GetArchivePurposesByRegisterRecordIdsAsync(
        IReadOnlyCollection<int> registerRecordIds)
    {
        if (registerRecordIds == null || registerRecordIds.Count == 0)
        {
            return new Dictionary<int, string>();
        }

        var rows = await _dbContext.YearlyArchiveRegisterRecords
            .AsNoTracking()
            .Where(record => registerRecordIds.Contains(record.Id))
            .Select(record => new { record.Id, record.ArchivePurpose })
            .ToListAsync();

        return rows.ToDictionary(
            record => record.Id,
            record => record.ArchivePurpose?.Trim() ?? string.Empty);
    }

    public async Task<IReadOnlyDictionary<int, bool>> GetHasSourceNetworkOutboundByRegisterRecordIdsAsync(
        IReadOnlyCollection<int> registerRecordIds)
    {
        if (registerRecordIds == null || registerRecordIds.Count == 0)
        {
            return new Dictionary<int, bool>();
        }

        var rows = await _dbContext.YearlyArchiveRegisterRecords
            .AsNoTracking()
            .Where(record => registerRecordIds.Contains(record.Id))
            .Select(record => new
            {
                record.Id,
                HasSourceNetworkOutbound = record.SourceNetworkOutboundRecordId != null
                    && record.SourceNetworkOutboundRecordId > 0
            })
            .ToListAsync();

        return rows.ToDictionary(
            record => record.Id,
            record => record.HasSourceNetworkOutbound);
    }

    /// <summary>
    /// 按办理形式筛选。口径与台账展示一致：建档申请无审批/移交签字且未关联出网为存量直办；其余为申请审批。
    /// 备份副本未带回申请 Id 时，沿用原件申请。
    /// </summary>
    private IQueryable<YearlyArchiveFilingFact> ApplyHandlingFormFilter(
        IQueryable<YearlyArchiveFilingFact> query,
        string? handlingForm)
    {
        if (string.IsNullOrWhiteSpace(handlingForm))
        {
            return query;
        }

        string normalized = handlingForm.Trim();
        bool stockDirect = string.Equals(
            normalized,
            FilingLedgerHandlingForm.StockDirect,
            StringComparison.Ordinal);
        bool applicationApproval = string.Equals(
            normalized,
            FilingLedgerHandlingForm.ApplicationApproval,
            StringComparison.Ordinal);
        if (!stockDirect && !applicationApproval)
        {
            return query;
        }

        IQueryable<YearlyArchiveRegisterRecord> stockDirectRecords = WhereStockDirectRegister(
            _dbContext.YearlyArchiveRegisterRecords.AsNoTracking());

        if (stockDirect)
        {
            return query.Where(fact =>
                (fact.RegisterRecordId > 0
                    && stockDirectRecords.Any(record => record.Id == fact.RegisterRecordId))
                || (fact.RegisterRecordId <= 0
                    && fact.PrimaryFilingFactId != null
                    && fact.PrimaryFilingFactId > 0
                    && _dbContext.YearlyArchiveFilingFacts.Any(primary =>
                        primary.Id == fact.PrimaryFilingFactId
                        && primary.RegisterRecordId > 0
                        && stockDirectRecords.Any(record => record.Id == primary.RegisterRecordId))));
        }

        return query.Where(fact =>
            !((fact.RegisterRecordId > 0
                && stockDirectRecords.Any(record => record.Id == fact.RegisterRecordId))
            || (fact.RegisterRecordId <= 0
                && fact.PrimaryFilingFactId != null
                && fact.PrimaryFilingFactId > 0
                && _dbContext.YearlyArchiveFilingFacts.Any(primary =>
                    primary.Id == fact.PrimaryFilingFactId
                    && primary.RegisterRecordId > 0
                    && stockDirectRecords.Any(record => record.Id == primary.RegisterRecordId)))));
    }

    /// <summary>
    /// 存量直办建档申请：未关联出网，且审批、移交签字均为空。
    /// </summary>
    private static IQueryable<YearlyArchiveRegisterRecord> WhereStockDirectRegister(
        IQueryable<YearlyArchiveRegisterRecord> records)
    {
        return records.Where(record =>
            (record.SourceNetworkOutboundRecordId == null || record.SourceNetworkOutboundRecordId <= 0)
            && (record.ProductionHead == null || record.ProductionHead.Trim() == string.Empty)
            && (record.ArchiveRoomHead == null || record.ArchiveRoomHead.Trim() == string.Empty)
            && (record.ArchiveDeputyPresident == null || record.ArchiveDeputyPresident.Trim() == string.Empty)
            && (record.DeptHead == null || record.DeptHead.Trim() == string.Empty)
            && (record.Deliverer == null || record.Deliverer.Trim() == string.Empty));
    }

    /// <inheritdoc />
    public async Task<IReadOnlySet<int>> GetStockDirectRegisterRecordIdsAsync(
        IReadOnlyCollection<int> registerRecordIds)
    {
        if (registerRecordIds == null || registerRecordIds.Count == 0)
        {
            return new HashSet<int>();
        }

        List<int> ids = registerRecordIds.Where(id => id > 0).Distinct().ToList();
        if (ids.Count == 0)
        {
            return new HashSet<int>();
        }

        // 申请审批办结前必有下列签字；出网转入建档同样带审批签字。
        // 存量硬盘/光盘/文本直办跳过审批，这些字段保持空白，且不关联出网申请。
        List<int> stockDirectIds = await WhereStockDirectRegister(
                _dbContext.YearlyArchiveRegisterRecords.AsNoTracking())
            .Where(record => ids.Contains(record.Id))
            .Select(record => record.Id)
            .ToListAsync();

        return stockDirectIds.ToHashSet();
    }

    /// <summary>按项目 ID 批量取实施年度（ImplementYear）。</summary>
    public async Task<IReadOnlyDictionary<int, string>> GetProjectImplementYearsByIdsAsync(
        IReadOnlyCollection<int> projectIds)
    {
        if (projectIds == null || projectIds.Count == 0)
        {
            return new Dictionary<int, string>();
        }

        List<int> ids = projectIds.Where(id => id > 0).Distinct().ToList();
        if (ids.Count == 0)
        {
            return new Dictionary<int, string>();
        }

        return await _dbContext.ProjectInfos
            .AsNoTracking()
            .Where(project => ids.Contains(project.Id))
            .ToDictionaryAsync(
                project => project.Id,
                project => project.ImplementYear?.Trim() ?? string.Empty);
    }

    public Task<List<YearlyArchiveRegisterElectronicMediaItemEntry>> GetElectronicContentEntriesByMediaItemIdsAsync(
        IReadOnlyCollection<int> mediaItemIds)
    {
        if (mediaItemIds == null || mediaItemIds.Count == 0)
        {
            return Task.FromResult(new List<YearlyArchiveRegisterElectronicMediaItemEntry>());
        }

        return _dbContext.YearlyArchiveRegisterElectronicMediaItemEntries
            .AsNoTracking()
            .Where(entry => mediaItemIds.Contains(entry.ElectronicMediaItemDetailId))
            .OrderBy(entry => entry.ElectronicMediaItemDetailId)
            .ThenBy(entry => entry.SortOrder)
            .ThenBy(entry => entry.EntryName)
            .ToListAsync();
    }

    public Task<List<YearlyArchiveRegisterElectronicMediaItemEntry>> GetElectronicContentEntriesByIdsAsync(
        IReadOnlyCollection<int> entryIds)
    {
        if (entryIds == null || entryIds.Count == 0)
        {
            return Task.FromResult(new List<YearlyArchiveRegisterElectronicMediaItemEntry>());
        }

        return _dbContext.YearlyArchiveRegisterElectronicMediaItemEntries
            .AsNoTracking()
            .Where(entry => entryIds.Contains(entry.Id))
            .OrderBy(entry => entry.ElectronicMediaItemDetailId)
            .ThenBy(entry => entry.SortOrder)
            .ThenBy(entry => entry.EntryName)
            .ToListAsync();
    }

    public Task<List<YearlyArchiveFilingFact>> SearchByContainerCriteriaAsync(
        string mediaKind,
        ContainerDirectionSearchCriteria criteria)
    {
        ArgumentNullException.ThrowIfNull(criteria);

        IQueryable<YearlyArchiveFilingFact> query = _dbContext.YearlyArchiveFilingFacts
            .AsNoTracking()
            .Where(fact => fact.MediaKind == mediaKind);

        if (!string.IsNullOrWhiteSpace(criteria.Year))
        {
            string year = criteria.Year.Trim();
            query = query.Where(fact => fact.FiledAt.Year.ToString() == year
                                        || fact.ContainerCode.Contains(year));
        }

        if (!string.IsNullOrWhiteSpace(criteria.ContainerCode))
        {
            string code = criteria.ContainerCode.Trim();
            query = criteria.SearchCurrentLocation
                ? query.Where(fact =>
                    fact.CurrentContainerCode.Contains(code) || fact.ContainerCode.Contains(code))
                : query.Where(fact => fact.ContainerCode.Contains(code));
        }

        if (!string.IsNullOrWhiteSpace(criteria.StorageLocation))
        {
            string location = criteria.StorageLocation.Trim();
            query = criteria.SearchCurrentLocation
                ? query.Where(fact =>
                    fact.CurrentStorageLocation.Contains(location) || fact.StorageLocation.Contains(location))
                : query.Where(fact =>
                    fact.StorageLocation.Contains(location) || fact.BoxLocationCode.Contains(location));
        }

        if (!string.IsNullOrWhiteSpace(criteria.MediumCode))
        {
            string mediumCode = criteria.MediumCode.Trim();
            query = query.Where(fact => fact.MediumCode.Contains(mediumCode));
        }

        if (!string.IsNullOrWhiteSpace(criteria.StorageCarrierType))
        {
            string carrier = criteria.StorageCarrierType.Trim();
            query = query.Where(fact => fact.StorageCarrierType == carrier);
        }

        if (!string.IsNullOrWhiteSpace(criteria.Keyword))
        {
            string keyword = criteria.Keyword.Trim();
            query = query.Where(fact =>
                fact.ItemName.Contains(keyword) ||
                fact.ContainerCode.Contains(keyword) ||
                fact.StorageLocation.Contains(keyword) ||
                fact.MediumCode.Contains(keyword) ||
                fact.FilingStoragePath.Contains(keyword));
        }

        return query
            .OrderByDescending(fact => fact.FiledAt)
            .ThenByDescending(fact => fact.Id)
            .ToListAsync();
    }

    public Task<List<YearlyArchiveFilingFact>> GetFactsByMediaItemIdsAsync(IReadOnlyCollection<int> mediaItemIds)
    {
        if (mediaItemIds == null || mediaItemIds.Count == 0)
        {
            return Task.FromResult(new List<YearlyArchiveFilingFact>());
        }

        return _dbContext.YearlyArchiveFilingFacts
            .AsNoTracking()
            .Where(fact => mediaItemIds.Contains(fact.MediaItemId))
            .OrderByDescending(fact => fact.FiledAt)
            .ThenByDescending(fact => fact.Id)
            .ToListAsync();
    }

    public Task<List<YearlyArchiveFilingFact>> GetFactsByIdsAsync(IReadOnlyCollection<int> filingFactIds)
    {
        if (filingFactIds == null || filingFactIds.Count == 0)
        {
            return Task.FromResult(new List<YearlyArchiveFilingFact>());
        }

        return _dbContext.YearlyArchiveFilingFacts
            .AsNoTracking()
            .Where(fact => filingFactIds.Contains(fact.Id))
            .ToListAsync();
    }

    /// <inheritdoc />
    public Task<List<YearlyArchiveFilingFact>> GetWithdrawableFactsByCurrentContainerCodesAsync(
        string mediaKind,
        IReadOnlyCollection<string> containerCodes)
    {
        if (string.IsNullOrWhiteSpace(mediaKind) || containerCodes == null || containerCodes.Count == 0)
        {
            return Task.FromResult(new List<YearlyArchiveFilingFact>());
        }

        var codes = containerCodes
            .Where(code => !string.IsNullOrWhiteSpace(code))
            .Select(code => code.Trim())
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (codes.Count == 0)
        {
            return Task.FromResult(new List<YearlyArchiveFilingFact>());
        }

        string kind = mediaKind.Trim();
        return _dbContext.YearlyArchiveFilingFacts
            .AsNoTracking()
            .Where(fact => fact.MediaKind == kind
                && (fact.LifecycleStatus == FilingFactLifecycleStatus.InArchive
                    || fact.LifecycleStatus == FilingFactLifecycleStatus.Borrowed)
                && ((fact.CurrentContainerCode != "" && codes.Contains(fact.CurrentContainerCode))
                    || (fact.CurrentContainerCode == "" && codes.Contains(fact.ContainerCode))))
            .OrderBy(fact => fact.FormNo)
            .ThenBy(fact => fact.ItemName)
            .ThenBy(fact => fact.Id)
            .ToListAsync();
    }

    /// <inheritdoc />
    public async Task<int?> GetRegisterRecordIdAsync(int filingFactId)
    {
        if (filingFactId <= 0)
        {
            return null;
        }

        int registerRecordId = await _dbContext.YearlyArchiveFilingFacts
            .AsNoTracking()
            .Where(fact => fact.Id == filingFactId)
            .Select(fact => fact.RegisterRecordId)
            .FirstOrDefaultAsync();
        return registerRecordId > 0 ? registerRecordId : null;
    }

    public async Task<IReadOnlyDictionary<int, int>> GetRegisterMediaStockCountsByIdsAsync(
        IReadOnlyCollection<int> registerMediaIds)
    {
        if (registerMediaIds == null || registerMediaIds.Count == 0)
        {
            return new Dictionary<int, int>();
        }

        var rows = await _dbContext.YearlyArchiveRegisterMedias
            .AsNoTracking()
            .Where(media => registerMediaIds.Contains(media.Id))
            .Select(media => new { media.Id, media.MediaCount })
            .ToListAsync();

        return rows.ToDictionary(row => row.Id, row => row.MediaCount);
    }

    public Task<List<YearlyArchiveFilingFact>> GetBackupFactsByPrimaryIdsAsync(IReadOnlyCollection<int> primaryFilingFactIds)
    {
        if (primaryFilingFactIds == null || primaryFilingFactIds.Count == 0)
        {
            return Task.FromResult(new List<YearlyArchiveFilingFact>());
        }

        return _dbContext.YearlyArchiveFilingFacts
            .AsNoTracking()
            .Where(fact => fact.PrimaryFilingFactId != null
                           && primaryFilingFactIds.Contains(fact.PrimaryFilingFactId.Value))
            .OrderBy(fact => fact.PrimaryFilingFactId)
            .ThenBy(fact => fact.FiledAt)
            .ThenBy(fact => fact.Id)
            .ToListAsync();
    }

    public Task<string?> GetLastResultSetNoByPrefixAsync(string prefix)
    {
        return _dbContext.YearlyArchiveSearchResultSets
            .AsNoTracking()
            .Where(set => set.ResultSetNo.StartsWith(prefix))
            .OrderByDescending(set => set.ResultSetNo)
            .Select(set => set.ResultSetNo)
            .FirstOrDefaultAsync();
    }

    public void AddResultSet(YearlyArchiveSearchResultSet resultSet)
    {
        ArgumentNullException.ThrowIfNull(resultSet);
        _dbContext.YearlyArchiveSearchResultSets.Add(resultSet);
    }

    public async Task<List<SearchPoolListItem>> SearchResultSetsAsync(
        string mediaKind,
        SearchPoolListCriteria criteria,
        int currentUserId,
        bool isArchiveAdmin)
    {
        ArgumentNullException.ThrowIfNull(criteria);

        IQueryable<YearlyArchiveSearchResultSet> query = _dbContext.YearlyArchiveSearchResultSets
            .AsNoTracking()
            .Where(set => set.MediaKind == mediaKind);

        if (!isArchiveAdmin || criteria.OnlyMine)
        {
            query = query.Where(set => set.CreatedByUserId == currentUserId);
        }

        string keyword = criteria.Keyword?.Trim() ?? string.Empty;
        if (!string.IsNullOrEmpty(keyword))
        {
            query = query.Where(set =>
                set.Name.Contains(keyword)
                || set.ResultSetNo.Contains(keyword)
                || set.Remarks.Contains(keyword)
                || set.CreatedByName.Contains(keyword));
        }

        if (!string.IsNullOrWhiteSpace(criteria.Status))
        {
            query = query.Where(set => set.Status == criteria.Status);
        }

        if (!string.IsNullOrWhiteSpace(criteria.Year)
            && !string.Equals(criteria.Year.Trim(), "全部年度", StringComparison.Ordinal))
        {
            string year = criteria.Year.Trim();
            query = query.Where(set => set.Items.Any(item =>
                _dbContext.YearlyArchiveFilingFacts.Any(fact =>
                    fact.Id == item.FilingFactId
                    && (fact.FiledAt.Year.ToString() == year || fact.ContainerCode.Contains(year)))));
        }

        var rows = await query
            .OrderByDescending(set => set.UpdatedAt ?? set.CreatedAt)
            .ThenByDescending(set => set.Id)
            .Select(set => new SearchPoolListItem
            {
                Id = set.Id,
                ResultSetNo = set.ResultSetNo,
                Name = set.Name,
                MediaKind = set.MediaKind,
                Status = set.Status,
                StatusDisplay = MapResultSetStatus(set.Status),
                CreatedByName = set.CreatedByName,
                CreatedAt = set.CreatedAt,
                UpdatedAt = set.UpdatedAt,
                Remarks = set.Remarks,
                ItemCount = set.Items.Count
            })
            .ToListAsync();

        return rows;
    }

    public Task<YearlyArchiveSearchResultSet?> GetResultSetWithItemsAsync(int resultSetId)
    {
        return _dbContext.YearlyArchiveSearchResultSets
            .Include(set => set.Items.OrderBy(item => item.SortOrder).ThenBy(item => item.Id))
            .FirstOrDefaultAsync(set => set.Id == resultSetId);
    }

    public Task<YearlyArchiveSearchResultSet?> GetResultSetWithItemsAsNoTrackingAsync(int resultSetId)
    {
        return _dbContext.YearlyArchiveSearchResultSets
            .AsNoTracking()
            .Include(set => set.Items.OrderBy(item => item.SortOrder).ThenBy(item => item.Id))
            .FirstOrDefaultAsync(set => set.Id == resultSetId);
    }

    public async Task<bool> DeleteResultSetAsync(int resultSetId)
    {
        var resultSet = await _dbContext.YearlyArchiveSearchResultSets
            .FirstOrDefaultAsync(set => set.Id == resultSetId);

        if (resultSet == null)
        {
            return false;
        }

        _dbContext.YearlyArchiveSearchResultSets.Remove(resultSet);
        return true;
    }

    public Task SaveResultSetChangesAsync()
    {
        return _dbContext.SaveChangesAsync();
    }


    public async Task UpdateFilingFactLifecycleAsync(
        int filingFactId,
        string lifecycleStatus,
        string borrowHintLevel,
        string borrowHintText,
        string operatedBy)
    {
        var fact = await _dbContext.YearlyArchiveFilingFacts
            .FirstOrDefaultAsync(item => item.Id == filingFactId);

        if (fact == null)
        {
            return;
        }

        fact.LifecycleStatus = lifecycleStatus;
        fact.BorrowHintLevel = borrowHintLevel;
        fact.BorrowHintText = borrowHintText;
        fact.BorrowHintUpdatedAt = DateTime.Now;
        fact.LifecycleUpdatedAt = DateTime.Now;
        fact.LifecycleRemark = $"资料出库：{operatedBy}";
        await _dbContext.SaveChangesAsync();
    }

    public async Task UpdateFilingFactLifecyclesAsync(
        IReadOnlyList<FilingFactLifecycleUpdate> updates,
        string operatedBy,
        string? businessLabel = null)
    {
        if (updates.Count == 0)
        {
            return;
        }

        var ids = updates.Select(update => update.FilingFactId).Distinct().ToList();
        var facts = await _dbContext.YearlyArchiveFilingFacts
            .Where(fact => ids.Contains(fact.Id))
            .ToDictionaryAsync(fact => fact.Id);

        DateTime now = DateTime.Now;
        string label = string.IsNullOrWhiteSpace(businessLabel) ? "资料出库" : businessLabel.Trim();
        string defaultLifecycleRemark = $"{label}：{operatedBy}";

        foreach (var update in updates)
        {
            if (!facts.TryGetValue(update.FilingFactId, out var fact))
            {
                continue;
            }

            fact.LifecycleStatus = update.LifecycleStatus;
            fact.BorrowHintLevel = update.BorrowHintLevel;
            fact.BorrowHintText = update.BorrowHintText;
            fact.BorrowHintUpdatedAt = now;
            fact.LifecycleUpdatedAt = now;
            fact.LifecycleRemark = string.IsNullOrWhiteSpace(update.LifecycleRemark)
                ? defaultLifecycleRemark
                : $"{update.LifecycleRemark.Trim()}（{operatedBy}）";
        }

        await _dbContext.SaveChangesAsync();
    }

    private static string MapResultSetStatus(string status) => status switch
    {
        ArchiveSearchResultSetStatus.Draft => "草稿",
        ArchiveSearchResultSetStatus.Confirmed => "已确认",
        ArchiveSearchResultSetStatus.Referenced => "已引用",
        _ => status
    };

    internal static YearlyArchiveFilingFact BuildSimulatedFactFromLink(
        YearlyArchiveBoxMediaItemLink link,
        YearlyArchiveBox box,
        YearlyArchiveRegisterMediaItem mediaItem)
    {
        var record = mediaItem.MediaEntry?.RegisterRecord;
        var mediaEntry = mediaItem.MediaEntry;
        DateTime filedAt = link.CreatedAt == default ? box.ArchivedDate : link.CreatedAt;
        string storageLocation = box.BoxLocationCode?.Trim() ?? string.Empty;
        ArchiveSlotLocationSupport.TryParseSlotLocation(
            storageLocation, out string cabinetName, out _, out _, out _);

        return new YearlyArchiveFilingFact
        {
            FilingFactNo = string.Empty,
            MediaKind = ArchiveRegisterDomainValues.MediaKindSimulated,
            RegisterRecordId = record?.Id ?? 0,
            RegisterMediaId = mediaEntry?.Id ?? mediaItem.YearlyArchiveRegisterMediaId,
            MediaItemId = mediaItem.Id,
            FormNo = record?.FormNo?.Trim() ?? string.Empty,
            MaterialName = ArchiveRegisterMaterialSummarySupport.ResolveItemMaterialName(mediaItem),
            ProjectId = record?.ProjectId,
            ProjectName = record?.ProjectName?.Trim() ?? box.ProjectName?.Trim() ?? string.Empty,
            ProvideUnit = mediaItem.ProvideUnit?.Trim() ?? string.Empty,
            ApplicantName = record?.ApplicantName?.Trim() ?? string.Empty,
            ItemName = mediaItem.ContentDesc?.Trim() ?? string.Empty,
            ConfidentialLevel = ArchiveRegisterDomainValues.NormalizeConfidentialLevel(mediaItem.ConfidentialLevel),
            ContentCount = mediaItem.ContentCount,
            ContainerKind = ArchiveContainerKind.ArchiveBox,
            ContainerId = box.Id,
            ContainerCode = box.ArchiveSequenceNo?.Trim() ?? string.Empty,
            StorageLocation = storageLocation,
            CabinetName = cabinetName,
            BoxLocationCode = storageLocation,
            BoxSpecs = box.Specs?.Trim() ?? string.Empty,
            FiledAt = filedAt,
            FiledBy = box.ArchivedBy?.Trim() ?? string.Empty,
            SourceLinkType = FilingFactSourceLinkType.BoxMediaItemLink,
            SourceLinkId = link.Id,
            LifecycleStatus = FilingFactLifecycleStatus.InArchive,
            CurrentContainerCode = box.ArchiveSequenceNo?.Trim() ?? string.Empty,
            CurrentStorageLocation = box.BoxLocationCode?.Trim() ?? string.Empty,
            BorrowHintLevel = FilingFactBorrowHintLevel.Unknown,
            ArchiveCopyRole = FilingFactArchiveCopyRole.Original,
            CreatedAt = DateTime.Now
        };
    }

    internal static YearlyArchiveFilingFact BuildElectronicFactFromLink(
        YearlyElectronicArchiveUnitMediaItemLink link,
        YearlyElectronicArchiveUnit unit,
        YearlyArchiveRegisterMediaItem mediaItem)
    {
        var record = mediaItem.MediaEntry?.RegisterRecord;
        var mediaEntry = mediaItem.MediaEntry;
        DateTime filedAt = link.CreatedAt == default ? unit.ArchivedDate : link.CreatedAt;

        var fact = new YearlyArchiveFilingFact
        {
            FilingFactNo = string.Empty,
            MediaKind = ArchiveRegisterDomainValues.MediaKindElectronic,
            RegisterRecordId = record?.Id ?? 0,
            RegisterMediaId = mediaEntry?.Id ?? mediaItem.YearlyArchiveRegisterMediaId,
            MediaItemId = mediaItem.Id,
            FormNo = link.FormNo?.Trim() ?? record?.FormNo?.Trim() ?? string.Empty,
            MaterialName = !string.IsNullOrWhiteSpace(link.MaterialName)
                ? link.MaterialName.Trim()
                : ArchiveRegisterMaterialSummarySupport.ResolveItemMaterialName(mediaItem),
            ProjectId = record?.ProjectId,
            ProjectName = record?.ProjectName?.Trim() ?? string.Empty,
            ProvideUnit = mediaItem.ProvideUnit?.Trim() ?? string.Empty,
            ApplicantName = record?.ApplicantName?.Trim() ?? string.Empty,
            ItemName = link.ItemName?.Trim() ?? mediaItem.ContentDesc?.Trim() ?? string.Empty,
            ConfidentialLevel = ArchiveRegisterDomainValues.NormalizeConfidentialLevel(mediaItem.ConfidentialLevel),
            ContentCount = mediaItem.ContentCount,
            ContainerKind = ArchiveContainerKind.ElectronicBag,
            ContainerId = unit.Id,
            ContainerCode = unit.ElectronicArchiveNo?.Trim() ?? string.Empty,
            StorageLocation = unit.StorageLocation?.Trim() ?? string.Empty,
            StorageCarrierType = unit.StorageCarrierType?.Trim() ?? string.Empty,
            Disposition = unit.Disposition?.Trim() ?? mediaEntry?.Disposition?.Trim() ?? string.Empty,
            MediumCode = link.MediumCode?.Trim() ?? string.Empty,
            FilingStoragePath = link.FilingStoragePath?.Trim() ?? string.Empty,
            DataSizeMb = link.DataSizeMb,
            FiledAt = filedAt,
            FiledBy = unit.ArchivedBy?.Trim() ?? string.Empty,
            SourceLinkType = FilingFactSourceLinkType.ElectronicMediaItemLink,
            SourceLinkId = link.Id,
            LifecycleStatus = FilingFactLifecycleStatus.InArchive,
            CurrentContainerCode = unit.ElectronicArchiveNo?.Trim() ?? string.Empty,
            CurrentStorageLocation = unit.StorageLocation?.Trim() ?? string.Empty,
            BorrowHintLevel = FilingFactBorrowHintLevel.Unknown,
            ArchiveCopyRole = FilingFactArchiveCopyRole.Original,
            CreatedAt = DateTime.Now
        };

        ElectronicMediumCatalog.AssignFactMedium(fact, link);
        return fact;
    }
}
