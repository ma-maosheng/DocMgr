using DocMgr.Models.Shared;

namespace DocMgr.Tests;

public class BusinessNoSequenceSupportTests
{
    [Fact]
    public void 单张申请单保持原号()
    {
        IReadOnlyList<string> numbers = BusinessNoSequenceSupport.ExpandConsecutive("资-入-申-2026-0007", 1);
        Assert.Equal(new[] { "资-入-申-2026-0007" }, numbers);
    }

    [Fact]
    public void 多张申请单按末段序号连续顺延()
    {
        IReadOnlyList<string> numbers = BusinessNoSequenceSupport.ExpandConsecutive("资-入-申-2026-0007", 3);
        Assert.Equal(
            new[]
            {
                "资-入-申-2026-0007",
                "资-入-申-2026-0008",
                "资-入-申-2026-0009"
            },
            numbers);
    }

    [Theory]
    [InlineData(null, 2)]
    [InlineData("  ", 1)]
    [InlineData("资-入-申-2026-0001", 0)]
    public void 空号或张数为零时不展开(string? firstNo, int count)
    {
        Assert.Empty(BusinessNoSequenceSupport.ExpandConsecutive(firstNo, count));
    }
}
