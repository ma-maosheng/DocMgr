using DocMgr.Models.NetworkTransfer;
using DocMgr.Models.SystemSettings;
using DocMgr.Models.YearlyArchive;
using DocMgr.Services.NetworkTransfer;
using DocMgr.Services.SystemSettings;

namespace DocMgr.Tests;

public sealed class NetworkDocumentSoftwareApprovalTests
{
    [Fact]
    public void 文档类软件类对应文档资料与两类软件()
    {
        Assert.True(NetworkTransferDomainValues.IsDocumentOrSoftwareAssetKind("文档资料"));
        Assert.True(NetworkTransferDomainValues.IsDocumentOrSoftwareAssetKind("作业软件"));
        Assert.True(NetworkTransferDomainValues.IsDocumentOrSoftwareAssetKind("安全软件"));
        Assert.False(NetworkTransferDomainValues.IsDocumentOrSoftwareAssetKind("作业数据"));
        Assert.True(NetworkTransferDomainValues.AreAllDocumentOrSoftwareAssetKinds(["文档资料", "作业软件"]));
        Assert.False(NetworkTransferDomainValues.AreAllDocumentOrSoftwareAssetKinds(["文档资料", "作业数据"]));
        Assert.False(NetworkTransferDomainValues.AreAllDocumentOrSoftwareAssetKinds([]));
    }

    [Fact]
    public void 入网文档软件无论来源均命中仅部门审核规则()
    {
        var inboundRule = FindRule(
            ApprovalWorkflowBusinessTypes.NetworkInbound,
            "文档类、软件类");
        var record = new NetworkInboundRecord
        {
            SourceKind = NetworkTransferDomainValues.SourceKindArchivedElectronicSearch,
            Items =
            [
                new NetworkInboundItem { AssetKind = NetworkTransferDomainValues.AssetKindDocument }
            ]
        };

        var values = ApprovalChainApplySupport.BuildNetworkInboundFieldValues(record);
        Assert.Equal(ApprovalWorkflowDomainValues.Yes, values[ApprovalWorkflowDomainValues.FieldAllDocumentOrSoftware]);
        Assert.True(ApprovalWorkflowMatchingSupport.IsRuleMatch(inboundRule, values));

        record.SourceKind = NetworkTransferDomainValues.SourceKindExternalOfflineExternal;
        record.MediaEntries =
        [
            CreateElectronicMedia(ArchiveRegisterDomainValues.ElectronicMaterialCategorySoftware, "作业软件")
        ];
        values = ApprovalChainApplySupport.BuildNetworkInboundFieldValues(record);
        Assert.Equal(ApprovalWorkflowDomainValues.Yes, values[ApprovalWorkflowDomainValues.FieldAllDocumentOrSoftware]);
        Assert.True(ApprovalWorkflowMatchingSupport.IsRuleMatch(inboundRule, values));
    }

    [Fact]
    public void 存档入网按检索命中识别文档类而不沿用明细占位类别()
    {
        var record = new NetworkInboundRecord
        {
            SourceKind = NetworkTransferDomainValues.SourceKindArchivedElectronicSearch,
            Items =
            [
                new NetworkInboundItem
                {
                    AssetKind = NetworkTransferDomainValues.AssetKindJobData,
                    SourceFilingFactId = 11
                }
            ]
        };
        var hits = new Dictionary<int, FiledArchiveSearchHit>
        {
            [11] = new()
            {
                FilingFactId = 11,
                MaterialCategory = ArchiveRegisterDomainValues.ElectronicMaterialCategoryDocument
            }
        };

        var values = ApprovalChainApplySupport.BuildNetworkInboundFieldValues(record, hits);
        Assert.Equal(ApprovalWorkflowDomainValues.Yes, values[ApprovalWorkflowDomainValues.FieldAllDocumentOrSoftware]);
        Assert.Equal(NetworkTransferDomainValues.AssetKindDocument, values[ApprovalWorkflowDomainValues.FieldAssetKind]);
    }

    [Fact]
    public void 出网文档软件非资料室存档仅部门审核_资料室存档仍走原规则()
    {
        var deptOnlyRule = FindRule(
            ApprovalWorkflowBusinessTypes.NetworkOutbound,
            "文档类、软件类（非资料室存档）");
        var archiveRule = FindRule(
            ApprovalWorkflowBusinessTypes.NetworkOutbound,
            "资料室存档");

        var outbound = new NetworkOutboundRecord
        {
            DestinationKind = NetworkTransferDomainValues.DestinationKindOutboundInternal,
            Items =
            [
                new NetworkOutboundItem { AssetKind = NetworkTransferDomainValues.AssetKindSecuritySoftware }
            ]
        };
        var values = ApprovalChainApplySupport.BuildNetworkOutboundFieldValues(outbound);
        Assert.True(ApprovalWorkflowMatchingSupport.IsRuleMatch(deptOnlyRule, values));
        Assert.False(ApprovalWorkflowMatchingSupport.IsRuleMatch(archiveRule, values));

        outbound.DestinationKind = NetworkTransferDomainValues.DestinationKindArchiveFiling;
        values = ApprovalChainApplySupport.BuildNetworkOutboundFieldValues(outbound);
        Assert.False(ApprovalWorkflowMatchingSupport.IsRuleMatch(deptOnlyRule, values));
        Assert.True(ApprovalWorkflowMatchingSupport.IsRuleMatch(archiveRule, values));
    }

    [Fact]
    public void 入网仅部门审核办结不再要求后续签字节点()
    {
        var record = new NetworkInboundRecord
        {
            SourceKind = NetworkTransferDomainValues.SourceKindExternalOfflineInternal,
            MaterialPath = "docs",
            TargetServerPath = "share",
            DeptHead = "部门负责人",
            Deliverer = "移交人",
            Administrator = "资料员"
        };
        var attachments = new List<SystemAttachment>
        {
            new() { FileCategory = NetworkTransferDomainValues.AttachmentCategorySignedForm }
        };
        var chain = new ApprovalChainResolution
        {
            BusinessType = ApprovalWorkflowBusinessTypes.NetworkInbound,
            DeptHead = new ApprovalSignerSlot
            {
                NodeKey = ApprovalWorkflowDomainValues.NodeDeptHead,
                DisplayName = ApprovalWorkflowDomainValues.DisplayDeptHead,
                IsEnabled = true
            }
        };

        IReadOnlyList<string> errors = NetworkInboundApplicationValidationSupport.ValidateForComplete(
            record,
            attachments,
            chain);
        Assert.Empty(errors);
    }

    private static ApprovalWorkflowRule FindRule(string businessType, string ruleName) =>
        ApprovalWorkflowSeedSupport.CreateDefaultRules(DateTime.Now)
            .Single(rule =>
                string.Equals(rule.BusinessType, businessType, StringComparison.Ordinal)
                && string.Equals(rule.RuleName, ruleName, StringComparison.Ordinal));

    private static YearlyArchiveRegisterMedia CreateElectronicMedia(string materialCategory, string subCategory) =>
        new()
        {
            MediaKind = ArchiveRegisterDomainValues.MediaKindElectronic,
            Items =
            [
                new YearlyArchiveRegisterMediaItem
                {
                    ContentDesc = "明细",
                    ElectronicDetail = new YearlyArchiveRegisterElectronicMediaItemDetail
                    {
                        MaterialCategory = materialCategory,
                        SubCategory = subCategory
                    }
                }
            ]
        };
}
