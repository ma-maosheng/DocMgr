namespace DocMgr.Models.YearlyArchive
{
    /// <summary>一条存量直办立档事实要写回的资料类型和所属子类。</summary>
    public sealed class StockDirectClassificationChange
    {
        public int FilingFactId { get; init; }

        public string MaterialCategory { get; init; } = string.Empty;

        public string SubCategory { get; init; } = string.Empty;
    }

    /// <summary>存量直办分类维护的保存结果。</summary>
    public sealed class StockDirectClassificationMaintenanceResult
    {
        public bool Succeeded { get; init; }

        /// <summary>实际改写的资料子项条数。同一子项被多条立档事实指向时只计一次。</summary>
        public int UpdatedCount { get; init; }

        public string Message { get; init; } = string.Empty;

        public static StockDirectClassificationMaintenanceResult Ok(int updatedCount) =>
            new()
            {
                Succeeded = true,
                UpdatedCount = updatedCount,
                Message = updatedCount > 0
                    ? $"已更新 {updatedCount} 条资料子项的资料类型和所属子类。"
                    : "分类没有变化。"
            };

        public static StockDirectClassificationMaintenanceResult Fail(string message) =>
            new()
            {
                Succeeded = false,
                Message = message?.Trim() ?? string.Empty
            };
    }
}
