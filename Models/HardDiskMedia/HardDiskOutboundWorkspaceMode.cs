namespace DocMgr.Models.HardDiskMedia
{
    /// <summary>
    /// 硬盘出库工作台：申请与办理分流，与归还侧菜单对称。
    /// </summary>
    public enum HardDiskOutboundWorkspaceMode
    {
        /// <summary>申请人侧：填写出库申请并提交。</summary>
        Application = 1,

        /// <summary>办理侧：审批、实物交接、上传签批单、办结。</summary>
        Approval = 2
    }
}
