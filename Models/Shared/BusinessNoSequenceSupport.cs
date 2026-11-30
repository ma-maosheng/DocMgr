using System;
using System.Collections.Generic;

namespace DocMgr.Models.Shared
{
    /// <summary>
    /// 由已预览的首个业务编号顺延后续编号。只改字符串，不访问数据库、不占用号段。
    /// </summary>
    public static class BusinessNoSequenceSupport
    {
        /// <summary>
        /// 从首个编号起连续展开 <paramref name="count"/> 个编号。序号宽度沿用首号末段。
        /// </summary>
        public static IReadOnlyList<string> ExpandConsecutive(string? firstNo, int count)
        {
            if (count <= 0 || string.IsNullOrWhiteSpace(firstNo))
            {
                return Array.Empty<string>();
            }

            string trimmed = firstNo.Trim();
            if (count == 1)
            {
                return new[] { trimmed };
            }

            int dash = trimmed.LastIndexOf('-');
            if (dash < 0
                || dash >= trimmed.Length - 1
                || !int.TryParse(trimmed[(dash + 1)..], out int sequence)
                || sequence < 0)
            {
                return new[] { trimmed };
            }

            string prefix = trimmed[..(dash + 1)];
            int width = trimmed.Length - dash - 1;
            var numbers = new List<string>(count);
            for (int offset = 0; offset < count; offset++)
            {
                numbers.Add(prefix + (sequence + offset).ToString($"D{width}"));
            }

            return numbers;
        }
    }
}
