using System.Text.RegularExpressions;

namespace DocMgr.Models.Shared
{
    /// <summary>
    /// 打印表单审核/审批签字栏统一格式：仅「签字」与「日期」，签名即代表同意，不输出意见正文。
    /// </summary>
    public static class PrintApprovalSignatureSupport
    {
        /// <summary>签字位留白。</summary>
        public const string BlankSignerSlot = "________________";

        /// <summary>日期位留白。</summary>
        public const string BlankDateText = "______年___月___日";

        private static readonly Regex SignerDateRegex = new(
            @"签字\s*[:：]\s*(?<signer>.*?)\s*日期\s*[:：]\s*(?<date>.+)$",
            RegexOptions.CultureInvariant | RegexOptions.Compiled);

        /// <summary>
        /// 单行签字栏：<c>签字：{姓名或留白}    日期：{日期或留白}</c>。
        /// 用于一人签字、内容列较宽的签字行。
        /// </summary>
        public static string FormatInline(string? signer, string? dateText)
        {
            string slot = string.IsNullOrWhiteSpace(signer) ? BlankSignerSlot : signer.Trim();
            string date = string.IsNullOrWhiteSpace(dateText) ? BlankDateText : dateText.Trim();
            return $"签字：{slot}    日期：{date}";
        }

        /// <summary>空白签字栏（线下手签）。</summary>
        public static string FormatBlankInline() => FormatInline(null, null);

        /// <summary>
        /// 双人签字窄列：签字、日期各占一行。
        /// </summary>
        public static string FormatStacked(string? signer, string? dateText)
        {
            string slot = string.IsNullOrWhiteSpace(signer) ? BlankSignerSlot : signer.Trim();
            string date = string.IsNullOrWhiteSpace(dateText) ? BlankDateText : dateText.Trim();
            return $"签字：{slot}\n日期：{date}";
        }

        /// <summary>空白双行签字栏（线下手签）。</summary>
        public static string FormatBlankStacked() => FormatStacked(null, null);

        /// <summary>
        /// 将已有单行签字栏转为双行；无法解析时按留白双行输出。
        /// </summary>
        public static string ToStacked(string? inlineOrLabeledLine)
        {
            ParseSignerAndDate(inlineOrLabeledLine, out string signer, out string dateText);
            return FormatStacked(signer, dateText);
        }

        /// <summary>
        /// 从「签字：… 日期：…」或「角色签字：… 日期：…」中取出签字位与日期。
        /// </summary>
        public static void ParseSignerAndDate(string? line, out string signer, out string dateText)
        {
            signer = string.Empty;
            dateText = string.Empty;
            if (string.IsNullOrWhiteSpace(line))
            {
                return;
            }

            string normalized = line.Replace("\r\n", "\n", StringComparison.Ordinal).Trim();
            if (normalized.Contains('\n', StringComparison.Ordinal))
            {
                string[] parts = normalized.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                string signerPart = parts.Length > 0 ? parts[0] : string.Empty;
                string datePart = parts.Length > 1 ? parts[1] : string.Empty;
                signer = StripSignerPrefix(signerPart);
                dateText = StripDatePrefix(datePart);
                return;
            }

            Match match = SignerDateRegex.Match(normalized);
            if (!match.Success)
            {
                signer = StripSignerPrefix(normalized);
                return;
            }

            signer = NormalizeSignerSlot(match.Groups["signer"].Value);
            dateText = match.Groups["date"].Value.Trim();
        }

        /// <summary>
        /// 带角色前缀的单行签字：<c>{角色}：{姓名或留白}    日期：{日期或留白}</c>。
        /// 用于处置签批等多角色同栏场景。
        /// </summary>
        public static string FormatLabeledInline(string roleLabel, string? signer, string? dateText)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(roleLabel);

            string slot = string.IsNullOrWhiteSpace(signer) ? BlankSignerSlot : signer.Trim();
            string date = string.IsNullOrWhiteSpace(dateText) ? BlankDateText : dateText.Trim();
            string label = roleLabel.Trim();
            if (!label.EndsWith('：') && !label.EndsWith(':'))
            {
                label += "：";
            }

            return $"{label}{slot}    日期：{date}";
        }

        /// <summary>带角色前缀的空白签字行。</summary>
        public static string FormatBlankLabeledInline(string roleLabel) =>
            FormatLabeledInline(roleLabel, null, null);

        private static string StripSignerPrefix(string text)
        {
            string value = text.Trim();
            int index = value.IndexOf("签字", StringComparison.Ordinal);
            if (index < 0)
            {
                return NormalizeSignerSlot(value);
            }

            string after = value[(index + 2)..].TrimStart(':', '：', ' ');
            return NormalizeSignerSlot(after);
        }

        private static string StripDatePrefix(string text)
        {
            string value = text.Trim();
            int index = value.IndexOf("日期", StringComparison.Ordinal);
            if (index < 0)
            {
                return value;
            }

            return value[(index + 2)..].TrimStart(':', '：', ' ');
        }

        private static string NormalizeSignerSlot(string? signer)
        {
            string slot = signer?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(slot) || slot.All(ch => ch == '_'))
            {
                return string.Empty;
            }

            return slot;
        }
    }
}
