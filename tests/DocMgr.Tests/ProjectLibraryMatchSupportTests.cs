using DocMgr.Models.Projects;

namespace DocMgr.Tests;

public class ProjectLibraryMatchSupportTests
{
    [Fact]
    public void 同名不同实施年度不算库内已有项目()
    {
        Assert.False(ProjectLibraryMatchSupport.IsExistingProject("2025", "基础测绘", "2027", "基础测绘"));
        Assert.False(ProjectLibraryMatchSupport.IsExistingProject("2026", "基础测绘", "2027", "基础测绘"));
    }

    [Fact]
    public void 同一实施年度同一项目名称才算库内已有项目()
    {
        Assert.True(ProjectLibraryMatchSupport.IsExistingProject("2026", "基础测绘", "2026", "基础测绘"));
        Assert.True(ProjectLibraryMatchSupport.IsExistingProject("2026年", "基础测绘", "2026", "基础测绘"));
        Assert.True(ProjectLibraryMatchSupport.IsExistingProject("2026", "基础测绘", "2026年度", "基础测绘"));
        Assert.True(ProjectLibraryMatchSupport.IsExistingProject("2026.0", "基础测绘", "2026", "基础测绘"));
    }

    [Fact]
    public void 同一实施年度不同项目名称不算库内已有项目()
    {
        Assert.False(ProjectLibraryMatchSupport.IsExistingProject("2026", "基础测绘", "2026", "国土专项"));
    }

    [Fact]
    public void 查找库内项目同时使用实施年度和项目名称()
    {
        var library = new List<ProjectInfo>
        {
            new() { Id = 1, ProjectName = "基础测绘", ImplementYear = "2025" },
            new() { Id = 2, ProjectName = "基础测绘", ImplementYear = "2026" },
            new() { Id = 3, ProjectName = "国土专项", ImplementYear = "2026" }
        };

        List<ProjectInfo> sameYear = ProjectLibraryMatchSupport.FindExisting(library, "2026", "基础测绘");
        List<ProjectInfo> otherYear = ProjectLibraryMatchSupport.FindExisting(library, "2027", "基础测绘");

        Assert.Single(sameYear);
        Assert.Equal(2, sameYear[0].Id);
        Assert.Empty(otherYear);
    }

    [Fact]
    public void 导入项目名称把中文引号和括号换成英文()
    {
        Assert.Equal("河北省基础测绘\"十四五\"规划编制", ProjectLibraryMatchSupport.NormalizeProjectName("河北省基础测绘“十四五”规划编制"));
        Assert.Equal("地理信息应急保障服务(无人机)", ProjectLibraryMatchSupport.NormalizeProjectName("地理信息应急保障服务（无人机）"));
        Assert.Equal("\"一张图\"产权底板数据治理", ProjectLibraryMatchSupport.NormalizeProjectName("“一张图”产权底板数据治理"));
    }

    [Fact]
    public void 中英文引号括号不同仍视为同一项目名称()
    {
        Assert.True(ProjectLibraryMatchSupport.IsExistingProject(
            "2020",
            "河北省基础测绘“十四五”规划编制",
            "2020",
            "河北省基础测绘\"十四五\"规划编制"));
        Assert.True(ProjectLibraryMatchSupport.IsExistingProject(
            "2020",
            "地理信息应急保障服务（无人机）",
            "2020",
            "地理信息应急保障服务(无人机)"));
    }
}
