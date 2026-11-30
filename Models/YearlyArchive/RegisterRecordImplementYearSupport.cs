using DocMgr.Models.Projects;

namespace DocMgr.Models.YearlyArchive
{
    /// <summary>
    /// 把项目信息中的实施年度写到建档单上，供列表区分同名、不同年度的项目。
    /// </summary>
    public static class RegisterRecordImplementYearSupport
    {
        /// <summary>
        /// 按项目编号回填 <see cref="YearlyArchiveRegisterRecord.ImplementYear"/>。没有项目编号时留空。
        /// </summary>
        public static void Apply(
            IEnumerable<YearlyArchiveRegisterRecord> records,
            IEnumerable<ProjectInfo> projects)
        {
            ArgumentNullException.ThrowIfNull(records);
            ArgumentNullException.ThrowIfNull(projects);

            var implementYearByProjectId = new Dictionary<int, string>();
            foreach (ProjectInfo project in projects)
            {
                implementYearByProjectId[project.Id] = project.ImplementYear?.Trim() ?? string.Empty;
            }

            foreach (YearlyArchiveRegisterRecord record in records)
            {
                record.ImplementYear = record.ProjectId is int projectId
                    && implementYearByProjectId.TryGetValue(projectId, out string? year)
                    ? year
                    : string.Empty;
            }
        }
    }
}
