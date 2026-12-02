using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace DocMgr.ViewModels.HardDiskMedia
{
    /// <summary>
    /// 库内硬盘选择列表的容量、类型、接口、是否资产筛选。
    /// </summary>
    public static class HardDiskInStockSelectionFilter
    {
        public const string AllText = "全部";

        public const string AssetYesText = "是";

        public const string AssetNoText = "否";

        public static IReadOnlyList<string> AssetFilterOptions { get; } = [AllText, AssetYesText, AssetNoText];

        /// <summary>
        /// 用候选值重建下拉项，并尽量保留原先选中的值。
        /// </summary>
        public static void FillDistinctOptions(
            ObservableCollection<string> target,
            IEnumerable<string?> values,
            string? previous,
            out string selected)
        {
            ArgumentNullException.ThrowIfNull(target);

            target.Clear();
            target.Add(AllText);
            foreach (string value in values
                         .Select(item => item?.Trim() ?? string.Empty)
                         .Where(item => item.Length > 0)
                         .Distinct(StringComparer.Ordinal)
                         .OrderBy(item => item, StringComparer.Ordinal))
            {
                target.Add(value);
            }

            selected = !string.IsNullOrWhiteSpace(previous) && target.Contains(previous)
                ? previous
                : AllText;
        }

        public static bool MatchesOption(string? selected, string? actual)
        {
            if (string.IsNullOrWhiteSpace(selected) || string.Equals(selected, AllText, StringComparison.Ordinal))
            {
                return true;
            }

            return string.Equals(actual?.Trim(), selected.Trim(), StringComparison.Ordinal);
        }

        /// <summary>
        /// 是否资产：已填写资产编号为「是」，空白为「否」。
        /// </summary>
        public static bool MatchesAsset(string? selected, string? assetNumber)
        {
            if (string.IsNullOrWhiteSpace(selected) || string.Equals(selected, AllText, StringComparison.Ordinal))
            {
                return true;
            }

            bool hasAssetNumber = !string.IsNullOrWhiteSpace(assetNumber);
            if (string.Equals(selected, AssetYesText, StringComparison.Ordinal))
            {
                return hasAssetNumber;
            }

            if (string.Equals(selected, AssetNoText, StringComparison.Ordinal))
            {
                return !hasAssetNumber;
            }

            return true;
        }
    }
}
