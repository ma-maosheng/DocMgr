using DocMgr.Data;
using DocMgr.Models.YearlyArchive;
using DocMgr.Repositories.Interfaces;
using DocMgr.Services.Interfaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace DocMgr.Services.YearlyArchive
{
    /// <summary>
    /// 改正存量直办子项的资料类型和所属子类。只写该立档事实自己的介质明细。
    /// </summary>
    public sealed class StockDirectClassificationMaintenanceService : IStockDirectClassificationMaintenanceService
    {
        private const int MaxErrorLines = 8;

        private readonly AppDbContext _dbContext;
        private readonly IArchiveFilingFactRepository _filingFactRepository;
        private readonly IArchiveRegisterService _archiveRegisterService;
        private readonly IUserContextService _userContextService;

        public StockDirectClassificationMaintenanceService(
            AppDbContext dbContext,
            IArchiveFilingFactRepository filingFactRepository,
            IArchiveRegisterService archiveRegisterService,
            IUserContextService userContextService)
        {
            _dbContext = dbContext;
            _filingFactRepository = filingFactRepository;
            _archiveRegisterService = archiveRegisterService;
            _userContextService = userContextService;
        }

        /// <inheritdoc />
        public async Task<StockDirectClassificationMaintenanceResult> UpdateAsync(
            IReadOnlyList<StockDirectClassificationChange> changes)
        {
            if (!ArchiveRegisterBusinessRules.IsArchiveAdminUser(_userContextService.CurrentUser))
            {
                return StockDirectClassificationMaintenanceResult.Fail("仅资料管理员可维护存量直办的资料类型和所属子类。");
            }

            if (changes == null || changes.Count == 0)
            {
                return StockDirectClassificationMaintenanceResult.Fail("没有要保存的分类。");
            }

            List<string> errors = new();
            Dictionary<int, (string Category, string SubCategory)> requested = new();
            foreach (StockDirectClassificationChange change in changes)
            {
                if (change.FilingFactId <= 0)
                {
                    AddError(errors, "存在无效的立档记录。");
                    continue;
                }

                string category = change.MaterialCategory?.Trim() ?? string.Empty;
                string subCategory = change.SubCategory?.Trim() ?? string.Empty;
                if (requested.TryGetValue(change.FilingFactId, out (string Category, string SubCategory) existing)
                    && (!string.Equals(existing.Category, category, StringComparison.Ordinal)
                        || !string.Equals(existing.SubCategory, subCategory, StringComparison.Ordinal)))
                {
                    AddError(errors, $"立档事实 {change.FilingFactId} 提交了互相冲突的分类。");
                    continue;
                }

                requested[change.FilingFactId] = (category, subCategory);
            }

            if (errors.Count > 0)
            {
                return StockDirectClassificationMaintenanceResult.Fail(FormatErrors(errors));
            }

            List<YearlyArchiveFilingFact> facts = await _filingFactRepository.GetFactsByIdsAsync(requested.Keys);
            Dictionary<int, YearlyArchiveFilingFact> factById = facts.ToDictionary(fact => fact.Id);
            foreach (int filingFactId in requested.Keys)
            {
                if (!factById.ContainsKey(filingFactId))
                {
                    AddError(errors, $"找不到立档事实 {filingFactId}。");
                }
            }

            if (errors.Count > 0)
            {
                return StockDirectClassificationMaintenanceResult.Fail(FormatErrors(errors));
            }

            Dictionary<int, int> registerRecordIdByFactId = await ResolveRegisterRecordIdsAsync(facts);
            List<int> registerRecordIds = registerRecordIdByFactId.Values.Where(id => id > 0).Distinct().ToList();
            IReadOnlySet<int> stockDirectRegisterRecordIds =
                await _filingFactRepository.GetStockDirectRegisterRecordIdsAsync(registerRecordIds);
            ArchiveRegisterPageDomainOptions pageOptions = await _archiveRegisterService.GetPageDomainOptionsAsync();

            var targetByMediaItemId = new Dictionary<int, (string Category, string SubCategory, string FilingFactNo, string MediaKind)>();
            foreach ((int filingFactId, (string Category, string SubCategory) requestedValue) in requested)
            {
                YearlyArchiveFilingFact fact = factById[filingFactId];
                string filingFactNo = string.IsNullOrWhiteSpace(fact.FilingFactNo)
                    ? filingFactId.ToString()
                    : fact.FilingFactNo.Trim();
                int registerRecordId = registerRecordIdByFactId.TryGetValue(fact.Id, out int resolvedRegisterRecordId)
                    ? resolvedRegisterRecordId
                    : fact.RegisterRecordId;
                if (registerRecordId <= 0 || !stockDirectRegisterRecordIds.Contains(registerRecordId))
                {
                    AddError(errors, $"立档编号 {filingFactNo} 不是存量直办，不能在此维护。");
                    continue;
                }

                if (fact.MediaItemId <= 0)
                {
                    AddError(errors, $"立档编号 {filingFactNo} 没有资料子项，不能维护分类。");
                    continue;
                }

                string? category = StockDirectClassificationMaintenanceSupport.Canonical(
                    requestedValue.Category,
                    StockDirectClassificationMaintenanceSupport.ResolveMaterialCategoryOptions(fact.MediaKind, pageOptions));
                if (category == null)
                {
                    AddError(errors, $"立档编号 {filingFactNo} 的资料类型不在域值中。");
                    continue;
                }

                IReadOnlyList<string> subCategoryOptions = StockDirectClassificationMaintenanceSupport.ResolveSubCategoryOptions(
                    fact.MediaKind,
                    category,
                    pageOptions);
                string? subCategory = StockDirectClassificationMaintenanceSupport.Canonical(
                    requestedValue.SubCategory,
                    subCategoryOptions);
                if (subCategory == null)
                {
                    AddError(errors, $"立档编号 {filingFactNo} 的所属子类与资料类型不匹配。");
                    continue;
                }

                if (targetByMediaItemId.TryGetValue(
                        fact.MediaItemId,
                        out (string Category, string SubCategory, string FilingFactNo, string MediaKind) existing)
                    && (!string.Equals(existing.Category, category, StringComparison.Ordinal)
                        || !string.Equals(existing.SubCategory, subCategory, StringComparison.Ordinal)))
                {
                    AddError(errors, $"立档编号 {filingFactNo} 与 {existing.FilingFactNo} 指向同一资料子项，分类不一致。");
                    continue;
                }

                targetByMediaItemId[fact.MediaItemId] = (category, subCategory, filingFactNo, fact.MediaKind?.Trim() ?? string.Empty);
            }

            if (errors.Count > 0)
            {
                return StockDirectClassificationMaintenanceResult.Fail(FormatErrors(errors));
            }

            List<int> mediaItemIds = targetByMediaItemId.Keys.ToList();
            List<YearlyArchiveRegisterElectronicMediaItemDetail> electronicDetails = await _dbContext
                .YearlyArchiveRegisterElectronicMediaItemDetails
                .Where(detail => mediaItemIds.Contains(detail.MediaItemId))
                .ToListAsync();
            List<YearlyArchiveRegisterSimulatedMediaItemDetail> simulatedDetails = await _dbContext
                .YearlyArchiveRegisterSimulatedMediaItemDetails
                .Where(detail => mediaItemIds.Contains(detail.MediaItemId))
                .ToListAsync();
            Dictionary<int, YearlyArchiveRegisterElectronicMediaItemDetail> electronicById =
                electronicDetails.ToDictionary(detail => detail.MediaItemId);
            Dictionary<int, YearlyArchiveRegisterSimulatedMediaItemDetail> simulatedById =
                simulatedDetails.ToDictionary(detail => detail.MediaItemId);

            var pendingElectronic = new List<(YearlyArchiveRegisterElectronicMediaItemDetail Detail, string Category, string SubCategory)>();
            var pendingSimulated = new List<(YearlyArchiveRegisterSimulatedMediaItemDetail Detail, string Category, string SubCategory)>();
            foreach ((int mediaItemId, (string Category, string SubCategory, string FilingFactNo, string MediaKind) target) in targetByMediaItemId)
            {
                if (StockDirectClassificationMaintenanceSupport.IsElectronic(target.MediaKind))
                {
                    if (!electronicById.TryGetValue(mediaItemId, out YearlyArchiveRegisterElectronicMediaItemDetail? detail))
                    {
                        AddError(errors, $"立档编号 {target.FilingFactNo} 没有电子分类明细，不能维护。");
                        continue;
                    }

                    if (string.Equals(detail.MaterialCategory, target.Category, StringComparison.Ordinal)
                        && string.Equals(detail.SubCategory, target.SubCategory, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    pendingElectronic.Add((detail, target.Category, target.SubCategory));
                    continue;
                }

                if (StockDirectClassificationMaintenanceSupport.IsSimulated(target.MediaKind))
                {
                    if (!simulatedById.TryGetValue(mediaItemId, out YearlyArchiveRegisterSimulatedMediaItemDetail? detail))
                    {
                        AddError(errors, $"立档编号 {target.FilingFactNo} 没有模拟分类明细，不能维护。");
                        continue;
                    }

                    if (string.Equals(detail.MaterialCategory, target.Category, StringComparison.Ordinal)
                        && string.Equals(detail.SubCategory, target.SubCategory, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    pendingSimulated.Add((detail, target.Category, target.SubCategory));
                    continue;
                }

                AddError(errors, $"立档编号 {target.FilingFactNo} 的介质类别无法维护分类。");
            }

            if (errors.Count > 0)
            {
                return StockDirectClassificationMaintenanceResult.Fail(FormatErrors(errors));
            }

            foreach ((YearlyArchiveRegisterElectronicMediaItemDetail detail, string category, string subCategory) in pendingElectronic)
            {
                detail.MaterialCategory = category;
                detail.SubCategory = subCategory;
            }

            foreach ((YearlyArchiveRegisterSimulatedMediaItemDetail detail, string category, string subCategory) in pendingSimulated)
            {
                detail.MaterialCategory = category;
                detail.SubCategory = subCategory;
            }

            int updatedCount = pendingElectronic.Count + pendingSimulated.Count;

            if (updatedCount > 0)
            {
                try
                {
                    await _dbContext.SaveChangesAsync();
                }
                catch
                {
                    foreach (EntityEntry entry in _dbContext.ChangeTracker.Entries())
                    {
                        if (entry.State != EntityState.Modified)
                        {
                            continue;
                        }

                        entry.CurrentValues.SetValues(entry.OriginalValues);
                        entry.State = EntityState.Unchanged;
                    }

                    throw;
                }
            }

            return StockDirectClassificationMaintenanceResult.Ok(updatedCount);
        }

        /// <summary>
        /// 办理形式沿用立档台账：备份副本未带回申请 Id 时，沿用原件申请。
        /// </summary>
        private async Task<Dictionary<int, int>> ResolveRegisterRecordIdsAsync(IReadOnlyList<YearlyArchiveFilingFact> facts)
        {
            var registerRecordIdByFactId = facts.ToDictionary(fact => fact.Id, fact => fact.RegisterRecordId);
            List<int> unresolvedPrimaryIds = facts
                .Where(fact => fact.RegisterRecordId <= 0 && fact.PrimaryFilingFactId is > 0)
                .Select(fact => fact.PrimaryFilingFactId!.Value)
                .Where(id => !registerRecordIdByFactId.TryGetValue(id, out int registerRecordId) || registerRecordId <= 0)
                .Distinct()
                .ToList();
            if (unresolvedPrimaryIds.Count > 0)
            {
                List<YearlyArchiveFilingFact> primaryFacts = await _filingFactRepository.GetFactsByIdsAsync(unresolvedPrimaryIds);
                foreach (YearlyArchiveFilingFact primary in primaryFacts)
                {
                    registerRecordIdByFactId[primary.Id] = primary.RegisterRecordId;
                }
            }

            foreach (YearlyArchiveFilingFact fact in facts)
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

        private static void AddError(List<string> errors, string message)
        {
            if (!errors.Contains(message, StringComparer.Ordinal))
            {
                errors.Add(message);
            }
        }

        private static string FormatErrors(IReadOnlyList<string> errors)
        {
            if (errors.Count <= MaxErrorLines)
            {
                return string.Join(Environment.NewLine, errors);
            }

            return string.Join(Environment.NewLine, errors.Take(MaxErrorLines))
                + Environment.NewLine
                + $"另有 {errors.Count - MaxErrorLines} 条问题，请修正后重试。";
        }
    }
}
