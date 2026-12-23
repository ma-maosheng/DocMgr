using DocMgr.Models.NetworkTransfer;
using DocMgr.Models.YearlyArchive;

namespace DocMgr.Services.NetworkTransfer;

/// <summary>
/// 出入网签批匹配用的资料类别采集：档外入网读登记介质，存档入网可读检索命中。
/// </summary>
internal static class NetworkTransferApprovalAssetKindSupport
{
    /// <summary>采集入网单用于签批匹配的资料类别。</summary>
    internal static IReadOnlyList<string> CollectInboundAssetKinds(
        NetworkInboundRecord record,
        IReadOnlyDictionary<int, FiledArchiveSearchHit>? archivedHits = null)
    {
        ArgumentNullException.ThrowIfNull(record);

        if (NetworkTransferDomainValues.IsExternalOfflineSource(record.SourceKind))
        {
            return NetworkInboundOnNetAssetMappingSupport
                .EnumerateElectronicMediaItems(record.MediaEntries ?? [])
                .Select(item => NetworkInboundOnNetAssetMappingSupport.ResolveAssetKind(
                    item.ElectronicDetail?.MaterialCategory,
                    item.ElectronicDetail?.SubCategory))
                .ToList();
        }

        var kinds = new List<string>();
        foreach (NetworkInboundItem item in record.Items ?? [])
        {
            if (archivedHits != null
                && item.SourceFilingFactId is int factId
                && factId > 0
                && archivedHits.TryGetValue(factId, out FiledArchiveSearchHit? hit)
                && hit != null)
            {
                kinds.Add(NetworkInboundOnNetAssetMappingSupport.ResolveAssetKind(
                    hit.MaterialCategory,
                    hit.SubCategory));
                continue;
            }

            kinds.Add(item.AssetKind?.Trim() ?? string.Empty);
        }

        return kinds;
    }

    /// <summary>采集出网单用于签批匹配的资料类别。</summary>
    internal static IReadOnlyList<string> CollectOutboundAssetKinds(NetworkOutboundRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);

        var itemKinds = (record.Items ?? [])
            .Select(item => item.AssetKind?.Trim() ?? string.Empty)
            .Where(kind => kind.Length > 0)
            .ToList();
        if (itemKinds.Count > 0)
        {
            return itemKinds;
        }

        return NetworkOutboundOnNetAssetMappingSupport
            .EnumerateElectronicMediaItems(record.MediaEntries)
            .Select(item => NetworkInboundOnNetAssetMappingSupport.ResolveAssetKind(
                item.ElectronicDetail?.MaterialCategory,
                item.ElectronicDetail?.SubCategory))
            .ToList();
    }

    /// <summary>存档入网明细关联的立档事实 Id。</summary>
    internal static IReadOnlyList<int> CollectArchivedInboundFilingFactIds(NetworkInboundRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        if (!NetworkTransferDomainValues.IsArchivedElectronicSearchSource(record.SourceKind))
        {
            return [];
        }

        return (record.Items ?? [])
            .Where(item => item.SourceFilingFactId is > 0)
            .Select(item => item.SourceFilingFactId!.Value)
            .Distinct()
            .ToList();
    }
}
