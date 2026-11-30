using DocMgr.Models.YearlyArchive;
using DocMgr.Services.Interfaces;

namespace DocMgr.Services.HardDiskMedia
{
    /// <summary>
    /// 一条待核对的硬盘容量（导入等多条场景）。
    /// </summary>
    public sealed record HardDiskCapacityUnitConfirmItem(string Label, string CapacityText);

    /// <summary>
    /// 保存硬盘容量前，对小于 100GB 或大于 100TB 的值弹出再次确认。
    /// </summary>
    public static class HardDiskCapacityUnitConfirmationSupport
    {
        /// <summary>
        /// 容量落在常规范围时直接通过；否则请用户确认。取消时返回 false。
        /// </summary>
        public static bool Confirm(IDialogService dialog, string? capacityText, string? diskCode)
        {
            ArgumentNullException.ThrowIfNull(dialog);
            if (!ElectronicMediaCapacitySupport.RequiresCapacityUnitConfirmation(capacityText))
            {
                return true;
            }

            return dialog.ShowConfirm(
                ElectronicMediaCapacitySupport.BuildCapacityUnitConfirmationMessage(capacityText, diskCode),
                "确认硬盘容量");
        }

        /// <summary>
        /// 多块硬盘中凡小于 100GB 或大于 100TB 的，合并为一次确认。没有此类容量时直接通过。
        /// </summary>
        public static bool ConfirmMany(IDialogService dialog, IReadOnlyList<HardDiskCapacityUnitConfirmItem> items)
        {
            ArgumentNullException.ThrowIfNull(dialog);
            if (items == null || items.Count == 0)
            {
                return true;
            }

            const int maxLines = 12;
            var lines = new List<string>();
            int shown = 0;
            foreach (HardDiskCapacityUnitConfirmItem item in items)
            {
                if (shown >= maxLines)
                {
                    break;
                }

                string capacity = item.CapacityText?.Trim() ?? string.Empty;
                lines.Add($"• {item.Label}：{capacity}");
                shown++;
            }

            if (items.Count > maxLines)
            {
                lines.Add($"• 其余 {items.Count - maxLines} 条同样超出常规范围。");
            }

            string message =
                "下列硬盘容量小于 100GB 或大于 100TB，请核对数值和单位是否填错（例如把 GB 写成了 MB 或 TB）。\n\n"
                + string.Join(Environment.NewLine, lines)
                + "\n\n确认无误并继续保存？";
            return dialog.ShowConfirm(message, "确认硬盘容量");
        }
    }
}
