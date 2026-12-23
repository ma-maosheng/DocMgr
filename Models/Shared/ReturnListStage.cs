namespace DocMgr.Models.Shared
{
    /// <summary>
    /// 归还工作台左侧清单：待归还借出、办理中的归还单、已办结归还单。
    /// </summary>
    public enum ReturnListStage
    {
        /// <summary>尚未发起归还的借出。</summary>
        Pending,

        /// <summary>已建单且尚未办结，含草稿、在办和作废。</summary>
        InProgress,

        /// <summary>已办结的归还单。</summary>
        Completed
    }
}
