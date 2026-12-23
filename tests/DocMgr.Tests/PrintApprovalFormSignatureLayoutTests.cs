using DocMgr.Models.Shared;
using Xunit;

namespace DocMgr.Tests;

public sealed class PrintApprovalFormSignatureLayoutTests
{
    [Fact]
    public void FormatStacked_PutsSignatureAndDateOnTwoLines()
    {
        string text = PrintApprovalSignatureSupport.FormatStacked("张三", "2026-07-20");

        Assert.Equal("签字：张三\n日期：2026-07-20", text);
    }

    [Fact]
    public void ToStacked_ConvertsInlineSignatureLine()
    {
        string inline = PrintApprovalSignatureSupport.FormatInline("李四", "2026-08-01");

        Assert.Equal("签字：李四\n日期：2026-08-01", PrintApprovalSignatureSupport.ToStacked(inline));
    }

    [Fact]
    public void BuildPlans_PairsTwoSignersOnSameLevel_AndKeepsSingleSignerInline()
    {
        var request = new PrintApprovalFormSignatureLayoutSupport.Request
        {
            EnableDeptHead = true,
            DeptHeadBlock = PrintApprovalSignatureSupport.FormatInline(null, null),
            EnableProductionHead = true,
            ProductionHeadBlock = PrintApprovalSignatureSupport.FormatInline("王五", "2026-09-01"),
            EnableArchiveRoomHead = true,
            ArchiveRoomHeadBlock = PrintApprovalSignatureSupport.FormatInline("赵六", "2026-09-02"),
            EnableArchiveDeputyPresident = true,
            ArchiveDeputyPresidentBlock = PrintApprovalSignatureSupport.FormatInline(null, null),
            EnableProductionVicePresident = false,
            HandoverLeftLabel = "移交人",
            HandoverLeftBlock = PrintApprovalSignatureSupport.FormatInline(null, null),
            HandoverRightLabel = "资料员",
            HandoverRightBlock = PrintApprovalSignatureSupport.FormatInline(null, null)
        };

        IReadOnlyList<PrintApprovalFormSignatureLayoutSupport.RowPlan> plans =
            PrintApprovalFormSignatureLayoutSupport.BuildPlans(request);

        Assert.Equal(4, plans.Count);

        Assert.False(plans[0].IsDual);
        Assert.Equal("部门审核", plans[0].LeftLabel);
        Assert.Contains("日期：", plans[0].LeftContent, StringComparison.Ordinal);
        Assert.DoesNotContain('\n', plans[0].LeftContent);

        Assert.True(plans[1].IsDual);
        Assert.Equal("生产科负责人", plans[1].LeftLabel);
        Assert.Equal("资料室负责人", plans[1].RightLabel);
        Assert.Equal("签字：王五\n日期：2026-09-01", plans[1].LeftContent);
        Assert.Equal("签字：赵六\n日期：2026-09-02", plans[1].RightContent);

        Assert.False(plans[2].IsDual);
        Assert.Equal("分管资料院长", plans[2].LeftLabel);
        Assert.DoesNotContain('\n', plans[2].LeftContent);

        Assert.True(plans[3].IsDual);
        Assert.Equal("移交人", plans[3].LeftLabel);
        Assert.Equal("资料员", plans[3].RightLabel);
        Assert.Contains('\n', plans[3].LeftContent);
        Assert.Contains('\n', plans[3].RightContent);

        PrintApprovalFormSignatureLayoutSupport.Metrics metrics =
            PrintApprovalFormSignatureLayoutSupport.Measure(plans);
        Assert.Equal(2, metrics.OneLineRowCount);
        Assert.Equal(2, metrics.TwoLineRowCount);
    }

    [Fact]
    public void FormatInlineFromHandoverBlock_ReadsPartyNameAndDate()
    {
        const string block =
            "领用人签字：张三    日期：2026-07-20\n" +
            "资料室资料员签字：李四    日期：2026-07-20";

        Assert.Equal(
            "签字：张三    日期：2026-07-20",
            PrintApprovalFormSignatureLayoutSupport.FormatInlineFromHandoverBlock(block, 0));
        Assert.Equal(
            "签字：李四    日期：2026-07-20",
            PrintApprovalFormSignatureLayoutSupport.FormatInlineFromHandoverBlock(block, 1));
    }

    [Fact]
    public void FormatInlineFromHandoverBlock_KeepsBlankSlotsWhenUnsigned()
    {
        const string block =
            "\n领用人签字：                                            日期:______年___月___日\n" +
            "资料室资料员签字：                                 日期:______年___月___日";

        Assert.Equal(
            PrintApprovalSignatureSupport.FormatBlankInline(),
            PrintApprovalFormSignatureLayoutSupport.FormatInlineFromHandoverBlock(block, 0));
        Assert.Equal(
            PrintApprovalSignatureSupport.FormatBlankInline(),
            PrintApprovalFormSignatureLayoutSupport.FormatInlineFromHandoverBlock(block, 1));
    }
}
