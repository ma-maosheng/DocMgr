using DocMgr.Models.YearlyArchive;

namespace DocMgr.Services.Interfaces
{
    /// <summary>
    /// 资料管理员在立档之后改正存量直办子项的资料类型和所属子类。
    /// </summary>
    public interface IStockDirectClassificationMaintenanceService
    {
        /// <summary>
        /// 按立档事实写回该事实自己的介质明细。申请审批、以及不是该事实自己的明细，一律不改。
        /// </summary>
        Task<StockDirectClassificationMaintenanceResult> UpdateAsync(
            IReadOnlyList<StockDirectClassificationChange> changes);
    }
}
