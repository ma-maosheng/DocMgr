using System;
using System.Collections.Generic;
using System.Linq;

namespace DocMgr.Models.YearlyArchive
{
    public static class ElectronicContentEntryStatsSupport
    {
        /// <summary>资料子项这一层直接文件数与直接文件夹数的统一列名。格子写「文件数+文件夹数」，例如 3+1。</summary>
        public const string FilePlusFolderTitle = "文件数量+文件夹数量";

        /// <summary>按「直接文件数+直接文件夹数」排成 3+1。文件在前，文件夹在后。</summary>
        public static string FormatFilePlusFolder(int fileCount, int folderCount) =>
            $"{fileCount}+{folderCount}";

        public static (int DirectoryCount, int FileCount) CountEntryKinds(IEnumerable<string?> entryKinds)
        {
            int directoryCount = 0;
            int fileCount = 0;

            foreach (string? entryKind in entryKinds)
            {
                if (string.Equals(entryKind?.Trim(), ArchiveRegisterDomainValues.ElectronicEntryKindDirectory, StringComparison.Ordinal))
                {
                    directoryCount++;
                    continue;
                }

                if (string.Equals(entryKind?.Trim(), ArchiveRegisterDomainValues.ElectronicEntryKindFile, StringComparison.Ordinal))
                {
                    fileCount++;
                }
            }

            return (directoryCount, fileCount);
        }

        public static string FormatBreakdown(int directoryCount, int fileCount, int totalCount)
        {
            if (totalCount <= 0)
            {
                return "无";
            }

            if (directoryCount <= 0 && fileCount <= 0)
            {
                return $"{totalCount} 条";
            }

            return FormatFilePlusFolder(fileCount, directoryCount);
        }

        public static string FormatBreakdownFromEntries(IEnumerable<string?> entryKinds)
        {
            var kinds = entryKinds.ToList();
            var (directoryCount, fileCount) = CountEntryKinds(kinds);
            return FormatBreakdown(directoryCount, fileCount, kinds.Count);
        }
    }
}
