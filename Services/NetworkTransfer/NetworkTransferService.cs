using DocMgr.Models.NetworkTransfer;
using DocMgr.Models.Shared;
using DocMgr.Models.SystemSettings;
using DocMgr.Models.YearlyArchive;
using DocMgr.Repositories.Interfaces;
using DocMgr.Services.Interfaces;
using DocMgr.Services.SystemSettings;
using DocMgr.Services.YearlyArchive;

namespace DocMgr.Services.NetworkTransfer;

/// <summary>
/// 年度资料出入网管理业务服务。
/// </summary>
public sealed partial class NetworkTransferService : INetworkTransferService
{
    private readonly INetworkTransferRepository _repository;
    private readonly IBusinessRuleService _businessRuleService;
    private readonly IServerPathSettingService _serverPathSettingService;
    private readonly IHardDiskMediaService _hardDiskMediaService;
    private readonly IHardDiskMediaRepository _hardDiskMediaRepository;
    private readonly IArchiveFilingSearchService _archiveFilingSearchService;
    private readonly IProjectService _projectService;
    private readonly IUserService _userService;
    private readonly IApprovalWorkflowService _approvalWorkflowService;
    private readonly IBusinessLogicSettingsService _businessLogicSettingsService;
    private readonly IArchiveFilingService _archiveFilingService;

    public NetworkTransferService(
        INetworkTransferRepository repository,
        IBusinessRuleService businessRuleService,
        IServerPathSettingService serverPathSettingService,
        IHardDiskMediaService hardDiskMediaService,
        IHardDiskMediaRepository hardDiskMediaRepository,
        IArchiveFilingSearchService archiveFilingSearchService,
        IProjectService projectService,
        IUserService userService,
        IApprovalWorkflowService approvalWorkflowService,
        IBusinessLogicSettingsService businessLogicSettingsService,
        IArchiveFilingService archiveFilingService)
    {
        _repository = repository;
        _businessRuleService = businessRuleService;
        _serverPathSettingService = serverPathSettingService;
        _hardDiskMediaService = hardDiskMediaService;
        _hardDiskMediaRepository = hardDiskMediaRepository;
        _archiveFilingSearchService = archiveFilingSearchService;
        _projectService = projectService;
        _userService = userService;
        _approvalWorkflowService = approvalWorkflowService;
        _businessLogicSettingsService = businessLogicSettingsService;
        _archiveFilingService = archiveFilingService;
    }

    public Task<string> GenerateNextInboundNoAsync() =>
        _businessRuleService.GenerateBusinessNoAsync(BusinessNoCategory.NetworkInboundApply);

    public Task<string> GenerateNextOutboundNoAsync() =>
        _businessRuleService.GenerateBusinessNoAsync(BusinessNoCategory.NetworkOutboundApply);

    public Task<string> GenerateNextDisposalNoAsync() =>
        _businessRuleService.GenerateBusinessNoAsync(BusinessNoCategory.NetworkDisposalApply);

    public async Task<IReadOnlyList<NetworkInboundRecord>> SearchInboundRecordsAsync(
        string? keyword,
        int? status,
        int? applyYear) =>
        await _repository.SearchInboundRecordsAsync(keyword, status, applyYear);

    public Task<NetworkInboundRecord?> GetInboundByIdAsync(int recordId) =>
        _repository.GetInboundByIdAsync(recordId);

    public async Task<IReadOnlyList<NetworkInboundItem>> BuildInboundItemsFromElectronicSearchAsync(
        int resultSetId,
        IReadOnlyCollection<int>? selectedItemIds)
    {
        var resultSet = await _repository.GetElectronicSearchResultSetAsync(resultSetId)
            ?? throw new InvalidOperationException("未找到电子资料检索结果集。已立档入网仅支持电子检索结果。");

        IEnumerable<YearlyArchiveSearchResultSetItem> poolItems = resultSet.Items ?? [];
        if (selectedItemIds != null && selectedItemIds.Count > 0)
        {
            HashSet<int> selected = selectedItemIds.ToHashSet();
            poolItems = poolItems.Where(item => selected.Contains(item.Id));
        }

        List<int> filingFactIds = poolItems
            .Select(item => item.FilingFactId)
            .Where(id => id > 0)
            .Distinct()
            .ToList();
        Dictionary<int, YearlyArchiveFilingFact> filingFacts =
            await _repository.GetFilingFactsByIdsAsync(filingFactIds);
        EnsureFilingFactsAvailableForInbound(poolItems, filingFacts);
        IReadOnlyDictionary<int, FiledArchiveSearchHit> archivedHits =
            await _archiveFilingSearchService.GetSearchHitsByFilingFactIdsAsync(filingFactIds);

        DateTime now = DateTime.Now;
        int sort = 1;
        var items = new List<NetworkInboundItem>();
        foreach (var poolItem in poolItems.OrderBy(item => item.SortOrder).ThenBy(item => item.Id))
        {
            filingFacts.TryGetValue(poolItem.FilingFactId, out YearlyArchiveFilingFact? filingFact);
            archivedHits.TryGetValue(poolItem.FilingFactId, out FiledArchiveSearchHit? hit);
            var inboundItem = new NetworkInboundItem
            {
                SortOrder = sort++,
                AssetKind = NetworkInboundOnNetAssetMappingSupport.ResolveAssetKind(
                    hit?.MaterialCategory,
                    hit?.SubCategory),
                AssetName = string.IsNullOrWhiteSpace(poolItem.ItemName)
                    ? poolItem.MaterialName?.Trim() ?? string.Empty
                    : poolItem.ItemName.Trim(),
                ConfidentialLevel = string.Empty,
                DataSizeText = string.Empty,
                TargetServerPath = string.Empty,
                SourceKind = NetworkTransferDomainValues.SourceKindArchivedElectronicSearch,
                SourceResultSetItemId = poolItem.Id,
                SourceFilingFactId = poolItem.FilingFactId,
                FormNo = poolItem.FormNo?.Trim() ?? string.Empty,
                MaterialName = poolItem.MaterialName?.Trim() ?? string.Empty,
                ItemName = poolItem.ItemName?.Trim() ?? string.Empty,
                ContainerCode = poolItem.ContainerCode?.Trim() ?? string.Empty,
                StorageLocation = poolItem.StorageLocation?.Trim() ?? string.Empty,
                CreatedAt = now
            };
            NetworkInboundItemDisplaySupport.ApplyFilingFactSnapshot(inboundItem, filingFact);
            items.Add(inboundItem);
        }

        if (items.Count == 0)
        {
            throw new InvalidOperationException("检索结果集中没有可导入的明细。");
        }

        return items;
    }

    public async Task<IReadOnlyDictionary<int, YearlyArchiveFilingFact>> GetFilingFactsByIdsAsync(
        IReadOnlyCollection<int> filingFactIds) =>
        await _repository.GetFilingFactsByIdsAsync(filingFactIds);

    public async Task<NetworkInboundRecord> CreateInboundDraftAsync(
        NetworkInboundRecord draft,
        IReadOnlyList<NetworkInboundItem> items,
        User currentUser)
    {
        EnsureApplicant(currentUser);
        ArgumentNullException.ThrowIfNull(draft);
        bool isExternalOffline = NetworkTransferDomainValues.IsExternalOfflineSource(draft.SourceKind);
        var builtItems = isExternalOffline
            ? []
            : await NormalizeInboundItemsAsync(draft, items);

        DateTime now = DateTime.Now;
        string inboundNo = string.IsNullOrWhiteSpace(draft.InboundNo)
            ? await GenerateNextInboundNoAsync()
            : draft.InboundNo.Trim();

        var record = new NetworkInboundRecord
        {
            InboundNo = inboundNo,
            Status = NetworkInboundRecord.StatusDraft,
            SourceKind = NetworkTransferDomainValues.NormalizeSourceKind(draft.SourceKind),
            ProvideUnit = NetworkTransferDomainValues.ResolveInboundProvideUnit(draft.SourceKind, draft.ProvideUnit),
            TargetServerPath = ResolveInboundTargetServerPath(draft, builtItems),
            MaterialPath = draft.MaterialPath?.Trim() ?? string.Empty,
            MaterialName = ResolveInboundHeaderMaterialName(draft, builtItems),
            ProjectName = draft.ProjectName?.Trim() ?? string.Empty,
            Year = draft.Year?.Trim() ?? string.Empty,
            Reason = draft.Reason?.Trim() ?? string.Empty,
            OtherRequests = draft.OtherRequests?.Trim() ?? string.Empty,
            ProofMaterialNote = NormalizeInboundProofMaterialNote(draft.ProofMaterialNote),
            ReturnBorrowedHardDiskWithInbound = draft.ReturnBorrowedHardDiskWithInbound,
            SourceResultSetId = draft.SourceResultSetId,
            SourceResultSetNo = draft.SourceResultSetNo?.Trim() ?? string.Empty,
            ApplicantUserId = currentUser.Id,
            ApplicantName = ResolveUserDisplayName(currentUser),
            ApplicantDept = currentUser.Department?.Trim() ?? string.Empty,
            ApplyTime = now,
            CreatedAt = now,
            UpdatedAt = now,
            Items = builtItems
        };

        ApplyInboundReturnHardDiskItems(record, draft.ReturnBorrowedHardDiskWithInbound, draft.ReturnHardDiskItems?.ToList());
        record.BusinessChain = NetworkArchiveBusinessChainSupport.CreateForInbound(record, now);

        ValidateInboundHeader(record);
        await using (var transaction = await _repository.BeginTransactionAsync())
        {
            _repository.AddInbound(record);
            await _repository.SaveChangesAsync();
            if (isExternalOffline)
            {
                await _repository.ReplaceInboundMediaEntriesAsync(
                    record.Id,
                    draft.MediaEntries?.ToList() ?? []);
                await _repository.SaveChangesAsync();
            }

            NetworkArchiveBusinessChainSupport.SynchronizeInboundTasks(record.BusinessChain, record, now);
            await _repository.SaveChangesAsync();
            await transaction.CommitAsync();
        }
        _repository.ClearChangeTracker();
        return (await _repository.GetInboundByIdAsync(record.Id))!;
    }

    public async Task<NetworkInboundRecord> UpdateInboundDraftAsync(
        NetworkInboundRecord draft,
        IReadOnlyList<NetworkInboundItem> items,
        User currentUser)
    {
        EnsureApplicant(currentUser);
        ArgumentNullException.ThrowIfNull(draft);
        _repository.ClearChangeTracker();
        var existing = await _repository.GetInboundByIdAsync(draft.Id, tracking: true)
            ?? throw new InvalidOperationException("未找到入网申请单。");

        if (existing.Status != NetworkInboundRecord.StatusDraft)
        {
            throw new InvalidOperationException("仅草稿状态的入网单可编辑。");
        }

        EnsureApplicantOwner(existing.ApplicantUserId, currentUser);
        bool isExternalOffline = NetworkTransferDomainValues.IsExternalOfflineSource(draft.SourceKind);
        var builtItems = isExternalOffline
            ? []
            : await NormalizeInboundItemsAsync(draft, items);

        existing.SourceKind = NetworkTransferDomainValues.NormalizeSourceKind(draft.SourceKind);
        existing.ProvideUnit = NetworkTransferDomainValues.ResolveInboundProvideUnit(draft.SourceKind, draft.ProvideUnit);
        existing.TargetServerPath = ResolveInboundTargetServerPath(draft, builtItems);
        existing.MaterialPath = draft.MaterialPath?.Trim() ?? string.Empty;
        existing.MaterialName = ResolveInboundHeaderMaterialName(draft, builtItems);
        existing.ProjectName = draft.ProjectName?.Trim() ?? string.Empty;
        existing.Year = draft.Year?.Trim() ?? string.Empty;
        existing.Reason = draft.Reason?.Trim() ?? string.Empty;
        existing.OtherRequests = draft.OtherRequests?.Trim() ?? string.Empty;
        existing.ProofMaterialNote = NormalizeInboundProofMaterialNote(draft.ProofMaterialNote);
        existing.ReturnBorrowedHardDiskWithInbound = draft.ReturnBorrowedHardDiskWithInbound;
        existing.SourceResultSetId = draft.SourceResultSetId;
        existing.SourceResultSetNo = draft.SourceResultSetNo?.Trim() ?? string.Empty;
        existing.UpdatedAt = DateTime.Now;

        if (existing.Items.Count > 0)
        {
            _repository.RemoveInboundItems(existing.Items.ToList());
            existing.Items.Clear();
        }

        foreach (var item in builtItems)
        {
            existing.Items.Add(item);
        }

        ApplyInboundReturnHardDiskItems(existing, draft.ReturnBorrowedHardDiskWithInbound, draft.ReturnHardDiskItems?.ToList());
        existing.BusinessChain ??= NetworkArchiveBusinessChainSupport.CreateForInbound(existing, DateTime.Now);
        NetworkArchiveBusinessChainSupport.SynchronizeInboundTasks(existing.BusinessChain, existing, DateTime.Now);

        ValidateInboundHeader(existing);
        await using (var transaction = await _repository.BeginTransactionAsync())
        {
            await _repository.SaveChangesAsync();
            if (isExternalOffline)
            {
                await _repository.ReplaceInboundMediaEntriesAsync(
                    existing.Id,
                    draft.MediaEntries?.ToList() ?? []);
                await _repository.SaveChangesAsync();
            }

            await transaction.CommitAsync();
        }

        _repository.ClearChangeTracker();
        return (await _repository.GetInboundByIdAsync(existing.Id))!;
    }

    public async Task SubmitInboundAsync(int recordId, User currentUser)
    {
        EnsureApplicant(currentUser);
        var existing = await _repository.GetInboundByIdAsync(recordId, tracking: true)
            ?? throw new InvalidOperationException("未找到入网申请单。");

        if (existing.Status != NetworkInboundRecord.StatusDraft)
        {
            throw new InvalidOperationException("仅草稿状态可提交。");
        }

        EnsureApplicantOwner(existing.ApplicantUserId, currentUser);
        ValidateInboundHeader(existing);
        NetworkInboundApplicationValidationSupport.EnsureValidForSubmit(
            existing,
            existing.Items.ToList(),
            existing.MediaEntries?.ToList());
        await EnsureArchivedInboundFactsAvailableAsync(existing);
        if (NetworkTransferDomainValues.IsExternalOfflineSource(existing.SourceKind))
        {
            if (NetworkInboundExternalMediaValidationSupport.CountMediaItems(existing.MediaEntries) == 0)
            {
                throw new InvalidOperationException("请至少录入一条入网明细。");
            }
        }
        else if (existing.Items.Count == 0)
        {
            throw new InvalidOperationException("请至少录入一条入网明细。");
        }

        DateTime now = DateTime.Now;
        existing.BusinessChain ??= NetworkArchiveBusinessChainSupport.CreateForInbound(existing, now);
        NetworkArchiveBusinessChainSupport.SynchronizeInboundTasks(existing.BusinessChain, existing, now);
        existing.Status = NetworkInboundRecord.StatusSubmitted;
        existing.SubmittedAt = now;
        existing.UpdatedAt = now;
        NetworkArchiveBusinessChainSupport.MarkPrimaryInProgress(existing.BusinessChain, now);
        await _repository.SaveChangesAsync();
    }

    public async Task ApproveInboundAsync(NetworkInboundRecord approval, User currentUser)
    {
        EnsureArchiveAdmin(currentUser);
        ArgumentNullException.ThrowIfNull(approval);
        var existing = await _repository.GetInboundByIdAsync(approval.Id, tracking: true)
            ?? throw new InvalidOperationException("未找到入网申请单。");

        var gate = OfflineApprovalLifecycleSupport.TryTransition(
            new OfflineApprovalLifecycleSupport.GateContext(
                existing.Status,
                existing.SignedAttachmentUploaded,
                OfflineApprovalLifecycleSupport.FlowKind.ApplicationHandover,
                OfflineApprovalLifecycleSupport.ActorRole.ArchiveAdmin),
            OfflineApprovalLifecycleSupport.Action.ApprovePass);
        if (!gate.Allowed)
        {
            throw new InvalidOperationException(gate.DenyMessage ?? "当前状态不允许审批。");
        }

        DateTime now = DateTime.Now;
        existing.DeptHead = approval.DeptHead?.Trim() ?? string.Empty;
        existing.DeptHeadDate = approval.DeptHeadDate ?? now.Date;
        existing.ProductionHead = approval.ProductionHead?.Trim() ?? string.Empty;
        existing.ProductionHeadDate = approval.ProductionHeadDate ?? now.Date;
        existing.ArchiveRoomHead = approval.ArchiveRoomHead?.Trim() ?? string.Empty;
        existing.ArchiveRoomHeadDate = approval.ArchiveRoomHeadDate ?? now.Date;
        existing.ArchiveDeputyPresident = approval.ArchiveDeputyPresident?.Trim() ?? string.Empty;
        existing.ArchiveDeputyPresidentDate = approval.ArchiveDeputyPresidentDate ?? now.Date;
        existing.ProductionVicePresident = approval.ProductionVicePresident?.Trim() ?? string.Empty;
        existing.ProductionVicePresidentDate = approval.ProductionVicePresidentDate ?? now.Date;

        var chain = await ResolveInboundApprovalChainAsync(existing);
        EnsureEnabledNetworkSigners(
            chain,
            nodeKey => ApprovalChainApplySupport.ReadNetworkInboundSigner(existing, nodeKey));
        ClearDisabledInboundSigners(existing, chain);

        existing.Status = gate.NextStatus ?? NetworkInboundRecord.StatusApproved;
        existing.ApprovedAt = now;
        existing.UpdatedAt = now;
        await _repository.SaveChangesAsync();
    }

    public async Task UpdateInboundReturnHardDiskSlotsAsync(
        int recordId,
        IReadOnlyList<NetworkInboundReturnHardDiskItem> slotInputs,
        User currentUser)
    {
        EnsureArchiveAdmin(currentUser);
        ArgumentNullException.ThrowIfNull(slotInputs);
        var existing = await _repository.GetInboundByIdAsync(recordId, tracking: true)
            ?? throw new InvalidOperationException("未找到入网申请单。");

        if (!existing.ReturnBorrowedHardDiskWithInbound || existing.ReturnHardDiskItems.Count == 0)
        {
            return;
        }

        if (existing.Status is not (
            NetworkInboundRecord.StatusSubmitted
            or NetworkInboundRecord.StatusApproved
            or NetworkInboundRecord.StatusSignedUploaded))
        {
            throw new InvalidOperationException("当前状态不允许维护借出硬盘归位档口。");
        }

        NetworkInboundReturnHardDiskSupport.ApplyApprovalSlotLocations(existing, slotInputs);
        existing.UpdatedAt = DateTime.Now;
        await _repository.SaveChangesAsync();
    }

    public async Task ConfirmInboundHandoverAsync(NetworkInboundRecord handover, User currentUser)
    {
        EnsureArchiveAdmin(currentUser);
        ArgumentNullException.ThrowIfNull(handover);
        var existing = await _repository.GetInboundByIdAsync(handover.Id, tracking: true)
            ?? throw new InvalidOperationException("未找到入网申请单。");

        var gate = OfflineApprovalLifecycleSupport.TryTransition(
            new OfflineApprovalLifecycleSupport.GateContext(
                existing.Status,
                existing.SignedAttachmentUploaded,
                OfflineApprovalLifecycleSupport.FlowKind.ApplicationHandover,
                OfflineApprovalLifecycleSupport.ActorRole.ArchiveAdmin),
            OfflineApprovalLifecycleSupport.Action.ConfirmMidStep);
        if (!gate.Allowed)
        {
            throw new InvalidOperationException(gate.DenyMessage ?? "当前状态不允许确认交接。");
        }

        var inboundChain = await ResolveInboundApprovalChainAsync(existing);
        NetworkInboundApplicationValidationSupport.EnsureValidForHandoverConfirm(
            existing,
            handover,
            Array.Empty<SystemAttachment>(),
            inboundChain);

        DateTime now = DateTime.Now;
        existing.Deliverer = handover.Deliverer.Trim();
        existing.DeliverDate = handover.DeliverDate ?? now.Date;
        existing.Administrator = handover.Administrator.Trim();
        existing.AdminDate = handover.AdminDate ?? now.Date;
        existing.Status = gate.NextStatus ?? NetworkInboundRecord.StatusSignedUploaded;
        existing.HandoverConfirmedAt = now;
        existing.UpdatedAt = now;
        await _repository.SaveChangesAsync();
    }

    public async Task UpdateInboundItemPathsAsync(
        int recordId,
        IReadOnlyList<NetworkInboundItem> items,
        User currentUser,
        string? targetServerPath = null,
        string? materialPath = null,
        IReadOnlyList<YearlyArchiveRegisterMedia>? externalMediaEntries = null)
    {
        EnsureArchiveAdmin(currentUser);
        var existing = await _repository.GetInboundByIdAsync(recordId, tracking: true)
            ?? throw new InvalidOperationException("未找到入网申请单。");

        if (existing.Status is not (NetworkInboundRecord.StatusSubmitted or NetworkInboundRecord.StatusApproved))
        {
            throw new InvalidOperationException("仅已提交或已审批状态可补录服务器路径与资料路径。");
        }

        if (!string.IsNullOrWhiteSpace(materialPath))
        {
            existing.MaterialPath = materialPath.Trim();
        }

        if (NetworkTransferDomainValues.IsExternalOfflineSource(existing.SourceKind))
        {
            if (!string.IsNullOrWhiteSpace(targetServerPath))
            {
                existing.TargetServerPath = targetServerPath.Trim();
            }

            NetworkInboundApprovalAmendmentSupport.MergeExternalMediaConfidentialLevels(
                existing,
                externalMediaEntries);
            existing.UpdatedAt = DateTime.Now;
            await _repository.SaveChangesAsync();
            return;
        }

        if (items == null)
        {
            throw new InvalidOperationException("明细无效。");
        }

        if (!string.IsNullOrWhiteSpace(targetServerPath))
        {
            existing.TargetServerPath = targetServerPath.Trim();
            foreach (NetworkInboundItem item in existing.Items)
            {
                item.TargetServerPath = existing.TargetServerPath;
            }
        }

        foreach (var item in existing.Items)
        {
            var ui = items.FirstOrDefault(row => row.Id == item.Id)
                ?? items.FirstOrDefault(row =>
                    row.SourceResultSetItemId.HasValue
                    && row.SourceResultSetItemId == item.SourceResultSetItemId);
            if (ui == null)
            {
                continue;
            }

            item.TargetServerPath = ui.TargetServerPath?.Trim() ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(ui.AssetKind))
            {
                item.AssetKind = ui.AssetKind.Trim();
            }

            if (!string.IsNullOrWhiteSpace(ui.ConfidentialLevel))
            {
                item.ConfidentialLevel = ui.ConfidentialLevel.Trim();
            }

            if (!string.IsNullOrWhiteSpace(ui.DataSizeText))
            {
                item.DataSizeText = ui.DataSizeText.Trim();
            }
        }

        existing.UpdatedAt = DateTime.Now;
        await _repository.SaveChangesAsync();
    }

    public async Task CompleteInboundAsync(int recordId, User currentUser)
    {
        EnsureArchiveAdmin(currentUser);
        var existing = await _repository.GetInboundByIdAsync(recordId, tracking: true)
            ?? throw new InvalidOperationException("未找到入网申请单。");

        if (existing.Status == NetworkInboundRecord.StatusCompleted)
        {
            return;
        }

        var gate = OfflineApprovalLifecycleSupport.TryTransition(
            new OfflineApprovalLifecycleSupport.GateContext(
                existing.Status,
                existing.SignedAttachmentUploaded,
                OfflineApprovalLifecycleSupport.FlowKind.ApplicationHandover,
                OfflineApprovalLifecycleSupport.ActorRole.ArchiveAdmin),
            OfflineApprovalLifecycleSupport.Action.Complete);
        if (!gate.Allowed)
        {
            throw new InvalidOperationException(gate.DenyMessage ?? "当前状态不允许办结。");
        }

        var attachments = await _repository.GetAttachmentsAsync(
            NetworkTransferDomainValues.InboundAttachmentBusinessType,
            existing.InboundNo);
        var completeChain = await ResolveInboundApprovalChainAsync(existing);
        IReadOnlyList<string> completeErrors = NetworkInboundApplicationValidationSupport.ValidateForComplete(
            existing,
            attachments,
            completeChain);
        if (completeErrors.Count > 0)
        {
            throw new InvalidOperationException(
                "附件或审批信息尚未满足办结要求：" + Environment.NewLine + Environment.NewLine
                + string.Join(Environment.NewLine, completeErrors));
        }
        EnsureInboundPathsReady(existing);
        EnsureInboundReturnHardDiskSlotsReady(existing);

        DateTime now = DateTime.Now;
        string operatorName = ResolveUserDisplayName(currentUser);
        existing.BusinessChain ??= NetworkArchiveBusinessChainSupport.CreateForInbound(existing, now);
        NetworkArchiveBusinessChainSupport.SynchronizeInboundTasks(existing.BusinessChain, existing, now);
        await using IArchiveFilingRepositoryTransaction transaction = await _repository.BeginTransactionAsync();
        try
        {
            if (NetworkTransferDomainValues.IsExternalOfflineSource(existing.SourceKind))
            {
                await CompleteExternalInboundOnNetAssetsAsync(existing, operatorName, now);
            }
            else
            {
                foreach (var item in existing.Items.OrderBy(i => i.SortOrder).ThenBy(i => i.Id))
                {
                    NetworkOnNetAsset? asset = item.OnNetAssetId.HasValue
                        ? await _repository.GetOnNetAssetByIdAsync(item.OnNetAssetId.Value, tracking: true)
                        : await _repository.GetOnNetAssetByOriginInboundItemIdAsync(item.Id, tracking: true);
                    if (asset == null)
                    {
                        string assetNo = await GenerateNextOnNetAssetNoAsync();
                        asset = new NetworkOnNetAsset
                        {
                            AssetNo = assetNo,
                            AssetKind = item.AssetKind?.Trim() ?? string.Empty,
                            AssetName = item.AssetName?.Trim() ?? string.Empty,
                            ProjectName = existing.ProjectName?.Trim() ?? string.Empty,
                            Year = existing.Year?.Trim() ?? string.Empty,
                            ServerPath = item.TargetServerPath?.Trim() ?? string.Empty,
                            ConfidentialLevel = item.ConfidentialLevel?.Trim() ?? string.Empty,
                            DataSizeText = item.DataSizeText?.Trim() ?? string.Empty,
                            OriginKind = NetworkTransferDomainValues.OriginKindInbound,
                            OriginInboundItemId = item.Id,
                            SourceFilingFactId = item.SourceFilingFactId,
                            LifecycleStatus = NetworkTransferDomainValues.LifecycleOnNet,
                            RegisteredBy = operatorName,
                            RegisteredAt = now,
                            CreatedAt = now,
                            UpdatedAt = now
                        };
                        _repository.AddOnNetAsset(asset);
                    }

                    // 保存以取得资产 Id；处于同一事务中，任一后续步骤失败会整体回滚。
                    await _repository.SaveChangesAsync();
                    item.OnNetAssetId = asset.Id;
                }
            }

            await AddInboundArchiveCopyTransactionsAsync(existing, operatorName, now);
            await CompleteInboundReturnHardDisksAsync(existing, currentUser, now);

            existing.Status = gate.NextStatus ?? NetworkInboundRecord.StatusCompleted;
            existing.CompletedAt = now;
            existing.CompletedBy = operatorName;
            existing.UpdatedAt = now;
            NetworkArchiveBusinessChainSupport.MarkInboundCompleted(existing.BusinessChain, now);
            await _repository.SaveChangesAsync();
            await transaction.CommitAsync();
        }
        catch
        {
            await transaction.RollbackAsync();
            throw;
        }
    }

    public async Task WithdrawInboundAsync(int recordId, string? reason, User currentUser)
    {
        EnsureApplicant(currentUser);
        var existing = await _repository.GetInboundByIdAsync(recordId, tracking: true)
            ?? throw new InvalidOperationException("未找到入网申请单。");

        var gate = OfflineApprovalLifecycleSupport.TryTransition(
            new OfflineApprovalLifecycleSupport.GateContext(
                existing.Status,
                existing.SignedAttachmentUploaded,
                OfflineApprovalLifecycleSupport.FlowKind.ApplicationHandover,
                OfflineApprovalLifecycleSupport.ActorRole.Applicant),
            OfflineApprovalLifecycleSupport.Action.Withdraw);
        if (!gate.Allowed)
        {
            throw new InvalidOperationException(gate.DenyMessage ?? "当前状态不允许撤回。");
        }

        EnsureApplicantOwner(existing.ApplicantUserId, currentUser);
        DateTime now = DateTime.Now;
        existing.Status = gate.NextStatus ?? NetworkInboundRecord.StatusWithdrawn;
        existing.WithdrawnAt = now;
        existing.WithdrawReason = reason?.Trim() ?? string.Empty;
        existing.UpdatedAt = now;
        NetworkArchiveBusinessChainSupport.MarkCancelled(existing.BusinessChain, now);
        await _repository.SaveChangesAsync();
    }

    public async Task<IReadOnlyList<NetworkOutboundRecord>> SearchOutboundRecordsAsync(
        string? keyword,
        int? status,
        int? applyYear) =>
        await _repository.SearchOutboundRecordsAsync(keyword, status, applyYear);

    public Task<NetworkOutboundRecord?> GetOutboundByIdAsync(int recordId) =>
        _repository.GetOutboundByIdAsync(recordId);

    public async Task<IReadOnlyList<NetworkOnNetAsset>> GetSelectableOutboundAssetsAsync(
        int? currentOutboundRecordId = null) =>
        await _repository.GetSelectableOutboundAssetsAsync(currentOutboundRecordId);

    public async Task<NetworkOutboundRecord> CreateOutboundDraftAsync(
        NetworkOutboundRecord draft,
        IReadOnlyList<NetworkOutboundItem> items,
        User currentUser)
    {
        EnsureApplicant(currentUser);
        ArgumentNullException.ThrowIfNull(draft);
        DateTime now = DateTime.Now;
        string outboundNo = string.IsNullOrWhiteSpace(draft.OutboundNo)
            ? await GenerateNextOutboundNoAsync()
            : draft.OutboundNo.Trim();

        var record = new NetworkOutboundRecord
        {
            OutboundNo = outboundNo,
            Status = NetworkOutboundRecord.StatusDraft,
            DestinationKind = draft.DestinationKind?.Trim() ?? string.Empty,
            DestinationUnit = NetworkTransferDomainValues.ResolveOutboundDestinationUnit(
                draft.DestinationKind,
                draft.DestinationUnit),
            MaterialName = ArchiveRegisterMaterialSummarySupport.Build(draft.MediaEntries),
            ServerPath = draft.ServerPath?.Trim() ?? string.Empty,
            MaterialPath = draft.MaterialPath?.Trim() ?? string.Empty,
            ProjectName = draft.ProjectName?.Trim() ?? string.Empty,
            ArchivePurpose = ResolveOutboundArchivePurpose(draft),
            Year = draft.Year?.Trim() ?? string.Empty,
            Reason = draft.Reason?.Trim() ?? string.Empty,
            OtherRequests = draft.OtherRequests?.Trim() ?? string.Empty,
            ProofMaterialNote = NormalizeOutboundProofMaterialNote(draft.ProofMaterialNote),
            ApplicantUserId = currentUser.Id,
            ApplicantName = ResolveUserDisplayName(currentUser),
            ApplicantDept = currentUser.Department?.Trim() ?? string.Empty,
            ApplyTime = now,
            CreatedAt = now,
            UpdatedAt = now
        };
        record.BusinessChain = NetworkArchiveBusinessChainSupport.CreateForOutbound(record, now);

        ValidateOutboundHeader(record);
        await using (var transaction = await _repository.BeginTransactionAsync())
        {
            _repository.AddOutbound(record);
            await _repository.SaveChangesAsync();
            await ReplaceOutboundMediaAndItemsAsync(record, draft.MediaEntries?.ToList() ?? []);
            NetworkArchiveBusinessChainSupport.SynchronizeOutboundTasks(record.BusinessChain, record, now);
            await _repository.SaveChangesAsync();
            await transaction.CommitAsync();
        }
        // 弹窗 Scoped DbContext 会跨多次「保存草稿」复用；清空跟踪后再重载，避免 Tasks 同键冲突。
        _repository.ClearChangeTracker();
        return (await _repository.GetOutboundByIdAsync(record.Id))!;
    }

    public async Task<NetworkOutboundRecord> UpdateOutboundDraftAsync(
        NetworkOutboundRecord draft,
        IReadOnlyList<NetworkOutboundItem> items,
        User currentUser)
    {
        EnsureApplicant(currentUser);
        ArgumentNullException.ThrowIfNull(draft);
        _repository.ClearChangeTracker();
        var existing = await _repository.GetOutboundByIdAsync(draft.Id, tracking: true)
            ?? throw new InvalidOperationException("未找到出网申请单。");

        if (existing.Status != NetworkOutboundRecord.StatusDraft)
        {
            throw new InvalidOperationException("仅草稿状态的出网单可编辑。");
        }

        EnsureApplicantOwner(existing.ApplicantUserId, currentUser);
        draft.MaterialName = ArchiveRegisterMaterialSummarySupport.Build(draft.MediaEntries);
        ApplyOutboundHeader(existing, draft);
        existing.UpdatedAt = DateTime.Now;
        existing.BusinessChain ??= NetworkArchiveBusinessChainSupport.CreateForOutbound(existing, DateTime.Now);
        NetworkArchiveBusinessChainSupport.SynchronizeOutboundTasks(existing.BusinessChain, existing, DateTime.Now);

        ValidateOutboundHeader(existing);
        await using (var transaction = await _repository.BeginTransactionAsync())
        {
            await _repository.SaveChangesAsync();
            await ReplaceOutboundMediaAndItemsAsync(existing, draft.MediaEntries?.ToList() ?? []);
            await _repository.SaveChangesAsync();
            await transaction.CommitAsync();
        }
        _repository.ClearChangeTracker();
        return (await _repository.GetOutboundByIdAsync(existing.Id))!;
    }

    public async Task SubmitOutboundAsync(int recordId, User currentUser)
    {
        EnsureApplicant(currentUser);
        var existing = await _repository.GetOutboundByIdAsync(recordId, tracking: true)
            ?? throw new InvalidOperationException("未找到出网申请单。");

        if (existing.Status != NetworkOutboundRecord.StatusDraft)
        {
            throw new InvalidOperationException("仅草稿状态可提交。");
        }

        EnsureApplicantOwner(existing.ApplicantUserId, currentUser);
        ValidateOutboundHeader(existing);
        NetworkOutboundApplicationValidationSupport.EnsureValidForSubmit(
            existing,
            existing.MediaEntries?.ToList());
        await EnsureArchiveFilingAppendTargetsAsync(existing);

        DateTime now = DateTime.Now;
        existing.BusinessChain ??= NetworkArchiveBusinessChainSupport.CreateForOutbound(existing, now);
        NetworkArchiveBusinessChainSupport.SynchronizeOutboundTasks(existing.BusinessChain, existing, now);
        await using IArchiveFilingRepositoryTransaction transaction = await _repository.BeginTransactionAsync();
        try
        {
            await NetworkOutboundHardDiskRequisitionSyncSupport.ApplyRequisitionLocksAsync(
                _hardDiskMediaRepository,
                existing);
            await NetworkOutboundHardDiskRequisitionSyncSupport.ApplyArchiveFilingHoldsAsync(
                _hardDiskMediaRepository,
                existing);
            existing.Status = NetworkOutboundRecord.StatusSubmitted;
            existing.SubmittedAt = now;
            existing.UpdatedAt = now;
            NetworkArchiveBusinessChainSupport.MarkPrimaryInProgress(existing.BusinessChain, now);
            await _repository.SaveChangesAsync();
            await transaction.CommitAsync();
        }
        catch
        {
            await transaction.RollbackAsync();
            throw;
        }
    }

    public async Task ApproveOutboundAsync(NetworkOutboundRecord approval, User currentUser)
    {
        EnsureArchiveAdmin(currentUser);
        ArgumentNullException.ThrowIfNull(approval);
        var existing = await _repository.GetOutboundByIdAsync(approval.Id, tracking: true)
            ?? throw new InvalidOperationException("未找到出网申请单。");

        var gate = OfflineApprovalLifecycleSupport.TryTransition(
            new OfflineApprovalLifecycleSupport.GateContext(
                existing.Status,
                existing.SignedAttachmentUploaded,
                OfflineApprovalLifecycleSupport.FlowKind.ApplicationHandover,
                OfflineApprovalLifecycleSupport.ActorRole.ArchiveAdmin),
            OfflineApprovalLifecycleSupport.Action.ApprovePass);
        if (!gate.Allowed)
        {
            throw new InvalidOperationException(gate.DenyMessage ?? "当前状态不允许审批。");
        }

        DateTime now = DateTime.Now;
        existing.DeptHead = approval.DeptHead?.Trim() ?? string.Empty;
        existing.DeptHeadDate = approval.DeptHeadDate ?? now.Date;
        existing.ProductionHead = approval.ProductionHead?.Trim() ?? string.Empty;
        existing.ProductionHeadDate = approval.ProductionHeadDate ?? now.Date;
        existing.ArchiveRoomHead = approval.ArchiveRoomHead?.Trim() ?? string.Empty;
        existing.ArchiveRoomHeadDate = approval.ArchiveRoomHeadDate ?? now.Date;
        existing.ArchiveDeputyPresident = approval.ArchiveDeputyPresident?.Trim() ?? string.Empty;
        existing.ArchiveDeputyPresidentDate = approval.ArchiveDeputyPresidentDate ?? now.Date;
        existing.ProductionVicePresident = approval.ProductionVicePresident?.Trim() ?? string.Empty;
        existing.ProductionVicePresidentDate = approval.ProductionVicePresidentDate ?? now.Date;

        var chain = await ResolveOutboundApprovalChainAsync(existing);
        EnsureEnabledNetworkSigners(
            chain,
            nodeKey => ApprovalChainApplySupport.ReadNetworkOutboundSigner(existing, nodeKey));
        ClearDisabledOutboundSigners(existing, chain);

        existing.Status = gate.NextStatus ?? NetworkOutboundRecord.StatusApproved;
        existing.ApprovedAt = now;
        existing.UpdatedAt = now;
        await _repository.SaveChangesAsync();
    }

    public async Task UpdateOutboundMediaAsync(
        int recordId,
        IReadOnlyList<YearlyArchiveRegisterMedia> mediaEntries,
        User currentUser,
        string? serverPath = null,
        string? materialPath = null)
    {
        EnsureArchiveAdmin(currentUser);
        var existing = await _repository.GetOutboundByIdAsync(recordId, tracking: true)
            ?? throw new InvalidOperationException("未找到出网申请单。");

        if (existing.Status is not (
            NetworkOutboundRecord.StatusSubmitted
            or NetworkOutboundRecord.StatusApproved
            or NetworkOutboundRecord.StatusSignedUploaded))
        {
            throw new InvalidOperationException("当前状态不允许补录出网介质信息。");
        }

        if (!string.IsNullOrWhiteSpace(serverPath))
        {
            existing.ServerPath = serverPath.Trim();
        }

        if (!string.IsNullOrWhiteSpace(materialPath))
        {
            existing.MaterialPath = materialPath.Trim();
        }

        existing.UpdatedAt = DateTime.Now;
        await _repository.SaveChangesAsync();
        await ReplaceOutboundMediaAndItemsAsync(existing, mediaEntries ?? []);
        await _repository.SaveChangesAsync();
    }

    public async Task ConfirmOutboundHandoverAsync(NetworkOutboundRecord handover, User currentUser)
    {
        EnsureArchiveAdmin(currentUser);
        ArgumentNullException.ThrowIfNull(handover);
        var existing = await _repository.GetOutboundByIdAsync(handover.Id, tracking: true)
            ?? throw new InvalidOperationException("未找到出网申请单。");

        var gate = OfflineApprovalLifecycleSupport.TryTransition(
            new OfflineApprovalLifecycleSupport.GateContext(
                existing.Status,
                existing.SignedAttachmentUploaded,
                OfflineApprovalLifecycleSupport.FlowKind.ApplicationHandover,
                OfflineApprovalLifecycleSupport.ActorRole.ArchiveAdmin),
            OfflineApprovalLifecycleSupport.Action.ConfirmMidStep);
        if (!gate.Allowed)
        {
            throw new InvalidOperationException(gate.DenyMessage ?? "当前状态不允许确认交接。");
        }

        var attachments = await _repository.GetAttachmentsAsync(
            NetworkTransferDomainValues.OutboundAttachmentBusinessType,
            existing.OutboundNo);
        var outboundChain = await ResolveOutboundApprovalChainAsync(existing);
        NetworkOutboundApplicationValidationSupport.EnsureValidForHandoverConfirm(
            existing,
            handover,
            attachments,
            outboundChain);

        DateTime now = DateTime.Now;
        existing.Deliverer = handover.Deliverer.Trim();
        existing.DeliverDate = handover.DeliverDate ?? now.Date;
        existing.Administrator = handover.Administrator.Trim();
        existing.AdminDate = handover.AdminDate ?? now.Date;
        existing.Status = gate.NextStatus ?? NetworkOutboundRecord.StatusSignedUploaded;
        existing.HandoverConfirmedAt = now;
        existing.UpdatedAt = now;
        await _repository.SaveChangesAsync();
    }

    public async Task CompleteOutboundAsync(int recordId, User currentUser)
    {
        EnsureArchiveAdmin(currentUser);
        var existing = await _repository.GetOutboundByIdAsync(recordId, tracking: true)
            ?? throw new InvalidOperationException("未找到出网申请单。");

        if (existing.Status == NetworkOutboundRecord.StatusCompleted)
        {
            return;
        }

        var gate = OfflineApprovalLifecycleSupport.TryTransition(
            new OfflineApprovalLifecycleSupport.GateContext(
                existing.Status,
                existing.SignedAttachmentUploaded,
                OfflineApprovalLifecycleSupport.FlowKind.ApplicationHandover,
                OfflineApprovalLifecycleSupport.ActorRole.ArchiveAdmin),
            OfflineApprovalLifecycleSupport.Action.Complete);
        if (!gate.Allowed)
        {
            throw new InvalidOperationException(gate.DenyMessage ?? "当前状态不允许办结。");
        }

        if (NetworkTransferDomainValues.IsArchiveFilingDestination(existing.DestinationKind))
        {
            NetworkOutboundRegisterMediaRulesSupport.NormalizeArchiveFilingCarrier(existing.MediaEntries);
        }

        var attachments = await _repository.GetAttachmentsAsync(
            NetworkTransferDomainValues.OutboundAttachmentBusinessType,
            existing.OutboundNo);
        var completeChain = await ResolveOutboundApprovalChainAsync(existing);
        NetworkOutboundApplicationValidationSupport.EnsureValidForComplete(existing, attachments, completeChain);

        DateTime now = DateTime.Now;
        string operatorName = ResolveUserDisplayName(currentUser);
        existing.BusinessChain ??= NetworkArchiveBusinessChainSupport.CreateForOutbound(existing, now);
        NetworkArchiveBusinessChainSupport.SynchronizeOutboundTasks(existing.BusinessChain, existing, now);
        await using IArchiveFilingRepositoryTransaction transaction = await _repository.BeginTransactionAsync();
        try
        {
            await CompleteOutboundLedgerAsync(existing, operatorName, now);
            await NetworkOutboundHardDiskRequisitionSyncSupport.CompleteRequisitionsAsync(
                _hardDiskMediaRepository,
                existing,
                operatorName,
                now);

            YearlyArchiveRegisterRecord? register = null;
            if (NetworkTransferDomainValues.IsArchiveFilingDestination(existing.DestinationKind))
            {
                register = await CompleteArchiveRegisterFromOutboundAsync(existing, now);
                existing.TargetRegisterRecordId = register.Id;
                existing.TargetRegisterFormNo = register.FormNo;
            }

            existing.Status = gate.NextStatus ?? NetworkOutboundRecord.StatusCompleted;
            existing.CompletedAt = now;
            existing.CompletedBy = operatorName;
            existing.UpdatedAt = now;
            NetworkArchiveBusinessChainSupport.MarkOutboundCompleted(existing.BusinessChain, register, now);
            await _repository.SaveChangesAsync();
            await transaction.CommitAsync();
        }
        catch
        {
            await transaction.RollbackAsync();
            throw;
        }
    }

    public async Task WithdrawOutboundAsync(int recordId, string? reason, User currentUser)
    {
        EnsureApplicant(currentUser);
        var existing = await _repository.GetOutboundByIdAsync(recordId, tracking: true)
            ?? throw new InvalidOperationException("未找到出网申请单。");

        var gate = OfflineApprovalLifecycleSupport.TryTransition(
            new OfflineApprovalLifecycleSupport.GateContext(
                existing.Status,
                existing.SignedAttachmentUploaded,
                OfflineApprovalLifecycleSupport.FlowKind.ApplicationHandover,
                OfflineApprovalLifecycleSupport.ActorRole.Applicant),
            OfflineApprovalLifecycleSupport.Action.Withdraw);
        if (!gate.Allowed)
        {
            throw new InvalidOperationException(gate.DenyMessage ?? "当前状态不允许撤回。");
        }

        EnsureApplicantOwner(existing.ApplicantUserId, currentUser);
        DateTime now = DateTime.Now;
        await NetworkOutboundHardDiskRequisitionSyncSupport.ReleaseRequisitionLocksAsync(
            _hardDiskMediaRepository,
            existing);
        await NetworkOutboundHardDiskRequisitionSyncSupport.ReleaseArchiveFilingHoldsAsync(
            _hardDiskMediaRepository,
            existing);
        existing.Status = gate.NextStatus ?? NetworkOutboundRecord.StatusWithdrawn;
        existing.WithdrawnAt = now;
        existing.WithdrawReason = reason?.Trim() ?? string.Empty;
        existing.UpdatedAt = now;
        NetworkArchiveBusinessChainSupport.MarkCancelled(existing.BusinessChain, now);
        await _repository.SaveChangesAsync();
    }

    public async Task<IReadOnlyList<NetworkOnNetAsset>> SearchOnNetAssetsAsync(
        string? keyword,
        string? originKind,
        string? lifecycleStatus,
        string? serverPath,
        string? departmentName,
        int? projectId = null)
    {
        IReadOnlyList<ServerPathSetting> serverPathSettings = _serverPathSettingService.GetAll();
        IReadOnlyCollection<string>? pathNamesForDepartment = null;
        if (!string.IsNullOrWhiteSpace(departmentName))
        {
            pathNamesForDepartment = NetworkOnNetAssetDisplaySupport.ResolveServerPathNamesForDepartment(
                serverPathSettings,
                departmentName);
        }

        List<NetworkOnNetAsset> assets = await _repository.SearchOnNetAssetsAsync(
            keyword,
            originKind,
            lifecycleStatus,
            serverPath,
            pathNamesForDepartment,
            projectId);
        await EnrichOnNetAssetListItemsAsync(assets, serverPathSettings);
        return assets;
    }

    private async Task EnrichOnNetAssetListItemsAsync(
        IReadOnlyList<NetworkOnNetAsset> assets,
        IReadOnlyList<ServerPathSetting> serverPathSettings)
    {
        if (assets.Count == 0)
        {
            return;
        }

        List<int> inboundItemIds = assets
            .Where(item => item.OriginInboundItemId.HasValue)
            .Select(item => item.OriginInboundItemId!.Value)
            .Distinct()
            .ToList();
        List<int> outboundItemIds = assets
            .Where(item => item.OriginOutboundItemId.HasValue)
            .Select(item => item.OriginOutboundItemId!.Value)
            .Distinct()
            .ToList();

        List<NetworkInboundItem> inboundItems = await _repository.GetInboundItemsByIdsAsync(inboundItemIds);
        List<NetworkOutboundItem> outboundItems = await _repository.GetOutboundItemsByIdsAsync(outboundItemIds);

        Dictionary<int, NetworkInboundItem> inboundItemMap = inboundItems.ToDictionary(item => item.Id);
        Dictionary<int, NetworkInboundRecord> inboundRecordMap = inboundItems
            .Select(item => item.InboundRecord)
            .Where(record => record != null)
            .Cast<NetworkInboundRecord>()
            .GroupBy(record => record.Id)
            .ToDictionary(group => group.Key, group => group.First());
        Dictionary<int, NetworkOutboundItem> outboundItemMap = outboundItems.ToDictionary(item => item.Id);
        Dictionary<int, NetworkOutboundRecord> outboundRecordMap = outboundItems
            .Select(item => item.OutboundRecord)
            .Where(record => record != null)
            .Cast<NetworkOutboundRecord>()
            .GroupBy(record => record.Id)
            .ToDictionary(group => group.Key, group => group.First());
        Dictionary<string, ServerPathSetting> serverPathMap = serverPathSettings
            .Where(item => !string.IsNullOrWhiteSpace(item.PathName))
            .GroupBy(item => item.PathName.Trim(), StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);

        Dictionary<int, NetworkInboundRecord> orphanInboundByAssetId =
            await ResolveOrphanInboundRecordsByAssetIdAsync(assets);

        List<int> filingFactIds = assets
            .Select(item => item.SourceFilingFactId)
            .Concat(inboundItems.Select(item => item.SourceFilingFactId))
            .Where(id => id is > 0)
            .Select(id => id!.Value)
            .Distinct()
            .ToList();
        Dictionary<int, YearlyArchiveFilingFact> filingFactMap =
            await _repository.GetFilingFactsByIdsAsync(filingFactIds);
        List<int> mediaItemIds = filingFactMap.Values
            .Select(item => item.MediaItemId)
            .Where(id => id > 0)
            .Distinct()
            .ToList();
        List<int> inboundRecordIds = inboundRecordMap.Keys
            .Concat(orphanInboundByAssetId.Values.Select(item => item.Id))
            .Distinct()
            .ToList();
        List<int> outboundRecordIds = outboundRecordMap.Keys.ToList();
        List<NetworkOnNetElectronicMediaSnapshot> electronicSnapshots =
            await _repository.GetElectronicMediaSnapshotsAsync(mediaItemIds, inboundRecordIds, outboundRecordIds);

        NetworkOnNetAssetDisplaySupport.EnrichListItems(
            assets,
            inboundItemMap,
            inboundRecordMap,
            outboundItemMap,
            outboundRecordMap,
            serverPathMap,
            filingFactMap,
            electronicSnapshots,
            orphanInboundByAssetId);
    }

    /// <summary>
    /// 入网产生台账缺少 OriginInboundItemId 时，按资料子项名匹配挂在入网单上的电子介质，回退定位主单。
    /// </summary>
    private async Task<Dictionary<int, NetworkInboundRecord>> ResolveOrphanInboundRecordsByAssetIdAsync(
        IReadOnlyList<NetworkOnNetAsset> assets)
    {
        List<NetworkOnNetAsset> orphans = assets
            .Where(item =>
                item.OriginInboundItemId is not > 0
                && item.OriginOutboundItemId is not > 0
                && string.Equals(
                    item.OriginKind?.Trim(),
                    NetworkTransferDomainValues.OriginKindInbound,
                    StringComparison.Ordinal))
            .ToList();
        if (orphans.Count == 0)
        {
            return new Dictionary<int, NetworkInboundRecord>();
        }

        List<string> contentDescs = orphans
            .Select(item => item.AssetName?.Trim() ?? string.Empty)
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Distinct(StringComparer.Ordinal)
            .ToList();
        List<NetworkOnNetElectronicMediaSnapshot> snapshots =
            await _repository.GetElectronicMediaSnapshotsByInboundContentDescsAsync(contentDescs);
        if (snapshots.Count == 0)
        {
            return new Dictionary<int, NetworkInboundRecord>();
        }

        Dictionary<int, NetworkInboundRecord> inboundRecords =
            await _repository.GetInboundRecordsByIdsAsync(
                snapshots
                    .Where(item => item.InboundRecordId is > 0)
                    .Select(item => item.InboundRecordId!.Value)
                    .Distinct()
                    .ToList());
        if (inboundRecords.Count == 0)
        {
            return new Dictionary<int, NetworkInboundRecord>();
        }

        ILookup<string, NetworkOnNetElectronicMediaSnapshot> snapshotsByName = snapshots
            .Where(item => item.InboundRecordId is > 0)
            .ToLookup(item => item.ContentDesc?.Trim() ?? string.Empty, StringComparer.Ordinal);

        var result = new Dictionary<int, NetworkInboundRecord>();
        foreach (NetworkOnNetAsset asset in orphans)
        {
            string assetName = asset.AssetName?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(assetName))
            {
                continue;
            }

            List<NetworkOnNetElectronicMediaSnapshot> candidates = snapshotsByName[assetName].ToList();
            NetworkOnNetElectronicMediaSnapshot? matched = MatchOrphanInboundSnapshot(asset, candidates, inboundRecords);
            if (matched?.InboundRecordId is int inboundRecordId
                && inboundRecords.TryGetValue(inboundRecordId, out NetworkInboundRecord? inbound))
            {
                result[asset.Id] = inbound;
            }
        }

        return result;
    }

    private static NetworkOnNetElectronicMediaSnapshot? MatchOrphanInboundSnapshot(
        NetworkOnNetAsset asset,
        IReadOnlyList<NetworkOnNetElectronicMediaSnapshot> candidates,
        IReadOnlyDictionary<int, NetworkInboundRecord> inboundRecords)
    {
        if (candidates.Count == 0)
        {
            return null;
        }

        if (candidates.Count == 1)
        {
            return candidates[0];
        }

        string serverPath = asset.ServerPath?.Trim() ?? string.Empty;
        string projectName = asset.ProjectName?.Trim() ?? string.Empty;
        string year = asset.Year?.Trim() ?? string.Empty;
        List<NetworkOnNetElectronicMediaSnapshot> narrowed = candidates
            .Where(item =>
                item.InboundRecordId is int inboundRecordId
                && inboundRecords.TryGetValue(inboundRecordId, out NetworkInboundRecord? inbound)
                && string.Equals(inbound.TargetServerPath?.Trim(), serverPath, StringComparison.Ordinal)
                && string.Equals(inbound.ProjectName?.Trim(), projectName, StringComparison.Ordinal)
                && string.Equals(inbound.Year?.Trim(), year, StringComparison.Ordinal))
            .ToList();
        return narrowed.Count == 1 ? narrowed[0] : null;
    }

    public async Task<IReadOnlyList<NetworkOnNetDisposalRecord>> SearchDisposalRecordsAsync(
        string? keyword,
        int? status,
        int? applyYear) =>
        await _repository.SearchDisposalRecordsAsync(keyword, status, applyYear);

    public Task<NetworkOnNetDisposalRecord?> GetDisposalByIdAsync(int recordId) =>
        _repository.GetDisposalByIdAsync(recordId);

    public async Task<IReadOnlyList<NetworkOnNetAsset>> GetSelectableDisposalAssetsAsync(
        int? currentDisposalRecordId = null)
    {
        List<NetworkOnNetAsset> assets = await _repository.GetSelectableDisposalAssetsAsync(currentDisposalRecordId);
        await EnrichOnNetAssetListItemsAsync(assets, _serverPathSettingService.GetAll());
        return assets;
    }

    public async Task<IReadOnlyList<NetworkOnNetAsset>> GetOnNetAssetsByIdsAsync(IReadOnlyCollection<int> assetIds)
    {
        List<NetworkOnNetAsset> assets = await _repository.GetOnNetAssetsByIdsAsync(assetIds);
        await EnrichOnNetAssetListItemsAsync(assets, _serverPathSettingService.GetAll());
        return assets;
    }

    public async Task<IReadOnlyList<ElectronicMediaItemEntryDisplayItem>> GetOnNetAssetContentEntriesAsync(int mediaItemId)
    {
        List<YearlyArchiveRegisterElectronicMediaItemEntry> entries =
            await _repository.GetElectronicMediaEntriesByMediaItemIdAsync(mediaItemId);
        return entries
            .Select(item => new ElectronicMediaItemEntryDisplayItem(
                item.EntryKind?.Trim() ?? string.Empty,
                item.EntryName?.Trim() ?? string.Empty,
                ElectronicMediaItemSupport.FormatModifiedDate(item.CreatedAt),
                ElectronicMediaItemSupport.FormatModifiedDate(item.ModifiedAt),
                item.SizeMb))
            .ToList();
    }

    public async Task<NetworkOnNetDisposalRecord> CreateDisposalDraftAsync(
        NetworkOnNetDisposalRecord draft,
        IReadOnlyList<NetworkOnNetDisposalItem> items,
        User currentUser)
    {
        EnsureArchiveAdmin(currentUser);
        ArgumentNullException.ThrowIfNull(draft);
        var builtItems = await BuildDisposalItemsAsync(items, currentDisposalRecordId: null);

        DateTime now = DateTime.Now;
        string disposalNo = string.IsNullOrWhiteSpace(draft.DisposalNo)
            ? await GenerateNextDisposalNoAsync()
            : draft.DisposalNo.Trim();

        var record = new NetworkOnNetDisposalRecord
        {
            DisposalNo = disposalNo,
            Status = NetworkOnNetDisposalRecord.StatusDraft,
            DisposalReason = BuildDistinctSummary(builtItems.Select(item => item.DisposalReason)),
            DispositionMethod = BuildDistinctSummary(builtItems.Select(item => item.DispositionMethod)),
            Reason = draft.Reason?.Trim() ?? string.Empty,
            Remark = draft.Remark?.Trim() ?? string.Empty,
            ApplicantUserId = currentUser.Id,
            ApplicantName = ResolveUserDisplayName(currentUser),
            ApplicantDept = currentUser.Department?.Trim() ?? string.Empty,
            ApplyTime = now,
            CreatedAt = now,
            UpdatedAt = now,
            Items = builtItems
        };

        if (record.Items.Count == 0)
        {
            throw new InvalidOperationException("请至少选择一条在网对象。");
        }

        _repository.AddDisposal(record);
        await _repository.SaveChangesAsync();
        _repository.ClearChangeTracker();
        return (await _repository.GetDisposalByIdAsync(record.Id))!;
    }

    public async Task<NetworkOnNetDisposalRecord> UpdateDisposalDraftAsync(
        NetworkOnNetDisposalRecord draft,
        IReadOnlyList<NetworkOnNetDisposalItem> items,
        User currentUser)
    {
        EnsureArchiveAdmin(currentUser);
        ArgumentNullException.ThrowIfNull(draft);
        _repository.ClearChangeTracker();
        var existing = await _repository.GetDisposalByIdAsync(draft.Id, tracking: true)
            ?? throw new InvalidOperationException("未找到在网处置单。");

        if (existing.Status != NetworkOnNetDisposalRecord.StatusDraft)
        {
            throw new InvalidOperationException("仅草稿状态的处置单可编辑。");
        }

        var builtItems = await BuildDisposalItemsAsync(items, existing.Id);
        existing.DisposalReason = BuildDistinctSummary(builtItems.Select(item => item.DisposalReason));
        existing.DispositionMethod = BuildDistinctSummary(builtItems.Select(item => item.DispositionMethod));
        existing.Reason = draft.Reason?.Trim() ?? string.Empty;
        existing.Remark = draft.Remark?.Trim() ?? string.Empty;
        existing.UpdatedAt = DateTime.Now;

        if (existing.Items.Count > 0)
        {
            _repository.RemoveDisposalItems(existing.Items.ToList());
            existing.Items.Clear();
        }

        foreach (var item in builtItems)
        {
            existing.Items.Add(item);
        }

        if (existing.Items.Count == 0)
        {
            throw new InvalidOperationException("请至少选择一条在网对象。");
        }

        await _repository.SaveChangesAsync();
        _repository.ClearChangeTracker();
        return (await _repository.GetDisposalByIdAsync(existing.Id))!;
    }

    public async Task SubmitDisposalAsync(int recordId, User currentUser)
    {
        EnsureArchiveAdmin(currentUser);
        var existing = await _repository.GetDisposalByIdAsync(recordId, tracking: true)
            ?? throw new InvalidOperationException("未找到在网处置单。");

        if (existing.Status != NetworkOnNetDisposalRecord.StatusDraft)
        {
            throw new InvalidOperationException("仅草稿状态可提交。");
        }

        if (existing.Items.Count == 0)
        {
            throw new InvalidOperationException("请至少选择一条在网对象。");
        }

        HashSet<int> selectableIds = (await _repository.GetSelectableDisposalAssetsAsync(existing.Id))
            .Select(item => item.Id)
            .ToHashSet();
        NetworkOnNetDisposalValidationSupport.EnsureValidForSubmit(
            existing.Reason,
            existing.Items.ToList(),
            selectableIds);

        await LockDisposalAssetsAsync(existing);

        DateTime now = DateTime.Now;
        existing.Status = NetworkOnNetDisposalRecord.StatusSubmitted;
        existing.SubmittedAt = now;
        existing.UpdatedAt = now;
        await _repository.SaveChangesAsync();
    }

    public async Task ApproveDisposalAsync(int recordId, User currentUser)
    {
        EnsureArchiveAdmin(currentUser);
        var existing = await _repository.GetDisposalByIdAsync(recordId, tracking: true)
            ?? throw new InvalidOperationException("未找到在网处置单。");

        var gate = OfflineApprovalLifecycleSupport.TryTransition(
            new OfflineApprovalLifecycleSupport.GateContext(
                existing.Status,
                existing.SignedAttachmentUploaded,
                OfflineApprovalLifecycleSupport.FlowKind.DisposalUnlockUpload,
                OfflineApprovalLifecycleSupport.ActorRole.ArchiveAdmin),
            OfflineApprovalLifecycleSupport.Action.ApprovePass);
        if (!gate.Allowed)
        {
            throw new InvalidOperationException(gate.DenyMessage ?? "当前状态不允许审批。");
        }

        var users = _userService.GetAllUsers();
        var chain = await _approvalWorkflowService.ResolveAsync(
            new ApprovalChainResolveRequest
            {
                BusinessType = ApprovalWorkflowBusinessTypes.NetworkOnNetDisposal,
                FieldValues = ApprovalChainApplySupport.BuildNetworkOnNetDisposalFieldValues(existing)
            },
            users);
        ApprovalChainApplySupport.ApplyToNetworkOnNetDisposal(existing, chain, DateTime.Now);

        var missing = ApprovalChainApplySupport.CollectMissingSignerErrors(
            chain,
            nodeKey => ApprovalChainApplySupport.ReadNetworkOnNetDisposalSigner(existing, nodeKey));
        if (missing.Count > 0)
        {
            throw new InvalidOperationException(
                string.Join(Environment.NewLine, missing)
                + Environment.NewLine
                + "请在「审核审批」中配置或在用户管理中维护对应角色后再审批通过。");
        }

        DateTime now = DateTime.Now;
        existing.ApprovedBy = ResolveUserDisplayName(currentUser);
        existing.ApprovedTime = now;
        existing.ApprovalOpinion = string.Empty;
        existing.DeptHead = NormalizeReviewSignerName(existing.DeptHead);
        if (chain.DeptHead.IsEnabled)
        {
            existing.DeptHeadDate ??= now.Date;
        }

        existing.ArchiveRoomHead = NormalizeReviewSignerName(existing.ArchiveRoomHead);
        if (chain.ArchiveRoomHead.IsEnabled)
        {
            existing.ArchiveRoomHeadDate ??= now.Date;
        }

        existing.ProductionHead = NormalizeReviewSignerName(existing.ProductionHead);
        if (chain.ProductionHead.IsEnabled)
        {
            existing.ProductionHeadDate ??= now.Date;
        }

        existing.ArchiveDeputyPresident = NormalizeReviewSignerName(existing.ArchiveDeputyPresident);
        if (chain.ArchiveDeputyPresident.IsEnabled)
        {
            existing.ArchiveDeputyPresidentDate ??= now.Date;
        }

        existing.ProductionVicePresident = NormalizeReviewSignerName(existing.ProductionVicePresident);
        if (chain.ProductionVicePresident.IsEnabled)
        {
            existing.ProductionVicePresidentDate ??= now.Date;
        }

        existing.Status = gate.NextStatus ?? NetworkOnNetDisposalRecord.StatusApproved;
        existing.UpdatedAt = now;
        await _repository.SaveChangesAsync();
    }

    public async Task UpdateDisposalReviewSignersAsync(
        int recordId,
        string? deptHead,
        DateTime? deptHeadDate,
        string? archiveRoomHead,
        DateTime? archiveRoomHeadDate,
        string? productionHead,
        DateTime? productionHeadDate,
        string? archiveDeputyPresident,
        DateTime? archiveDeputyPresidentDate,
        string? productionVicePresident,
        DateTime? productionVicePresidentDate,
        User currentUser)
    {
        EnsureArchiveAdmin(currentUser);
        var existing = await _repository.GetDisposalByIdAsync(recordId, tracking: true)
            ?? throw new InvalidOperationException("未找到在网处置单。");

        if (existing.Status is not (NetworkOnNetDisposalRecord.StatusApproved
            or NetworkOnNetDisposalRecord.StatusSignedUploaded))
        {
            throw new InvalidOperationException("仅已审批或已确认可上传状态可修改审核审批人。");
        }

        var minDate = ApprovalSignatureDateSupport.ResolveMinDate(existing.FirstPrintedAt, existing.LastPrintedAt, existing.PrintCount);
        ThrowIfSignatureDateInvalid(deptHeadDate, minDate, "部门审核日期");
        ThrowIfSignatureDateInvalid(archiveRoomHeadDate, minDate, "资料室负责人日期");
        ThrowIfSignatureDateInvalid(productionHeadDate, minDate, "生产科负责人日期");
        ThrowIfSignatureDateInvalid(archiveDeputyPresidentDate, minDate, "分管资料院长签字日期");
        ThrowIfSignatureDateInvalid(productionVicePresidentDate, minDate, "分管生产院长签字日期");

        existing.DeptHead = NormalizeReviewSignerName(deptHead);
        existing.DeptHeadDate = ApprovalSignatureDateSupport.Clamp(deptHeadDate, minDate);
        existing.ArchiveRoomHead = NormalizeReviewSignerName(archiveRoomHead);
        existing.ArchiveRoomHeadDate = ApprovalSignatureDateSupport.Clamp(archiveRoomHeadDate, minDate);
        existing.ProductionHead = NormalizeReviewSignerName(productionHead);
        existing.ProductionHeadDate = ApprovalSignatureDateSupport.Clamp(productionHeadDate, minDate);
        existing.ArchiveDeputyPresident = NormalizeReviewSignerName(archiveDeputyPresident);
        existing.ArchiveDeputyPresidentDate = ApprovalSignatureDateSupport.Clamp(archiveDeputyPresidentDate, minDate);
        existing.ProductionVicePresident = NormalizeReviewSignerName(productionVicePresident);
        existing.ProductionVicePresidentDate = ApprovalSignatureDateSupport.Clamp(productionVicePresidentDate, minDate);
        existing.UpdatedAt = DateTime.Now;
        await _repository.SaveChangesAsync();
    }

    private static void ThrowIfSignatureDateInvalid(DateTime? value, DateTime? minDate, string fieldLabel)
    {
        var error = ApprovalSignatureDateSupport.ValidateNotBeforePrint(value, minDate, fieldLabel);
        if (!string.IsNullOrWhiteSpace(error))
        {
            throw new InvalidOperationException(error);
        }
    }

    public async Task ConfirmDisposalReadyForUploadAsync(int recordId, User currentUser)
    {
        EnsureArchiveAdmin(currentUser);
        var existing = await _repository.GetDisposalByIdAsync(recordId, tracking: true)
            ?? throw new InvalidOperationException("未找到在网处置单。");

        var gate = OfflineApprovalLifecycleSupport.TryTransition(
            new OfflineApprovalLifecycleSupport.GateContext(
                existing.Status,
                existing.SignedAttachmentUploaded,
                OfflineApprovalLifecycleSupport.FlowKind.DisposalUnlockUpload,
                OfflineApprovalLifecycleSupport.ActorRole.ArchiveAdmin),
            OfflineApprovalLifecycleSupport.Action.ConfirmMidStep);
        if (!gate.Allowed)
        {
            throw new InvalidOperationException(gate.DenyMessage ?? "当前状态不允许确认可上传。");
        }

        DateTime now = DateTime.Now;
        existing.ConfirmedBy = ResolveUserDisplayName(currentUser);
        existing.ConfirmedTime = now;
        existing.Status = gate.NextStatus ?? NetworkOnNetDisposalRecord.StatusSignedUploaded;
        existing.UpdatedAt = now;
        await _repository.SaveChangesAsync();
    }

    public async Task CompleteDisposalAsync(int recordId, User currentUser)
    {
        EnsureArchiveAdmin(currentUser);
        var existing = await _repository.GetDisposalByIdAsync(recordId, tracking: true)
            ?? throw new InvalidOperationException("未找到在网处置单。");

        var gate = OfflineApprovalLifecycleSupport.TryTransition(
            new OfflineApprovalLifecycleSupport.GateContext(
                existing.Status,
                existing.SignedAttachmentUploaded,
                OfflineApprovalLifecycleSupport.FlowKind.DisposalUnlockUpload,
                OfflineApprovalLifecycleSupport.ActorRole.ArchiveAdmin),
            OfflineApprovalLifecycleSupport.Action.Complete);
        if (!gate.Allowed)
        {
            throw new InvalidOperationException(gate.DenyMessage ?? "当前状态不允许办结。");
        }

        var attachments = await _repository.GetAttachmentsAsync(
            NetworkTransferDomainValues.DisposalAttachmentBusinessType,
            existing.DisposalNo);
        var assets = await _repository.GetOnNetAssetsByIdsAsync(
            existing.Items.Select(item => item.OnNetAssetId).ToList(),
            tracking: true);
        HashSet<int> existingAssetIds = assets.Select(item => item.Id).ToHashSet();
        var users = _userService.GetAllUsers();
        var chain = await _approvalWorkflowService.ResolveAsync(
            new ApprovalChainResolveRequest
            {
                BusinessType = ApprovalWorkflowBusinessTypes.NetworkOnNetDisposal,
                FieldValues = ApprovalChainApplySupport.BuildNetworkOnNetDisposalFieldValues(existing)
            },
            users);
        NetworkOnNetDisposalValidationSupport.EnsureValidForComplete(
            existing.Reason,
            existing.Items.ToList(),
            chain.DeptHead.IsEnabled,
            existing.DeptHead,
            existing.DeptHeadDate,
            chain.ArchiveRoomHead.IsEnabled,
            existing.ArchiveRoomHead,
            existing.ArchiveRoomHeadDate,
            chain.ProductionHead.IsEnabled,
            existing.ProductionHead,
            existing.ProductionHeadDate,
            chain.ArchiveDeputyPresident.IsEnabled,
            existing.ArchiveDeputyPresident,
            existing.ArchiveDeputyPresidentDate,
            chain.ProductionVicePresident.IsEnabled,
            existing.ProductionVicePresident,
            existing.ProductionVicePresidentDate,
            attachments,
            existingAssetIds);

        DateTime now = DateTime.Now;
        foreach (var asset in assets)
        {
            asset.LifecycleStatus = NetworkTransferDomainValues.LifecycleDisposed;
            asset.UpdatedAt = now;
        }

        existing.Status = gate.NextStatus ?? NetworkOnNetDisposalRecord.StatusCompleted;
        existing.CompletedAt = now;
        existing.CompletedBy = ResolveUserDisplayName(currentUser);
        existing.UpdatedAt = now;
        await _repository.SaveChangesAsync();
    }

    public async Task WithdrawDisposalAsync(int recordId, string? reason, User currentUser)
    {
        EnsureArchiveAdmin(currentUser);
        var existing = await _repository.GetDisposalByIdAsync(recordId, tracking: true)
            ?? throw new InvalidOperationException("未找到在网处置单。");

        var gate = OfflineApprovalLifecycleSupport.TryTransition(
            new OfflineApprovalLifecycleSupport.GateContext(
                existing.Status,
                existing.SignedAttachmentUploaded,
                OfflineApprovalLifecycleSupport.FlowKind.DisposalUnlockUpload,
                OfflineApprovalLifecycleSupport.ActorRole.ArchiveAdmin),
            OfflineApprovalLifecycleSupport.Action.Withdraw);
        if (!gate.Allowed)
        {
            throw new InvalidOperationException(gate.DenyMessage ?? "当前状态不可撤回作废。");
        }

        if (existing.Status != NetworkOnNetDisposalRecord.StatusDraft)
        {
            await UnlockDisposalAssetsAsync(existing);
        }

        DateTime now = DateTime.Now;
        existing.Status = gate.NextStatus ?? NetworkOnNetDisposalRecord.StatusWithdrawn;
        existing.WithdrawnAt = now;
        existing.WithdrawReason = reason?.Trim() ?? string.Empty;
        existing.UpdatedAt = now;
        await _repository.SaveChangesAsync();
    }

    public async Task ForceVoidDisposalAsync(int recordId, string? reason, User currentUser)
    {
        EnsureArchiveAdmin(currentUser);
        var existing = await _repository.GetDisposalByIdAsync(recordId, tracking: true)
            ?? throw new InvalidOperationException("未找到在网处置单。");

        string settingCode = await _businessLogicSettingsService.GetApplicationOverdueSettingCodeAsync();
        bool isOverdue = _businessLogicSettingsService.IsEligibleForAdminForceVoid(existing.ApplyTime, settingCode);
        var gate = OfflineApprovalLifecycleSupport.TryTransition(
            new OfflineApprovalLifecycleSupport.GateContext(
                existing.Status,
                existing.SignedAttachmentUploaded,
                OfflineApprovalLifecycleSupport.FlowKind.DisposalUnlockUpload,
                OfflineApprovalLifecycleSupport.ActorRole.ArchiveAdmin,
                forceVoidEligible: isOverdue),
            OfflineApprovalLifecycleSupport.Action.ForceVoid);
        if (!gate.Allowed)
        {
            if (!isOverdue
                && existing.Status is NetworkOnNetDisposalRecord.StatusDraft
                    or NetworkOnNetDisposalRecord.StatusSubmitted)
            {
                throw new InvalidOperationException(_businessLogicSettingsService.BuildNotEligibleMessage(settingCode));
            }

            throw new InvalidOperationException(gate.DenyMessage ?? "当前状态不可强制作废。");
        }

        if (existing.Status != NetworkOnNetDisposalRecord.StatusDraft)
        {
            await UnlockDisposalAssetsAsync(existing);
        }

        DateTime now = DateTime.Now;
        existing.Status = gate.NextStatus ?? NetworkOnNetDisposalRecord.StatusForceWithdrawn;
        existing.WithdrawnAt = now;
        existing.WithdrawReason = string.IsNullOrWhiteSpace(reason) ? "资料管理员强制作废" : reason.Trim();
        existing.UpdatedAt = now;
        await _repository.SaveChangesAsync();
    }

    public async Task<IReadOnlyList<SystemAttachment>> GetAttachmentsAsync(string businessType, string businessNo) =>
        await _repository.GetAttachmentsAsync(businessType, businessNo);

    /// <inheritdoc />
    public Task<SystemAttachment?> GetAttachmentByIdAsync(int attachmentId) =>
        _repository.GetAttachmentByIdAsync(attachmentId);

    public async Task<(bool Ok, string Message, SystemAttachment? Attachment)> UploadAttachmentAsync(
        string businessType,
        int recordId,
        string businessNo,
        string fileCategory,
        string fileName,
        string extension,
        long fileSize,
        byte[] fileContent,
        User currentUser)
    {
        EnsureArchiveAdmin(currentUser);
        if (string.IsNullOrWhiteSpace(fileCategory))
        {
            return (false, "请选择附件分类。", null);
        }

        if (fileContent == null || fileContent.Length == 0)
        {
            return (false, "附件内容为空。", null);
        }

        string category = fileCategory.Trim();
        string? statusError = await ValidateAttachmentUploadStatusAsync(businessType, recordId, category);
        if (!string.IsNullOrWhiteSpace(statusError))
        {
            return (false, statusError, null);
        }

        var attachment = new SystemAttachment
        {
            BusinessType = businessType.Trim(),
            BusinessNo = businessNo.Trim(),
            BusinessId = recordId,
            FileName = fileName?.Trim() ?? string.Empty,
            Extension = extension?.Trim() ?? string.Empty,
            FileSize = fileSize,
            FileContent = fileContent,
            FileCategory = category,
            UploadTime = DateTime.Now,
            UploaderName = ResolveUserDisplayName(currentUser)
        };

        _repository.AddAttachment(attachment);

        if (string.Equals(
                category,
                NetworkTransferDomainValues.AttachmentCategorySignedForm,
                StringComparison.Ordinal))
        {
            await MarkSignedUploadedAsync(businessType, recordId, currentUser);
        }

        await _repository.SaveChangesAsync();
        return (true, "上传成功。", attachment);
    }

    public async Task<(bool Ok, string Message)> DeleteAttachmentAsync(int attachmentId, User currentUser)
    {
        EnsureArchiveAdmin(currentUser);
        var attachment = await _repository.GetAttachmentByIdAsync(attachmentId);
        if (attachment == null)
        {
            return (false, "附件不存在。");
        }

        string? completedError = await ValidateAttachmentDeleteWhenCompletedAsync(
            attachment.BusinessType,
            attachment.BusinessId);
        if (!string.IsNullOrWhiteSpace(completedError))
        {
            return (false, completedError);
        }

        _repository.RemoveAttachment(attachment);
        await _repository.SaveChangesAsync();
        return (true, "已删除。");
    }

    /// <summary>
    /// 入网/出网/在网处置：附件上传状态门禁（走 ApprovalAttachmentPolicySupport）。
    /// </summary>
    private async Task<string?> ValidateAttachmentUploadStatusAsync(
        string businessType,
        int recordId,
        string category)
    {
        if (!ApprovalAttachmentPolicySupport.TryGet(businessType, out var policy))
        {
            return null;
        }

        int status;
        bool signedUploaded;
        if (string.Equals(businessType, NetworkTransferDomainValues.InboundAttachmentBusinessType, StringComparison.Ordinal))
        {
            (int Status, bool SignedAttachmentUploaded)? inboundGate = await _repository.GetInboundAttachmentGateAsync(recordId);
            if (inboundGate == null)
            {
                return "未找到入网申请单。";
            }

            status = inboundGate.Value.Status;
            signedUploaded = inboundGate.Value.SignedAttachmentUploaded;
        }
        else if (string.Equals(businessType, NetworkTransferDomainValues.OutboundAttachmentBusinessType, StringComparison.Ordinal))
        {
            var record = await _repository.GetOutboundByIdAsync(recordId);
            if (record == null)
            {
                return "未找到出网申请单。";
            }

            status = record.Status;
            signedUploaded = record.SignedAttachmentUploaded;
        }
        else if (string.Equals(businessType, NetworkTransferDomainValues.DisposalAttachmentBusinessType, StringComparison.Ordinal))
        {
            var record = await _repository.GetDisposalByIdAsync(recordId);
            if (record == null)
            {
                return "未找到在网数据处置单。";
            }

            status = record.Status;
            signedUploaded = record.SignedAttachmentUploaded;
        }
        else
        {
            return null;
        }

        var gate = ApprovalAttachmentPolicySupport.EvaluateUpload(
            policy,
            status,
            signedUploaded,
            category,
            isArchiveAdmin: true);
        return gate.Allowed ? null : gate.DenyMessage;
    }

    private async Task<string?> ValidateAttachmentDeleteWhenCompletedAsync(string? businessType, int businessId)
    {
        int? status = null;
        if (string.Equals(businessType, NetworkTransferDomainValues.InboundAttachmentBusinessType, StringComparison.Ordinal))
        {
            status = (await _repository.GetInboundByIdAsync(businessId))?.Status;
        }
        else if (string.Equals(businessType, NetworkTransferDomainValues.OutboundAttachmentBusinessType, StringComparison.Ordinal))
        {
            status = (await _repository.GetOutboundByIdAsync(businessId))?.Status;
        }
        else if (string.Equals(businessType, NetworkTransferDomainValues.DisposalAttachmentBusinessType, StringComparison.Ordinal))
        {
            status = (await _repository.GetDisposalByIdAsync(businessId))?.Status;
        }

        if (status == null)
        {
            return null;
        }

        var gate = OfflineApprovalLifecycleSupport.EvaluateAttachmentDelete(status.Value);
        return gate.Allowed ? null : gate.DenyMessage;
    }

    private async Task MarkSignedUploadedAsync(string businessType, int recordId, User currentUser)
    {
        DateTime now = DateTime.Now;
        string uploader = ResolveUserDisplayName(currentUser);
        if (string.Equals(businessType, NetworkTransferDomainValues.InboundAttachmentBusinessType, StringComparison.Ordinal))
        {
            await _repository.TryMarkInboundSignedUploadedAsync(recordId, uploader, now);
            return;
        }

        if (string.Equals(businessType, NetworkTransferDomainValues.OutboundAttachmentBusinessType, StringComparison.Ordinal))
        {
            var record = await _repository.GetOutboundByIdAsync(recordId, tracking: true);
            if (record != null)
            {
                record.SignedAttachmentUploaded = true;
                record.SignedAttachmentUploadedTime = now;
                record.SignedAttachmentUploader = uploader;
                record.UpdatedAt = now;
            }

            return;
        }

        if (string.Equals(businessType, NetworkTransferDomainValues.DisposalAttachmentBusinessType, StringComparison.Ordinal))
        {
            var record = await _repository.GetDisposalByIdAsync(recordId, tracking: true);
            if (record != null)
            {
                record.SignedAttachmentUploaded = true;
                record.SignedAttachmentUploadedTime = now;
                record.SignedAttachmentUploader = uploader;
                record.UpdatedAt = now;
            }
        }
    }

    private async Task<List<NetworkInboundItem>> NormalizeInboundItemsAsync(
        NetworkInboundRecord draft,
        IReadOnlyList<NetworkInboundItem> items)
    {
        string sourceKind = draft.SourceKind?.Trim() ?? string.Empty;
        if (!NetworkTransferDomainValues.IsValidSourceKind(sourceKind))
        {
            throw new InvalidOperationException("请选择有效的数据源类别。");
        }

        if (NetworkTransferDomainValues.IsExternalOfflineSource(sourceKind))
        {
            return [];
        }

        if (NetworkTransferDomainValues.IsArchivedElectronicSearchSource(sourceKind))
        {
            if (!draft.SourceResultSetId.HasValue || draft.SourceResultSetId.Value <= 0)
            {
                throw new InvalidOperationException("存档资料入网必须挂接电子资料检索结果集。");
            }

            var selectedIds = items?
                .Where(item => item.SourceResultSetItemId.HasValue)
                .Select(item => item.SourceResultSetItemId!.Value)
                .ToList();

            var imported = await BuildInboundItemsFromElectronicSearchAsync(
                draft.SourceResultSetId.Value,
                selectedIds is { Count: > 0 } ? selectedIds : null);

            // 保留用户填写的服务器路径/密级/体量/类别
            var pathMap = (items ?? Array.Empty<NetworkInboundItem>())
                .Where(item => item.SourceResultSetItemId.HasValue)
                .ToDictionary(item => item.SourceResultSetItemId!.Value, item => item);

            foreach (var item in imported)
            {
                if (item.SourceResultSetItemId.HasValue
                    && pathMap.TryGetValue(item.SourceResultSetItemId.Value, out var edited))
                {
                    if (!string.IsNullOrWhiteSpace(edited.AssetKind))
                    {
                        item.AssetKind = edited.AssetKind.Trim();
                    }

                    item.ConfidentialLevel = edited.ConfidentialLevel?.Trim() ?? string.Empty;
                    item.DataSizeText = edited.DataSizeText?.Trim() ?? string.Empty;
                    if (!string.IsNullOrWhiteSpace(edited.AssetName))
                    {
                        item.AssetName = edited.AssetName.Trim();
                    }
                }
            }

            string sharedPath = (items ?? Array.Empty<NetworkInboundItem>())
                .Select(row => row.TargetServerPath?.Trim())
                .FirstOrDefault(path => !string.IsNullOrWhiteSpace(path))
                ?? pathMap.Values
                    .Select(row => row.TargetServerPath?.Trim())
                    .FirstOrDefault(path => !string.IsNullOrWhiteSpace(path))
                ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(sharedPath))
            {
                foreach (NetworkInboundItem item in imported)
                {
                    item.TargetServerPath = sharedPath;
                }
            }

            return imported.ToList();
        }

        if (items == null || items.Count == 0)
        {
            throw new InvalidOperationException("请至少录入一条入网明细。");
        }

        DateTime now = DateTime.Now;
        int sort = 1;
        var result = new List<NetworkInboundItem>();
        foreach (var item in items)
        {
            string assetKind = item.AssetKind?.Trim() ?? string.Empty;
            string dataSizeText = item.DataSizeText?.Trim() ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(dataSizeText)
                && NetworkInboundItemDisplaySupport.TryParseDataSizeText(dataSizeText, out decimal parsed, out string unit))
            {
                dataSizeText = NetworkInboundItemDisplaySupport.ComposeDataSizeText(parsed, unit);
            }

            result.Add(new NetworkInboundItem
            {
                SortOrder = sort++,
                AssetKind = assetKind,
                AssetName = item.AssetName?.Trim() ?? string.Empty,
                ItemName = item.ItemName?.Trim() ?? string.Empty,
                ConfidentialLevel = item.ConfidentialLevel?.Trim() ?? string.Empty,
                DataSizeText = dataSizeText,
                TargetServerPath = item.TargetServerPath?.Trim() ?? string.Empty,
                SourceKind = sourceKind,
                CreatedAt = now
            });
        }

        return result;
    }

    private static void ApplyOutboundHeader(NetworkOutboundRecord target, NetworkOutboundRecord draft)
    {
        target.DestinationKind = draft.DestinationKind?.Trim() ?? string.Empty;
        target.DestinationUnit = NetworkTransferDomainValues.ResolveOutboundDestinationUnit(
            draft.DestinationKind,
            draft.DestinationUnit);
        target.MaterialName = draft.MaterialName?.Trim() ?? string.Empty;
        target.ServerPath = draft.ServerPath?.Trim() ?? string.Empty;
        target.MaterialPath = draft.MaterialPath?.Trim() ?? string.Empty;
        target.ProjectName = draft.ProjectName?.Trim() ?? string.Empty;
        target.ArchivePurpose = ResolveOutboundArchivePurpose(draft);
        target.Year = draft.Year?.Trim() ?? string.Empty;
        target.Reason = draft.Reason?.Trim() ?? string.Empty;
        target.OtherRequests = draft.OtherRequests?.Trim() ?? string.Empty;
        target.ProofMaterialNote = NormalizeOutboundProofMaterialNote(draft.ProofMaterialNote);
    }

    private async Task EnsureArchiveFilingAppendTargetsAsync(NetworkOutboundRecord record)
    {
        if (!NetworkTransferDomainValues.IsArchiveFilingDestination(record.DestinationKind))
        {
            return;
        }

        foreach (YearlyArchiveRegisterMedia media in record.MediaEntries ?? [])
        {
            if (media.AppendTargetElectronicUnitId is not > 0)
            {
                continue;
            }

            await _archiveFilingService.EnsureOutboundArchiveAppendTargetAsync(
                media.AppendTargetElectronicUnitId.Value,
                record.ProjectName,
                record.Year,
                media.AppendTargetHardDiskCode);
        }
    }

    private async Task ReplaceOutboundMediaAndItemsAsync(
        NetworkOutboundRecord record,
        IReadOnlyList<YearlyArchiveRegisterMedia> mediaEntries)
    {
        if (NetworkTransferDomainValues.IsArchiveFilingDestination(record.DestinationKind))
        {
            NetworkOutboundRegisterMediaRulesSupport.NormalizeArchiveFilingCarrier(mediaEntries);
        }

        await _repository.ReplaceOutboundMediaEntriesAsync(record.Id, mediaEntries);
        if (record.Items.Count > 0)
        {
            _repository.RemoveOutboundItems(record.Items.ToList());
            record.Items.Clear();
        }

        foreach (NetworkOutboundItem item in NetworkOutboundOnNetAssetMappingSupport.BuildItemSnapshots(record, mediaEntries))
        {
            record.Items.Add(item);
        }
    }

    /// <summary>
    /// 出网办结写台账：原件改为「曾出网」（拷贝后仍在网）；无关联对象时新建同等状态台账。
    /// </summary>
    private async Task CompleteOutboundLedgerAsync(
        NetworkOutboundRecord existing,
        string operatorName,
        DateTime now)
    {
        if (existing.Items.Count == 0)
        {
            foreach (NetworkOutboundItem item in NetworkOutboundOnNetAssetMappingSupport.BuildItemSnapshots(
                         existing,
                         existing.MediaEntries?.ToList()))
            {
                existing.Items.Add(item);
            }

            await _repository.SaveChangesAsync();
        }

        foreach (NetworkOutboundItem item in existing.Items.OrderBy(row => row.SortOrder).ThenBy(row => row.Id))
        {
            if (item.OnNetAssetId is > 0)
            {
                NetworkOnNetAsset? linked = await _repository.GetOnNetAssetByIdAsync(item.OnNetAssetId.Value, tracking: true);
                if (linked != null)
                {
                    linked.LifecycleStatus = NetworkTransferDomainValues.LifecycleOutbounded;
                    linked.UpdatedAt = now;
                    continue;
                }
            }

            string assetNo = await GenerateNextOnNetAssetNoAsync();
            NetworkOnNetAsset asset = NetworkOutboundOnNetAssetMappingSupport.CreateOutboundedAsset(
                existing,
                item,
                assetNo,
                operatorName,
                now);
            _repository.AddOnNetAsset(asset);
            await _repository.SaveChangesAsync();
            item.OnNetAssetId = asset.Id;
            asset.OriginOutboundItemId = item.Id;
        }
    }

    private static List<NetworkOutboundItem> NormalizeOutboundItems(
        NetworkOutboundRecord draft,
        IReadOnlyList<NetworkOutboundItem> items)
    {
        if (items == null || items.Count == 0)
        {
            throw new InvalidOperationException("请至少录入一条出网明细。");
        }

        string sharedPath = items
            .Select(item => item.ServerPath?.Trim())
            .FirstOrDefault(path => !string.IsNullOrWhiteSpace(path))
            ?? string.Empty;

        DateTime now = DateTime.Now;
        int sort = 1;
        var result = new List<NetworkOutboundItem>();
        foreach (var item in items)
        {
            string assetKind = item.AssetKind?.Trim() ?? string.Empty;
            string dataSizeText = item.DataSizeText?.Trim() ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(dataSizeText)
                && NetworkInboundItemDisplaySupport.TryParseDataSizeText(dataSizeText, out decimal parsed, out string unit))
            {
                dataSizeText = NetworkInboundItemDisplaySupport.ComposeDataSizeText(parsed, unit);
            }

            result.Add(new NetworkOutboundItem
            {
                SortOrder = sort++,
                OnNetAssetId = item.OnNetAssetId is > 0 ? item.OnNetAssetId : null,
                AssetNo = item.AssetNo?.Trim() ?? string.Empty,
                AssetKind = assetKind,
                AssetName = item.AssetName?.Trim() ?? string.Empty,
                ItemName = item.ItemName?.Trim() ?? string.Empty,
                ServerPath = !string.IsNullOrWhiteSpace(sharedPath)
                    ? sharedPath
                    : item.ServerPath?.Trim() ?? string.Empty,
                ConfidentialLevel = item.ConfidentialLevel?.Trim() ?? string.Empty,
                DataSizeText = dataSizeText,
                ProjectName = draft.ProjectName?.Trim() ?? string.Empty,
                Year = draft.Year?.Trim() ?? string.Empty,
                CreatedAt = now
            });
        }

        return result;
    }

    private static IEnumerable<int> GetLinkedOnNetAssetIds(IEnumerable<NetworkOutboundItem> items) =>
        items.Where(item => item.OnNetAssetId is > 0).Select(item => item.OnNetAssetId!.Value);

    private async Task<List<NetworkOnNetDisposalItem>> BuildDisposalItemsAsync(
        IReadOnlyList<NetworkOnNetDisposalItem> items,
        int? currentDisposalRecordId)
    {
        if (items == null || items.Count == 0)
        {
            throw new InvalidOperationException("请至少选择一条在网对象。");
        }

        var selectable = await _repository.GetSelectableDisposalAssetsAsync(currentDisposalRecordId);
        var selectableMap = selectable.ToDictionary(item => item.Id);
        DateTime now = DateTime.Now;
        int sort = 1;
        var result = new List<NetworkOnNetDisposalItem>();
        foreach (var item in items)
        {
            if (!selectableMap.TryGetValue(item.OnNetAssetId, out var asset))
            {
                throw new InvalidOperationException($"在网对象不可处置：Id={item.OnNetAssetId}。");
            }

            string reason = item.DisposalReason?.Trim() ?? string.Empty;
            string method = item.DispositionMethod?.Trim() ?? string.Empty;
            if (!NetworkTransferDomainValues.DisposalReasonOptions.Contains(reason, StringComparer.Ordinal))
            {
                throw new InvalidOperationException("请选择有效的处置原因。");
            }

            if (!NetworkTransferDomainValues.DisposalMethodOptions.Contains(method, StringComparer.Ordinal))
            {
                throw new InvalidOperationException("请选择有效的处置方式。");
            }

            result.Add(new NetworkOnNetDisposalItem
            {
                SortOrder = sort++,
                OnNetAssetId = asset.Id,
                AssetNo = asset.AssetNo,
                AssetKind = asset.AssetKind,
                AssetName = asset.AssetName,
                ServerPath = asset.ServerPath,
                BeforeLifecycleStatus = NetworkTransferDomainValues.NormalizeLifecycleStatus(asset.LifecycleStatus),
                DisposalReason = reason,
                DispositionMethod = method,
                CreatedAt = now
            });
        }

        return result;
    }

    private async Task LockOutboundAssetsAsync(NetworkOutboundRecord record, string lockedStatus)
    {
        var assetIds = GetLinkedOnNetAssetIds(record.Items).ToList();
        if (assetIds.Count == 0)
        {
            return;
        }

        var assets = await _repository.GetOnNetAssetsByIdsAsync(assetIds, tracking: true);
        DateTime now = DateTime.Now;
        foreach (var asset in assets)
        {
            if (!NetworkTransferDomainValues.CanOutbound(asset.OriginKind, asset.LifecycleStatus))
            {
                throw new InvalidOperationException($"对象「{asset.AssetNo}」当前不可出网。");
            }

            asset.LifecycleStatus = lockedStatus;
            asset.UpdatedAt = now;
        }
    }

    private async Task LockDisposalAssetsAsync(NetworkOnNetDisposalRecord record)
    {
        var assets = await _repository.GetOnNetAssetsByIdsAsync(
            record.Items.Select(item => item.OnNetAssetId).ToList(),
            tracking: true);
        DateTime now = DateTime.Now;
        foreach (var asset in assets)
        {
            if (!NetworkTransferDomainValues.CanDispose(asset.LifecycleStatus))
            {
                throw new InvalidOperationException($"对象「{asset.AssetNo}」当前不可处置。");
            }

            asset.LifecycleStatus = NetworkTransferDomainValues.LifecycleDisposalLocked;
            asset.UpdatedAt = now;
        }
    }

    /// <summary>
    /// 撤回已提交处置单时，按明细处置前状态还原（「曾出网」不回写成「在网」）。
    /// </summary>
    private async Task UnlockDisposalAssetsAsync(NetworkOnNetDisposalRecord record)
    {
        var assets = await _repository.GetOnNetAssetsByIdsAsync(
            record.Items.Select(item => item.OnNetAssetId).ToList(),
            tracking: true);
        Dictionary<int, string> beforeByAssetId = record.Items
            .GroupBy(item => item.OnNetAssetId)
            .ToDictionary(
                group => group.Key,
                group => NetworkTransferDomainValues.NormalizeLifecycleStatus(group.First().BeforeLifecycleStatus));
        DateTime now = DateTime.Now;
        foreach (var asset in assets)
        {
            if (!string.Equals(
                    asset.LifecycleStatus,
                    NetworkTransferDomainValues.LifecycleDisposalLocked,
                    StringComparison.Ordinal))
            {
                continue;
            }

            string restore = beforeByAssetId.TryGetValue(asset.Id, out string? before)
                             && NetworkTransferDomainValues.IsOnNetLifecycle(before)
                ? before
                : NetworkTransferDomainValues.LifecycleOnNet;
            asset.LifecycleStatus = restore;
            asset.UpdatedAt = now;
        }
    }

    private async Task<YearlyArchiveRegisterRecord> CompleteArchiveRegisterFromOutboundAsync(
        NetworkOutboundRecord outbound,
        DateTime now)
    {
        YearlyArchiveRegisterRecord? register =
            await _repository.GetRegisterBySourceOutboundRecordIdAsync(outbound.Id, tracking: true);
        if (register == null)
        {
            register = CreateArchiveRegisterFromOutbound(outbound, now);
            register.FormNo = await _businessRuleService.GenerateBusinessNoAsync(BusinessNoCategory.AssetInboundApply);
            register.MarkAsCompleted();
            _repository.AddRegisterRecord(register);
            await _repository.SaveChangesAsync();
            return register;
        }

        ApplyArchiveRegisterHeaderFromOutbound(register, outbound, now);
        if (register.MediaEntries.Count == 0)
        {
            foreach (YearlyArchiveRegisterMedia media in NetworkOutboundOnNetAssetMappingSupport.CloneMediaForArchiveRegister(
                         outbound.MediaEntries,
                         outbound.OutboundNo,
                         outbound.MaterialName))
            {
                register.MediaEntries.Add(media);
            }
        }
        else
        {
            NetworkOutboundRegisterMediaRulesSupport.NormalizeArchiveFilingCarrier(register.MediaEntries);
            EnsureLegacySingleMaterial(register);
        }

        ArchiveRegisterMaterialSummarySupport.Apply(register);

        if (register.Status != YearlyArchiveRegisterRecord.Completed)
        {
            register.MarkAsCompleted();
        }

        await _repository.SaveChangesAsync();
        return register;
    }

    private YearlyArchiveRegisterRecord CreateArchiveRegisterFromOutbound(
        NetworkOutboundRecord outbound,
        DateTime now)
    {
        var register = new YearlyArchiveRegisterRecord
        {
            FormNo = string.Empty,
            Status = YearlyArchiveRegisterRecord.Draft,
            CreatedDate = now,
            SourceNetworkOutboundRecordId = outbound.Id,
            SourceNetworkOutboundNo = outbound.OutboundNo,
            BusinessChainId = outbound.BusinessChainId
        };
        ApplyArchiveRegisterHeaderFromOutbound(register, outbound, now);
        foreach (YearlyArchiveRegisterMedia media in NetworkOutboundOnNetAssetMappingSupport.CloneMediaForArchiveRegister(
                     outbound.MediaEntries,
                     outbound.OutboundNo,
                     outbound.MaterialName))
        {
            register.MediaEntries.Add(media);
        }

        if (register.MediaEntries.Count == 0)
        {
            register.MediaEntries.Add(new YearlyArchiveRegisterMedia
            {
                MediaKind = ArchiveRegisterDomainValues.MediaKindElectronic,
                MediaType = ArchiveRegisterDomainValues.ElectronicMediaTypeOpticalDisc,
                MediaCount = 1,
                Disposition = ArchiveRegisterDomainValues.ElectronicDispositionNone
            });
        }

        EnsureLegacySingleMaterial(register);
        ArchiveRegisterMaterialSummarySupport.Apply(register);
        return register;
    }

    private void ApplyArchiveRegisterHeaderFromOutbound(
        YearlyArchiveRegisterRecord register,
        NetworkOutboundRecord outbound,
        DateTime now)
    {
        string materialName = string.IsNullOrWhiteSpace(outbound.MaterialName)
            ? outbound.Items
                .OrderBy(item => item.SortOrder)
                .Select(item => item.AssetName)
                .FirstOrDefault(name => !string.IsNullOrWhiteSpace(name))
                ?? $"出网转入-{outbound.OutboundNo}"
            : outbound.MaterialName.Trim();

        register.ProjectId = ResolveProjectId(outbound.Year, outbound.ProjectName);
        register.ProjectName = string.IsNullOrWhiteSpace(outbound.ProjectName) ? null : outbound.ProjectName.Trim();
        register.MaterialName = materialName.Trim();
        register.ArchivePurpose = outbound.ArchivePurpose?.Trim() ?? string.Empty;
        register.ProofMaterialNote = NormalizeOutboundProofMaterialNote(outbound.ProofMaterialNote);
        register.ApplicantName = outbound.ApplicantName?.Trim() ?? string.Empty;
        register.ApplicantDept = outbound.ApplicantDept?.Trim() ?? string.Empty;
        register.ApplicantDate = outbound.ApplyTime == default ? now : outbound.ApplyTime;
        register.OtherRequests = string.IsNullOrWhiteSpace(outbound.OtherRequests)
            ? $"由出网单 {outbound.OutboundNo} 办结转入待立档；归档载体已在出网申请中确定。"
            : outbound.OtherRequests.Trim();
        register.SourceNetworkOutboundRecordId = outbound.Id;
        register.SourceNetworkOutboundNo = outbound.OutboundNo;
        register.BusinessChainId = outbound.BusinessChainId;
        register.ProductionHead = outbound.ProductionHead?.Trim() ?? string.Empty;
        register.ProductionHeadDate = outbound.ProductionHeadDate;
        register.ArchiveRoomHead = outbound.ArchiveRoomHead?.Trim() ?? string.Empty;
        register.ArchiveRoomHeadDate = outbound.ArchiveRoomHeadDate;
        register.ArchiveDeputyPresident = outbound.ArchiveDeputyPresident?.Trim() ?? string.Empty;
        register.ArchiveDeputyPresidentDate = outbound.ArchiveDeputyPresidentDate;
        register.Deliverer = outbound.Deliverer?.Trim() ?? string.Empty;
        register.DeliverDate = outbound.DeliverDate;
        register.Administrator = outbound.Administrator?.Trim() ?? string.Empty;
        register.AdminDate = outbound.AdminDate;
        register.DeptHead = outbound.DeptHead?.Trim() ?? string.Empty;
        register.DeptHeadDate = outbound.DeptHeadDate;

        ApplyArchiveRegisterItemSourceFromOutbound(register, outbound);
    }

    /// <summary>
    /// 出网转入建档：资料来源与提供单位按子项回填（子项为空时以出网单默认值填充）。
    /// </summary>
    private static void ApplyArchiveRegisterItemSourceFromOutbound(
        YearlyArchiveRegisterRecord register,
        NetworkOutboundRecord outbound)
    {
        string defaultSourceType = ArchiveRegisterDomainValues.SourceTypeInternal;
        string defaultProvideUnit = outbound.ApplicantDept?.Trim() ?? string.Empty;

        foreach (var media in register.MediaEntries)
        {
            foreach (var item in media.Items)
            {
                if (string.IsNullOrWhiteSpace(item.SourceType))
                {
                    item.SourceType = defaultSourceType;
                }

                if (string.IsNullOrWhiteSpace(item.ProvideUnit))
                {
                    item.ProvideUnit = defaultProvideUnit;
                }
            }
        }
    }

    private int? ResolveProjectId(string? year, string? projectName)
    {
        string normalizedName = projectName?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(normalizedName))
        {
            return null;
        }

        string normalizedYear = year?.Trim() ?? string.Empty;
        return _projectService.GetAllProjects().FirstOrDefault(item =>
            string.Equals(item.ProjectName?.Trim(), normalizedName, StringComparison.Ordinal)
            && (string.IsNullOrWhiteSpace(normalizedYear)
                || string.Equals(item.ImplementYear?.Trim(), normalizedYear, StringComparison.Ordinal)))
            ?.Id;
    }

    private static string ResolveOutboundArchivePurpose(NetworkOutboundRecord draft)
    {
        if (!NetworkTransferDomainValues.IsArchiveFilingDestination(draft.DestinationKind))
        {
            return string.Empty;
        }

        return draft.ArchivePurpose?.Trim() ?? string.Empty;
    }

    private async Task AddInboundArchiveCopyTransactionsAsync(
        NetworkInboundRecord record,
        string operatorName,
        DateTime operatedAt)
    {
        if (!NetworkTransferDomainValues.IsArchivedElectronicSearchSource(record.SourceKind))
        {
            return;
        }

        List<NetworkInboundItem> linkedItems = record.Items
            .Where(item => item.SourceFilingFactId is > 0)
            .OrderBy(item => item.SortOrder)
            .ThenBy(item => item.Id)
            .ToList();
        Dictionary<int, YearlyArchiveFilingFact> facts = await _repository.GetFilingFactsByIdsAsync(
            linkedItems.Select(item => item.SourceFilingFactId!.Value).Distinct().ToList());

        List<int> missingFactIds = linkedItems
            .Select(item => item.SourceFilingFactId!.Value)
            .Distinct()
            .Where(id => !facts.ContainsKey(id))
            .ToList();
        if (missingFactIds.Count > 0)
        {
            throw new InvalidOperationException(
                $"有 {missingFactIds.Count} 条来源立档事实已不存在，无法办结立档转入网。");
        }

        foreach (YearlyArchiveFilingFact fact in facts.Values)
        {
            if (!string.Equals(fact.LifecycleStatus, FilingFactLifecycleStatus.InArchive, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"立档资料「{fact.MaterialName}/{fact.ItemName}」当前状态为"
                    + $"“{MaterialTransactionDomainValues.MapLifecycleStatusDisplay(fact.LifecycleStatus)}”，不可办结立档转入网。");
            }
        }

        List<YearlyArchiveMaterialTransaction> candidates = linkedItems
            .Where(item => facts.ContainsKey(item.SourceFilingFactId!.Value))
            .Select(item => ArchiveMaterialTransactionSupport.BuildNetworkInboundCopyTransaction(
                record,
                item,
                facts[item.SourceFilingFactId!.Value],
                operatorName,
                operatedAt))
            .ToList();
        HashSet<string> existingKeys = await _repository.GetExistingMaterialTransactionDedupKeysAsync(
            candidates.Select(item => item.DedupKey));
        _repository.AddMaterialTransactions(
            candidates.Where(item => !existingKeys.Contains(item.DedupKey)));
    }

    private async Task EnsureArchivedInboundFactsAvailableAsync(NetworkInboundRecord record)
    {
        if (!NetworkTransferDomainValues.IsArchivedElectronicSearchSource(record.SourceKind))
        {
            return;
        }

        List<int> filingFactIds = record.Items
            .Where(item => item.SourceFilingFactId is > 0)
            .Select(item => item.SourceFilingFactId!.Value)
            .Distinct()
            .ToList();
        Dictionary<int, YearlyArchiveFilingFact> facts =
            await _repository.GetFilingFactsByIdsAsync(filingFactIds);
        var unavailable = new List<string>();
        foreach (NetworkInboundItem item in record.Items.OrderBy(row => row.SortOrder))
        {
            if (!item.SourceFilingFactId.HasValue
                || !facts.TryGetValue(item.SourceFilingFactId.Value, out YearlyArchiveFilingFact? fact))
            {
                unavailable.Add($"{item.AssetName}（立档事实不存在）");
                continue;
            }

            if (!string.Equals(fact.LifecycleStatus, FilingFactLifecycleStatus.InArchive, StringComparison.Ordinal))
            {
                unavailable.Add(
                    $"{fact.MaterialName}/{fact.ItemName}（"
                    + $"{MaterialTransactionDomainValues.MapLifecycleStatusDisplay(fact.LifecycleStatus)}）");
            }
        }

        if (unavailable.Count > 0)
        {
            throw new InvalidOperationException(
                "以下立档资料当前不可立档转入网（复制入网）：" + Environment.NewLine
                + string.Join(Environment.NewLine, unavailable.Select(item => $"• {item}")));
        }
    }

    private static decimal ConvertDataSizeTextToMb(string? dataSizeText)
    {
        if (!NetworkInboundItemDisplaySupport.TryParseDataSizeText(dataSizeText, out decimal value, out string unit))
        {
            return 0m;
        }

        return unit switch
        {
            "GB" => value * 1024m,
            "TB" => value * 1024m * 1024m,
            _ => value
        };
    }

    private static void EnsureFilingFactsAvailableForInbound(
        IEnumerable<YearlyArchiveSearchResultSetItem> poolItems,
        IReadOnlyDictionary<int, YearlyArchiveFilingFact> filingFacts)
    {
        var unavailable = new List<string>();
        foreach (YearlyArchiveSearchResultSetItem poolItem in poolItems)
        {
            if (!filingFacts.TryGetValue(poolItem.FilingFactId, out YearlyArchiveFilingFact? fact))
            {
                unavailable.Add($"{poolItem.MaterialName}/{poolItem.ItemName}（立档事实不存在）");
                continue;
            }

            if (!string.Equals(fact.LifecycleStatus, FilingFactLifecycleStatus.InArchive, StringComparison.Ordinal))
            {
                unavailable.Add(
                    $"{fact.MaterialName}/{fact.ItemName}（当前状态："
                    + $"{MaterialTransactionDomainValues.MapLifecycleStatusDisplay(fact.LifecycleStatus)}）");
            }
        }

        if (unavailable.Count > 0)
        {
            throw new InvalidOperationException(
                "以下立档资料当前不可立档转入网（复制入网）：" + Environment.NewLine
                + string.Join(Environment.NewLine, unavailable.Select(item => $"• {item}")));
        }
    }

    private async Task EnsureSignedAttachmentAsync(string businessType, string businessNo)
    {
        var attachments = await _repository.GetAttachmentsAsync(businessType, businessNo);
        bool hasSigned = attachments.Any(item =>
            string.Equals(
                item.FileCategory?.Trim(),
                NetworkTransferDomainValues.AttachmentCategorySignedForm,
                StringComparison.Ordinal));
        if (!hasSigned)
        {
            throw new InvalidOperationException("请先上传签批单后再办结。");
        }
    }

    /// <summary>
    /// 尚未分组的介质补一份资料名称。已有分组时保持原样。
    /// </summary>
    private static void EnsureLegacySingleMaterial(YearlyArchiveRegisterRecord register)
    {
        foreach (YearlyArchiveRegisterMedia media in register.MediaEntries)
        {
            if (media.Materials is { Count: > 0 })
            {
                continue;
            }

            ArchiveRegisterMaterialSummarySupport.EnsureSingleMaterial(media, register.MaterialName);
        }
    }

    private static string ResolveInboundHeaderMaterialName(
        NetworkInboundRecord draft,
        IReadOnlyList<NetworkInboundItem> items)
    {
        if (NetworkTransferDomainValues.IsExternalOfflineSource(draft.SourceKind))
        {
            return ArchiveRegisterMaterialSummarySupport.Build(draft.MediaEntries);
        }

        return NetworkRegisterMaterialGroupSupport.JoinDistinctNames(items.Select(item => item.MaterialName));
    }

    private static void ValidateInboundHeader(NetworkInboundRecord record)
    {
        if (string.IsNullOrWhiteSpace(record.SourceKind))
        {
            throw new InvalidOperationException("请选择数据源类别。");
        }

        if (string.IsNullOrWhiteSpace(record.Reason))
        {
            throw new InvalidOperationException("请填写申请说明。");
        }

        record.ProofMaterialNote = NormalizeInboundProofMaterialNote(record.ProofMaterialNote);
        record.ProvideUnit = NetworkTransferDomainValues.ResolveInboundProvideUnit(record.SourceKind, record.ProvideUnit);

        if (NetworkTransferDomainValues.IsArchivedElectronicSearchSource(record.SourceKind)
            && (!record.SourceResultSetId.HasValue || record.SourceResultSetId.Value <= 0))
        {
            throw new InvalidOperationException("存档资料入网必须挂接电子资料检索结果集。");
        }
    }

    private static void ValidateOutboundHeader(NetworkOutboundRecord record)
    {
        if (!NetworkTransferDomainValues.IsAllowedOutboundDestinationKind(record.DestinationKind))
        {
            throw new InvalidOperationException("请选择有效的出网目的地。");
        }

        if (string.IsNullOrWhiteSpace(record.MaterialName))
        {
            throw new InvalidOperationException("请填写资料名称。");
        }

        if (string.IsNullOrWhiteSpace(record.Reason))
        {
            throw new InvalidOperationException("请填写申请说明。");
        }

        if (NetworkTransferDomainValues.IsArchiveFilingDestination(record.DestinationKind)
            && string.IsNullOrWhiteSpace(record.ArchivePurpose))
        {
            throw new InvalidOperationException("目的地为资料室存档时，请选择库管模式。");
        }

        if (NetworkTransferDomainValues.IsExternalOfflineDestination(record.DestinationKind)
            && string.IsNullOrWhiteSpace(
                NetworkTransferDomainValues.ResolveOutboundDestinationUnit(
                    record.DestinationKind,
                    record.DestinationUnit)))
        {
            throw new InvalidOperationException(
                NetworkTransferDomainValues.IsOutboundExternalDestination(record.DestinationKind)
                    ? "请填写接收部门（单位）。"
                    : "请选择接收部门（单位）。");
        }

        record.DestinationUnit = NetworkTransferDomainValues.ResolveOutboundDestinationUnit(
            record.DestinationKind,
            record.DestinationUnit);
        record.ProofMaterialNote = NormalizeOutboundProofMaterialNote(record.ProofMaterialNote);
    }

    private static void EnsureInboundPathsReady(NetworkInboundRecord record)
    {
        if (NetworkTransferDomainValues.IsExternalOfflineSource(record.SourceKind))
        {
            if (string.IsNullOrWhiteSpace(record.TargetServerPath))
            {
                throw new InvalidOperationException("入网单缺少目标服务器路径。");
            }

            return;
        }

        foreach (var item in record.Items)
        {
            if (string.IsNullOrWhiteSpace(item.TargetServerPath))
            {
                throw new InvalidOperationException($"明细「{item.AssetName}」缺少目标服务器路径。");
            }
        }
    }

    private static string ResolveInboundTargetServerPath(
        NetworkInboundRecord draft,
        IReadOnlyList<NetworkInboundItem> builtItems)
    {
        string draftPath = draft.TargetServerPath?.Trim() ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(draftPath))
        {
            return draftPath;
        }

        return builtItems
            .Select(item => item.TargetServerPath?.Trim() ?? string.Empty)
            .FirstOrDefault(path => !string.IsNullOrWhiteSpace(path))
            ?? string.Empty;
    }

    private async Task CompleteExternalInboundOnNetAssetsAsync(
        NetworkInboundRecord inbound,
        string operatorName,
        DateTime now)
    {
        List<YearlyArchiveRegisterMediaItem> mediaItems = NetworkInboundOnNetAssetMappingSupport
            .EnumerateElectronicMediaItems(inbound.MediaEntries)
            .ToList();
        if (mediaItems.Count == 0)
        {
            return;
        }

        // 档外入网平时只挂登记介质、不写明细；办结时补写明细快照，供台账列表按 OriginInboundItemId 补全展示字段。
        if (inbound.Items.Count == 0)
        {
            foreach (NetworkInboundItem snapshot in NetworkInboundOnNetAssetMappingSupport.BuildItemSnapshots(
                         inbound,
                         inbound.MediaEntries))
            {
                inbound.Items.Add(snapshot);
            }

            await _repository.SaveChangesAsync();
        }

        List<NetworkInboundItem> itemSnapshots = inbound.Items
            .OrderBy(item => item.SortOrder)
            .ThenBy(item => item.Id)
            .ToList();
        for (int index = 0; index < mediaItems.Count; index++)
        {
            YearlyArchiveRegisterMediaItem mediaItem = mediaItems[index];
            NetworkInboundItem? itemSnapshot = index < itemSnapshots.Count ? itemSnapshots[index] : null;
            if (itemSnapshot?.OnNetAssetId is > 0)
            {
                continue;
            }

            string assetNo = await GenerateNextOnNetAssetNoAsync();
            NetworkOnNetAsset asset = NetworkInboundOnNetAssetMappingSupport.CreateOnNetAsset(
                inbound,
                mediaItem,
                assetNo,
                operatorName,
                now,
                itemSnapshot?.Id);
            _repository.AddOnNetAsset(asset);
            await _repository.SaveChangesAsync();
            if (itemSnapshot != null)
            {
                itemSnapshot.OnNetAssetId = asset.Id;
                asset.OriginInboundItemId = itemSnapshot.Id;
            }
        }

        await _repository.SaveChangesAsync();
    }

    private static void EnsureInboundReturnHardDiskSlotsReady(NetworkInboundRecord record)
    {
        var errors = new List<string>();
        NetworkInboundReturnHardDiskSupport.ValidateForComplete(record, errors);
        if (errors.Count > 0)
        {
            throw new InvalidOperationException(string.Join(Environment.NewLine, errors));
        }
    }

    private void ApplyInboundReturnHardDiskItems(
        NetworkInboundRecord record,
        bool returnWithInbound,
        IEnumerable<NetworkInboundReturnHardDiskItem>? returnItems)
    {
        if (!NetworkTransferDomainValues.IsExternalOfflineSource(record.SourceKind))
        {
            record.ReturnBorrowedHardDiskWithInbound = false;
            if (record.ReturnHardDiskItems.Count > 0)
            {
                _repository.RemoveInboundReturnHardDiskItems(record.ReturnHardDiskItems.ToList());
                record.ReturnHardDiskItems.Clear();
            }

            return;
        }

        record.ReturnBorrowedHardDiskWithInbound = returnWithInbound;
        if (record.ReturnHardDiskItems.Count > 0)
        {
            _repository.RemoveInboundReturnHardDiskItems(record.ReturnHardDiskItems.ToList());
            record.ReturnHardDiskItems.Clear();
        }

        var normalizedReturnItems = returnItems?.ToList() ?? [];
        if (!returnWithInbound || normalizedReturnItems.Count == 0)
        {
            return;
        }

        foreach (NetworkInboundReturnHardDiskItem item in normalizedReturnItems.OrderBy(row => row.SortOrder))
        {
            record.ReturnHardDiskItems.Add(new NetworkInboundReturnHardDiskItem
            {
                SortOrder = item.SortOrder,
                MediumId = item.MediumId,
                DiskCode = item.DiskCode?.Trim() ?? string.Empty,
                SourceApplicationId = item.SourceApplicationId,
                SourceOutboundRecordId = item.SourceOutboundRecordId,
                SourceNetworkOutboundRecordId = item.SourceNetworkOutboundRecordId,
                TargetBlankSlotLocation = item.TargetBlankSlotLocation?.Trim() ?? string.Empty,
                CreatedAt = item.CreatedAt == default ? DateTime.Now : item.CreatedAt
            });
        }
    }

    private async Task<string> GenerateNextOnNetAssetNoAsync()
    {
        string prefix = $"网-台-{DateTime.Now.Year}-";
        string? last = await _repository.GetLastOnNetAssetNoByPrefixAsync(prefix);
        int next = 1;
        if (!string.IsNullOrWhiteSpace(last) && last.Length > prefix.Length
            && int.TryParse(last[prefix.Length..], out int parsed)
            && parsed > 0)
        {
            next = parsed + 1;
        }

        return $"{prefix}{next.ToString("D4")}";
    }

    private static string BuildDistinctSummary(IEnumerable<string?> values)
    {
        var distinct = values
            .Select(item => item?.Trim() ?? string.Empty)
            .Where(item => !string.IsNullOrWhiteSpace(item))
            .Distinct(StringComparer.Ordinal)
            .ToList();
        return distinct.Count == 0 ? string.Empty : string.Join("、", distinct);
    }

    private async Task<ApprovalChainResolution> ResolveInboundApprovalChainAsync(NetworkInboundRecord record)
    {
        IReadOnlyDictionary<int, FiledArchiveSearchHit>? archivedHits = null;
        IReadOnlyList<int> factIds = NetworkTransferApprovalAssetKindSupport.CollectArchivedInboundFilingFactIds(record);
        if (factIds.Count > 0)
        {
            archivedHits = await _archiveFilingSearchService.GetSearchHitsByFilingFactIdsAsync(factIds);
        }

        return await _approvalWorkflowService.ResolveAsync(
            new ApprovalChainResolveRequest
            {
                BusinessType = ApprovalWorkflowBusinessTypes.NetworkInbound,
                ApplicantDept = record.ApplicantDept,
                FieldValues = ApprovalChainApplySupport.BuildNetworkInboundFieldValues(record, archivedHits)
            },
            _userService.GetAllUsers());
    }

    private Task<ApprovalChainResolution> ResolveOutboundApprovalChainAsync(NetworkOutboundRecord record) =>
        _approvalWorkflowService.ResolveAsync(
            new ApprovalChainResolveRequest
            {
                BusinessType = ApprovalWorkflowBusinessTypes.NetworkOutbound,
                ApplicantDept = record.ApplicantDept,
                FieldValues = ApprovalChainApplySupport.BuildNetworkOutboundFieldValues(record)
            },
            _userService.GetAllUsers());

    private static void EnsureEnabledNetworkSigners(
        ApprovalChainResolution chain,
        Func<string, string?> readCurrentName)
    {
        var missing = ApprovalChainApplySupport.CollectMissingSignerErrors(chain, readCurrentName);
        if (missing.Count > 0)
        {
            throw new InvalidOperationException(string.Join(Environment.NewLine, missing));
        }
    }

    private static void ClearDisabledInboundSigners(NetworkInboundRecord record, ApprovalChainResolution chain)
    {
        if (!chain.DeptHead.IsEnabled)
        {
            record.DeptHead = string.Empty;
            record.DeptHeadDate = null;
        }

        if (!chain.ProductionHead.IsEnabled)
        {
            record.ProductionHead = string.Empty;
            record.ProductionHeadDate = null;
        }

        if (!chain.ArchiveRoomHead.IsEnabled)
        {
            record.ArchiveRoomHead = string.Empty;
            record.ArchiveRoomHeadDate = null;
        }

        if (!chain.ArchiveDeputyPresident.IsEnabled)
        {
            record.ArchiveDeputyPresident = string.Empty;
            record.ArchiveDeputyPresidentDate = null;
        }

        if (!chain.ProductionVicePresident.IsEnabled)
        {
            record.ProductionVicePresident = string.Empty;
            record.ProductionVicePresidentDate = null;
        }
    }

    private static void ClearDisabledOutboundSigners(NetworkOutboundRecord record, ApprovalChainResolution chain)
    {
        if (!chain.DeptHead.IsEnabled)
        {
            record.DeptHead = string.Empty;
            record.DeptHeadDate = null;
        }

        if (!chain.ProductionHead.IsEnabled)
        {
            record.ProductionHead = string.Empty;
            record.ProductionHeadDate = null;
        }

        if (!chain.ArchiveRoomHead.IsEnabled)
        {
            record.ArchiveRoomHead = string.Empty;
            record.ArchiveRoomHeadDate = null;
        }

        if (!chain.ArchiveDeputyPresident.IsEnabled)
        {
            record.ArchiveDeputyPresident = string.Empty;
            record.ArchiveDeputyPresidentDate = null;
        }

        if (!chain.ProductionVicePresident.IsEnabled)
        {
            record.ProductionVicePresident = string.Empty;
            record.ProductionVicePresidentDate = null;
        }
    }

    private static void EnsureApplicant(User? user)
    {
        if (!ArchiveRegisterBusinessRules.CanSubmitApplication(user))
        {
            throw new InvalidOperationException("仅部门资料员可办理入网/出网申请。");
        }
    }

    private static void EnsureArchiveAdmin(User? user)
    {
        if (!ArchiveRegisterBusinessRules.IsArchiveAdminUser(user))
        {
            throw new InvalidOperationException("仅资料管理员可办理审批/交接/办结。");
        }
    }

    private static void EnsureApplicantOwner(int applicantUserId, User currentUser)
    {
        // 申请侧写操作已由 EnsureApplicant 限定为部门资料员；此处仅校验本人单据。
        if (applicantUserId != currentUser.Id)
        {
            throw new InvalidOperationException("仅申请人本人可操作本单。");
        }
    }

    private static string ResolveUserDisplayName(User user) =>
        string.IsNullOrWhiteSpace(user.RealName) ? user.LoginName?.Trim() ?? string.Empty : user.RealName.Trim();

    /// <summary>审核审批人只保留人名，去掉误带的「签字」前缀。</summary>
    private static string NormalizeReviewSignerName(string? name)
    {
        string normalized = name?.Trim() ?? string.Empty;
        if (normalized.StartsWith("签字", StringComparison.Ordinal))
            normalized = normalized[2..].Trim();
        return normalized;
    }

    private static string NormalizeInboundProofMaterialNote(string? proofMaterialNote) =>
        ArchiveRegisterDomainValues.NormalizeProofMaterialNote(proofMaterialNote);

    private static string NormalizeOutboundProofMaterialNote(string? proofMaterialNote) =>
        ArchiveRegisterDomainValues.NormalizeProofMaterialNote(proofMaterialNote);
}
