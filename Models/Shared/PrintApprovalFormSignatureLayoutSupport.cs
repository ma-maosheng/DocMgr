using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using DocMgr.Models.SystemSettings;

namespace DocMgr.Models.Shared
{
    /// <summary>
    /// 申请审批单末尾签字行：一人签字占满内容列且签字/日期同一行；
    /// 两人签字拆成四列，签字列内签字与日期各占一行。
    /// </summary>
    public static class PrintApprovalFormSignatureLayoutSupport
    {
        private static readonly FontFamily LabelFont = new("SimHei");
        private static readonly FontFamily BodyFont = new("SimSun");
        private const double BodyFontSize = 12;

        /// <summary>申请审批单签字区输入。</summary>
        public sealed class Request
        {
            public bool EnableDeptHead { get; init; }

            public string DeptHeadBlock { get; init; } = string.Empty;

            public bool EnableProductionHead { get; init; }

            public string ProductionHeadBlock { get; init; } = string.Empty;

            public bool EnableArchiveRoomHead { get; init; }

            public string ArchiveRoomHeadBlock { get; init; } = string.Empty;

            public bool EnableArchiveDeputyPresident { get; init; }

            public string ArchiveDeputyPresidentBlock { get; init; } = string.Empty;

            public bool EnableProductionVicePresident { get; init; }

            public string ProductionVicePresidentBlock { get; init; } = string.Empty;

            public string HandoverLeftLabel { get; init; } = string.Empty;

            public string HandoverLeftBlock { get; init; } = string.Empty;

            public string HandoverRightLabel { get; init; } = string.Empty;

            public string HandoverRightBlock { get; init; } = string.Empty;
        }

        /// <summary>一行签字栏的排版结果。</summary>
        public sealed class RowPlan
        {
            public bool IsDual { get; init; }

            public string LeftLabel { get; init; } = string.Empty;

            public string LeftContent { get; init; } = string.Empty;

            public string RightLabel { get; init; } = string.Empty;

            public string RightContent { get; init; } = string.Empty;

            public bool UsesTwoLineHeight => IsDual;
        }

        /// <summary>签字区占用的单行/双行数量，供撑满一页估高。</summary>
        public readonly record struct Metrics(int OneLineRowCount, int TwoLineRowCount)
        {
            public int RowCount => OneLineRowCount + TwoLineRowCount;

            public double ContentHeightDip =>
                OneLineRowCount * PrintPageLayoutSupport.TableRowContentHeightOneLineDip
                + TwoLineRowCount * PrintPageLayoutSupport.TableRowContentHeightTwoLinesDip;
        }

        /// <summary>按启用节点与交接双方生成签字行计划。</summary>
        public static IReadOnlyList<RowPlan> BuildPlans(Request request)
        {
            ArgumentNullException.ThrowIfNull(request);

            var plans = new List<RowPlan>();
            if (request.EnableDeptHead)
            {
                plans.Add(CreateSinglePlan(
                    ApprovalWorkflowDomainValues.DisplayDeptHead,
                    request.DeptHeadBlock));
            }

            AddPairedOrSinglePlans(
                plans,
                request.EnableProductionHead,
                ApprovalWorkflowDomainValues.DisplayProductionHead,
                request.ProductionHeadBlock,
                request.EnableArchiveRoomHead,
                ApprovalWorkflowDomainValues.DisplayArchiveRoomHead,
                request.ArchiveRoomHeadBlock);

            AddPairedOrSinglePlans(
                plans,
                request.EnableArchiveDeputyPresident,
                ApprovalWorkflowDomainValues.DisplayArchiveDeputyPresident,
                request.ArchiveDeputyPresidentBlock,
                request.EnableProductionVicePresident,
                ApprovalWorkflowDomainValues.DisplayProductionVicePresident,
                request.ProductionVicePresidentBlock);

            plans.Add(CreateDualPlan(
                request.HandoverLeftLabel,
                request.HandoverLeftBlock,
                request.HandoverRightLabel,
                request.HandoverRightBlock));

            return plans;
        }

        /// <summary>统计签字区单行/双行数量。</summary>
        public static Metrics Measure(IReadOnlyList<RowPlan> plans)
        {
            ArgumentNullException.ThrowIfNull(plans);

            int oneLine = 0;
            int twoLine = 0;
            foreach (RowPlan plan in plans)
            {
                if (plan.UsesTwoLineHeight)
                {
                    twoLine++;
                }
                else
                {
                    oneLine++;
                }
            }

            return new Metrics(oneLine, twoLine);
        }

        /// <summary>统计签字区单行/双行数量。</summary>
        public static Metrics Measure(Request request) => Measure(BuildPlans(request));

        /// <summary>把签字行写入申请审批单主表。</summary>
        public static void AppendFlowDocumentRows(TableRowGroup rowGroup, Request request)
        {
            ArgumentNullException.ThrowIfNull(rowGroup);
            foreach (RowPlan plan in BuildPlans(request))
            {
                rowGroup.Rows.Add(CreateFlowDocumentRow(plan));
            }
        }

        /// <summary>从交接签字块的指定行取出单行「签字 / 日期」。</summary>
        public static string FormatInlineFromHandoverBlock(string? handoverBlock, int lineIndex)
        {
            string line = ReadHandoverLine(handoverBlock, lineIndex);
            PrintApprovalSignatureSupport.ParseSignerAndDate(line, out string signer, out string dateText);
            return PrintApprovalSignatureSupport.FormatInline(signer, dateText);
        }

        /// <summary>入档申请单把「姓名|日期」或「意见|姓名|日期」转成单行签字栏。</summary>
        public static string FormatInlineFromPipeFields(string? packed, int signerIndex, int dateIndex)
        {
            string[] parts = (packed ?? string.Empty).Split('|');
            string signer = parts.ElementAtOrDefault(signerIndex) ?? string.Empty;
            string dateText = parts.ElementAtOrDefault(dateIndex) ?? string.Empty;
            return PrintApprovalSignatureSupport.FormatInline(signer, dateText);
        }

        private static void AddPairedOrSinglePlans(
            List<RowPlan> plans,
            bool enableLeft,
            string leftLabel,
            string leftBlock,
            bool enableRight,
            string rightLabel,
            string rightBlock)
        {
            if (enableLeft && enableRight)
            {
                plans.Add(CreateDualPlan(leftLabel, leftBlock, rightLabel, rightBlock));
                return;
            }

            if (enableLeft)
            {
                plans.Add(CreateSinglePlan(leftLabel, leftBlock));
                return;
            }

            if (enableRight)
            {
                plans.Add(CreateSinglePlan(rightLabel, rightBlock));
            }
        }

        private static RowPlan CreateSinglePlan(string label, string block)
        {
            PrintApprovalSignatureSupport.ParseSignerAndDate(block, out string signer, out string dateText);
            return new RowPlan
            {
                IsDual = false,
                LeftLabel = label,
                LeftContent = PrintApprovalSignatureSupport.FormatInline(signer, dateText)
            };
        }

        private static RowPlan CreateDualPlan(
            string leftLabel,
            string leftBlock,
            string rightLabel,
            string rightBlock)
        {
            return new RowPlan
            {
                IsDual = true,
                LeftLabel = leftLabel,
                LeftContent = PrintApprovalSignatureSupport.ToStacked(leftBlock),
                RightLabel = rightLabel,
                RightContent = PrintApprovalSignatureSupport.ToStacked(rightBlock)
            };
        }

        private static TableRow CreateFlowDocumentRow(RowPlan plan)
        {
            double height = plan.UsesTwoLineHeight
                ? PrintPageLayoutSupport.TableRowContentHeightTwoLinesDip
                : PrintPageLayoutSupport.TableRowContentHeightOneLineDip;

            var row = new TableRow();
            if (!plan.IsDual)
            {
                row.Cells.Add(CreateLabelCell(plan.LeftLabel, height));
                row.Cells.Add(CreateContentCell(plan.LeftContent, 3, height));
                return row;
            }

            row.Cells.Add(CreateLabelCell(plan.LeftLabel, height));
            row.Cells.Add(CreateContentCell(plan.LeftContent, 1, height));
            row.Cells.Add(CreateLabelCell(plan.RightLabel, height));
            row.Cells.Add(CreateContentCell(plan.RightContent, 1, height));
            return row;
        }

        private static TableCell CreateLabelCell(string label, double rowHeight) =>
            new(CreateCellContent(label, rowHeight, label: true))
            {
                BorderThickness = new Thickness(0, 0, 1, 1),
                BorderBrush = Brushes.Black,
                Padding = new Thickness(PrintPageLayoutSupport.TableCellPaddingDip)
            };

        private static TableCell CreateContentCell(string content, int columnSpan, double rowHeight) =>
            new(CreateCellContent(content, rowHeight, label: false))
            {
                ColumnSpan = columnSpan,
                BorderThickness = new Thickness(0, 0, 1, 1),
                BorderBrush = Brushes.Black,
                Padding = new Thickness(PrintPageLayoutSupport.TableCellPaddingDip)
            };

        private static Block CreateCellContent(string text, double rowHeight, bool label)
        {
            var grid = new Grid { Height = rowHeight };
            grid.Children.Add(new TextBlock
            {
                Text = text ?? string.Empty,
                TextWrapping = label && !(text ?? string.Empty).Contains('\n', StringComparison.Ordinal)
                    ? TextWrapping.NoWrap
                    : TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = label ? HorizontalAlignment.Center : HorizontalAlignment.Left,
                TextAlignment = label ? TextAlignment.Center : TextAlignment.Left,
                FontFamily = label ? LabelFont : BodyFont,
                FontWeight = label ? FontWeights.Bold : FontWeights.Normal,
                FontSize = BodyFontSize
            });

            return new BlockUIContainer(grid);
        }

        private static string ReadHandoverLine(string? handoverBlock, int lineIndex)
        {
            if (string.IsNullOrWhiteSpace(handoverBlock) || lineIndex < 0)
            {
                return string.Empty;
            }

            string[] lines = handoverBlock
                .Replace("\r\n", "\n", StringComparison.Ordinal)
                .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            return lineIndex < lines.Length ? lines[lineIndex] : string.Empty;
        }
    }
}
