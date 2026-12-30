namespace DocMgr.Models.Projects;

/// <summary>
/// 判断项目是否属于库内已有项目。必须同时核对实施年度和项目名称。
/// </summary>
public static class ProjectLibraryMatchSupport
{
    /// <summary>
    /// 实施年度与项目名称都相同，才视为库内已有项目。
    /// 年度允许四位年份，或只附加「年」「年度」，以及 Excel 数字年度末尾的 .0。
    /// </summary>
    public static bool IsExistingProject(
        string? libraryYear,
        string? libraryName,
        string? year,
        string? projectName)
    {
        string leftYear = NormalizeYear(libraryYear);
        string rightYear = NormalizeYear(year);
        string leftName = NormalizeProjectName(libraryName);
        string rightName = NormalizeProjectName(projectName);
        if (leftYear.Length == 0 || rightYear.Length == 0 || leftName.Length == 0 || rightName.Length == 0)
        {
            return false;
        }

        return string.Equals(leftName, rightName, StringComparison.Ordinal)
            && string.Equals(leftYear, rightYear, StringComparison.Ordinal);
    }

    /// <summary>在项目库中找出与给定实施年度、项目名称相同的记录。</summary>
    public static List<ProjectInfo> FindExisting(
        IEnumerable<ProjectInfo>? projects,
        string? year,
        string? projectName)
    {
        if (projects == null)
        {
            return [];
        }

        return projects
            .Where(project => IsExistingProject(project.ImplementYear, project.ProjectName, year, projectName))
            .ToList();
    }

    /// <summary>
    /// 把项目名称中的中文引号 “ ”、中文括号 （ ）换成英文 " 和 ( )。
    /// </summary>
    public static string NormalizeProjectName(string? projectName)
    {
        string value = projectName?.Trim() ?? string.Empty;
        if (value.Length == 0)
        {
            return string.Empty;
        }

        return value
            .Replace('“', '"')
            .Replace('”', '"')
            .Replace('（', '(')
            .Replace('）', ')');
    }

    /// <summary>把实施年度收成可比对的年份文本。</summary>
    public static string NormalizeYear(string? year)
    {
        string value = year?.Trim() ?? string.Empty;
        if (value.Length == 0)
        {
            return string.Empty;
        }

        if (value.EndsWith(".0", StringComparison.Ordinal)
            && value.Length > 2
            && value[..^2].All(char.IsDigit))
        {
            value = value[..^2];
        }

        if (value.EndsWith("年度", StringComparison.Ordinal) && value.Length > 2)
        {
            value = value[..^2].Trim();
        }
        else if (value.EndsWith("年", StringComparison.Ordinal) && value.Length > 1)
        {
            value = value[..^1].Trim();
        }

        return value;
    }
}
