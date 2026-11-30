using DocMgr.Models.SystemSettings;
using DocMgr.Models.YearlyArchive;
using DocMgr.Models.HardDiskMedia;

namespace DocMgr.Repositories.Interfaces;

/// <summary>
/// 资料登记数据访问契约：年度登记记录及明细数据读写。
/// </summary>
public interface IArchiveRegisterRepository
{
    Task<YearlyArchiveRegisterRecord?> GetByFormNoWithDetailsAsync(string formNo);

    Task<YearlyArchiveRegisterRecord?> GetByIdWithDetailsAsync(int id);

    /// <summary>
    /// 只读取登记单表头（状态、编号、证明材料说明），不加载介质明细。
    /// 供附件上传门禁使用，避免审批页已跟踪的介质图被再次查询。
    /// </summary>
    Task<YearlyArchiveRegisterRecord?> GetRecordHeaderByIdAsync(int id);

    Task<List<YearlyArchiveRegisterRecord>> SearchRecordsAsync(string keyword, int? year, int? status, int? projectId);

    /// <summary>列出资料室尚未办结（已提交/已审批/已上传签字件）的登记申请，供待办提醒使用。</summary>
    Task<List<YearlyArchiveRegisterRecord>> GetSubmittedRecordsForToDoAsync(int takeCount);

    /// <summary>列出指定申请人尚未提交的登记草稿，供申请人待办使用。</summary>
    Task<List<YearlyArchiveRegisterRecord>> GetDraftRecordsForApplicantToDoAsync(int applicantUserId, int takeCount);

    Task<int> SaveOrUpdateRecordGraphAsync(YearlyArchiveRegisterRecord record);

    Task<int> LinkOrphanAttachmentsToRecordAsync(string formNo, int recordId);

    Task<List<User>> GetUsersAsync();

    Task<List<SystemAttachment>> GetAttachmentSummariesByFormNoAsync(string formNo);

    Task<SystemAttachment?> GetAttachmentByIdAsync(int attachmentId);

    void AddAttachment(SystemAttachment attachment);

    /// <summary>
    /// 只插入一条附件并保存。
    /// 审批页上下文里通常已跟踪整张介质图，此处关闭自动变更检测，避免保存附件时扫描整图。
    /// </summary>
    Task SaveAttachmentOnlyAsync(SystemAttachment attachment);

    void RemoveAttachment(SystemAttachment attachment);

    Task<List<YearlyArchiveRegisterRecord>> GetRecordsByApplicantAsync(string applicantName);

    Task<List<YearlyArchiveRegisterRecord>> GetRecordsByYearAsync(int year);

    Task<List<string>> GetFormNosByPrefixAsync(string prefix);

    Task<List<int>> GetDistinctCreatedYearsAsync();

    Task<YearlyArchiveRegisterRecord?> GetRecordForRemovalAsync(int id);

    Task<List<SystemAttachment>> GetAttachmentsByBusinessIdAsync(int businessId);

    Task<List<SystemAttachment>> GetOrphanAttachmentsByFormNoAsync(string formNo);

    void RemoveAttachments(IEnumerable<SystemAttachment> attachments);

    void RemoveRegisterRecord(YearlyArchiveRegisterRecord record);

    Task<List<FieldDomainDefinition>> GetPageDomainDefinitionsAsync(
        string registerRecordEntityName,
        IReadOnlyCollection<string> registerRecordFields,
        string registerMediaEntityName,
        IReadOnlyCollection<string> registerMediaFields,
        string registerMediaItemEntityName,
        IReadOnlyCollection<string> registerMediaItemFields);

    List<FieldDomainDefinition> GetPageDomainDefinitions(
        string registerRecordEntityName,
        IReadOnlyCollection<string> registerRecordFields,
        string registerMediaEntityName,
        IReadOnlyCollection<string> registerMediaFields,
        string registerMediaItemEntityName,
        IReadOnlyCollection<string> registerMediaItemFields);

    void SeedFieldDomainDefaults();

    Task<List<int>> GetElectronicArchiveUnitIdsByRegisterRecordIdAsync(int registerRecordId);

    Task<List<(string DiscCode, string Location, string BusinessNo, DateTime OperateTime)>> GetOpticalDiscLedgerRowsAsync(IReadOnlyCollection<int> unitIds);

    Task<List<HardDiskMedium>> GetHardDiskMediaByRegisterLockAsync(int recordId, string formNo, bool onlyNotDeleted);

    Task<List<HardDiskMedium>> GetHardDiskMediaByDiskCodesAsync(IReadOnlyCollection<string> diskCodes);

    void RemoveHardDiskRegisterLock(HardDiskRegisterLock registerLock);

    Task<int> SaveChangesAsync();

    /// <summary>清空跟踪缓存；保存图后重载详情前调用，避免同键实体重复跟踪。</summary>
    void ClearChangeTracker();
}
