using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace DocMgr.Models.YearlyArchive
{
    /// <summary>
    /// 存量光盘目录扫描。所属目录可以对应子项、资料名称、项目或年度，更深的层级另行列出。
    /// 所属目录一个子项和所属目录一类资料共用同一套目录统计：子文件夹合计来自其子树，整盘合计来自一级文件夹与根目录散文件。
    /// 所属目录一个项目、所属目录一个年度、按文件后缀指派资料子项另做统计，不改这两套结果。
    /// </summary>
    public static class StockOpticalDiscDirectFilingDirectorySupport
    {
        private static readonly HashSet<string> IgnoredFolderNames = new(StringComparer.OrdinalIgnoreCase)
        {
            "$Recycle.Bin",
            "System Volume Information",
            "Recovery",
            "Config.Msi",
            "Documents and Settings",
            "found.000",
            "found.001"
        };

        /// <summary>
        /// 只跳过重解析点，避免光盘或挂载点上的目录联接把递归统计绕回去。
        /// 不改共用的 <see cref="ElectronicMediaItemSupport.RecursiveIgnoreInaccessibleEnumerationOptions"/>。
        /// </summary>
        private static readonly EnumerationOptions RecursiveFileOptions = new()
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            ReturnSpecialDirectories = false,
            AttributesToSkip = FileAttributes.ReparsePoint
        };

        /// <summary>
        /// 扫描资料所属目录。一类资料只用一级文件夹；一个项目、一个年度再向下取子目录。
        /// </summary>
        public static StockOpticalDiscDirectoryScanResult ScanRoot(string? rootPath)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(rootPath) || !Directory.Exists(rootPath))
                {
                    return StockOpticalDiscDirectoryScanResult.Fail("请选择可访问的资料所属目录。");
                }

                string root = Path.GetFullPath(rootPath.Trim());
                var warnings = new List<string>();
                var folders = EnumerateBusinessDirectories(root).ToList();
                var looseFiles = EnumerateFilesSafe(root);
                if (folders.Count == 0 && looseFiles.Count == 0)
                {
                    return StockOpticalDiscDirectoryScanResult.Fail("资料所属目录下没有可登记的文件或文件夹。");
                }

                if (looseFiles.Count > 0)
                {
                    warnings.Add(
                        $"当前目录有 {looseFiles.Count} 个散文件。目录为子项级别时记入该子项；目录为资料级别、项目级别、年度级别不把这些散文件建成资料或子项；按文件后缀指派资料子项时，带后缀的散文件各成一个子项。");
                }

                string leafName = ResolveLeafFolderName(root);
                var folderSnapshots = new List<DirectorySnapshot>(folders.Count);
                foreach (var folder in folders)
                {
                    var snapshot = BuildDirectorySnapshot(
                        folder.FullName,
                        leafName,
                        folder.Name.Trim(),
                        isWholeDisc: false);
                    if (snapshot.Draft.Entries.Count == 0)
                    {
                        warnings.Add($"文件夹 [{folder.Name}] 下没有一级文件或子目录，纳入后无法立档。");
                    }

                    folderSnapshots.Add(snapshot);
                }

                var wholeDisc = BuildWholeDiscDraft(root, leafName, folderSnapshots, looseFiles);
                var extensionDrafts = CollectExtensionDrafts(root, leafName, out int extensionlessFileCount);
                if (extensionlessFileCount > 0)
                {
                    warnings.Add($"资料所属目录及其子目录有 {extensionlessFileCount} 个无后缀文件。按文件后缀指派资料子项时不建子项，确认前须勾选忽略。");
                }

                var hierarchy = CollectHierarchyDrafts(root, folders, looseFiles.Count);
                warnings.AddRange(hierarchy.Warnings);

                return new StockOpticalDiscDirectoryScanResult
                {
                    Succeeded = true,
                    RootPath = root,
                    DefaultMaterialName = leafName,
                    LooseFileCount = looseFiles.Count,
                    ProjectLooseFileCount = hierarchy.ProjectLooseFileCount,
                    YearLooseFileCount = hierarchy.YearLooseFileCount,
                    ExtensionlessFileCount = extensionlessFileCount,
                    WholeDisc = wholeDisc,
                    Folders = folderSnapshots.Select(item => item.Draft).ToList(),
                    ProjectItems = hierarchy.ProjectItems,
                    YearItems = hierarchy.YearItems,
                    Extensions = extensionDrafts,
                    Warnings = warnings
                };
            }
            catch (IOException ex)
            {
                return StockOpticalDiscDirectoryScanResult.Fail("读取光盘目录失败：" + ex.Message);
            }
            catch (UnauthorizedAccessException ex)
            {
                return StockOpticalDiscDirectoryScanResult.Fail("读取光盘目录失败：" + ex.Message);
            }
        }

        /// <summary>
        /// 具体文件夹返回最末一级文件夹名。盘符根目录没有文件夹名，返回空字符串。
        /// </summary>
        public static string ResolveLeafFolderName(string? rootPath)
        {
            if (string.IsNullOrWhiteSpace(rootPath) || ElectronicMediaItemSupport.IsDriveRoot(rootPath))
            {
                return string.Empty;
            }

            string trimmed = rootPath.Trim().TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            return Path.GetFileName(trimmed)?.Trim() ?? string.Empty;
        }

        /// <summary>
        /// 按页面上的年度、项目、资料名称、子项名称生成编目路径。
        /// </summary>
        public static string BuildCatalogPath(string? year, string? projectName, string? materialName, string? itemName)
        {
            return ElectronicFilingStoragePathSupport.BuildDefaultFilingStoragePath(
                year,
                projectName,
                materialName,
                itemName);
        }

        private readonly record struct DirectorySnapshot(
            StockOpticalDiscItemDraft Draft,
            long Bytes,
            int FileCount,
            DateTime? CreatedAt,
            DateTime? ModifiedAt);

        private readonly record struct ExtensionFile(
            string RelativeName,
            long Bytes,
            DateTime? CreatedAt,
            DateTime? ModifiedAt);

        /// <summary>
        /// 一级文件夹的数据量等于子树。文件数量与文件夹数量只计这一层，展示为文件数+文件夹数。
        /// </summary>
        private static DirectorySnapshot BuildDirectorySnapshot(
            string directoryPath,
            string materialName,
            string itemName,
            bool isWholeDisc)
        {
            var childDirs = EnumerateBusinessDirectories(directoryPath).ToList();
            var childFiles = EnumerateFilesSafe(directoryPath);
            var entries = new List<ElectronicMediaContentScanEntry>();
            long bytes = 0;
            DateTime? createdAt = null;
            DateTime? modifiedAt = null;
            foreach (var child in childDirs)
            {
                var stats = SummarizeDirectory(child.FullName);
                entries.Add(new ElectronicMediaContentScanEntry
                {
                    EntryKind = ArchiveRegisterDomainValues.ElectronicEntryKindDirectory,
                    EntryName = child.Name,
                    SizeMb = BytesToMb(stats.Bytes),
                    CreatedAt = stats.CreatedAt,
                    ModifiedAt = stats.ModifiedAt
                });
                bytes += stats.Bytes;
                MergeTimeRange(ref createdAt, ref modifiedAt, stats.CreatedAt, stats.ModifiedAt);
            }

            foreach (var file in childFiles)
            {
                var fileTimes = ReadFileMeasure(file);
                entries.Add(new ElectronicMediaContentScanEntry
                {
                    EntryKind = ArchiveRegisterDomainValues.ElectronicEntryKindFile,
                    EntryName = file.Name,
                    SizeMb = BytesToMb(fileTimes.Bytes),
                    CreatedAt = fileTimes.CreatedAt,
                    ModifiedAt = fileTimes.ModifiedAt
                });
                bytes += fileTimes.Bytes;
                MergeTimeRange(ref createdAt, ref modifiedAt, fileTimes.CreatedAt, fileTimes.ModifiedAt);
            }

            var directCounts = CountDirectEntries(entries);
            var draft = new StockOpticalDiscItemDraft
            {
                MaterialName = materialName,
                ItemName = itemName,
                FullPath = directoryPath,
                StoragePath = directoryPath,
                IsWholeDisc = isWholeDisc,
                Include = true,
                DataOrganizationForm = ArchiveRegisterDomainValues.ElectronicDataOrganizationFormDirectory,
                DataSizeMb = BytesToMb(bytes),
                FileCount = directCounts.FileCount,
                FolderCount = directCounts.FolderCount,
                Entries = entries
            };
            return new DirectorySnapshot(draft, bytes, entries.Count, createdAt, modifiedAt);
        }

        /// <summary>
        /// 单独扫描后缀。不改写所属目录一个子项、所属目录一类资料使用的文件数、目录明细和数据量。
        /// </summary>
        private static List<StockOpticalDiscItemDraft> CollectExtensionDrafts(
            string root,
            string materialName,
            out int extensionlessFileCount)
        {
            var groups = new Dictionary<string, List<ExtensionFile>>(StringComparer.OrdinalIgnoreCase);
            extensionlessFileCount = 0;
            AddExtensionFiles(root, EnumerateFilesSafe(root), groups, ref extensionlessFileCount);
            foreach (var directory in EnumerateBusinessDirectories(root))
            {
                try
                {
                    foreach (var info in new DirectoryInfo(directory.FullName).EnumerateFiles("*", RecursiveFileOptions))
                    {
                        try
                        {
                            AddExtensionFile(root, info, ReadFileMeasure(info), groups, ref extensionlessFileCount);
                        }
                        catch (IOException)
                        {
                        }
                        catch (UnauthorizedAccessException)
                        {
                        }
                    }
                }
                catch (IOException)
                {
                }
                catch (UnauthorizedAccessException)
                {
                }
            }

            return BuildExtensionDrafts(root, materialName, groups);
        }

        /// <summary>
        /// 按文件后缀生成资料子项。文件来自资料所属目录及其子目录，明细名称用相对该目录的路径。
        /// </summary>
        private static List<StockOpticalDiscItemDraft> BuildExtensionDrafts(
            string root,
            string materialName,
            Dictionary<string, List<ExtensionFile>> groups)
        {
            var drafts = new List<StockOpticalDiscItemDraft>(groups.Count);
            foreach (var pair in groups.OrderBy(item => item.Key, StringComparer.OrdinalIgnoreCase))
            {
                var entries = new List<ElectronicMediaContentScanEntry>();
                long bytes = 0;
                foreach (var file in pair.Value.OrderBy(item => item.RelativeName, StringComparer.OrdinalIgnoreCase))
                {
                    entries.Add(new ElectronicMediaContentScanEntry
                    {
                        EntryKind = ArchiveRegisterDomainValues.ElectronicEntryKindFile,
                        EntryName = file.RelativeName,
                        SizeMb = BytesToMb(file.Bytes),
                        CreatedAt = file.CreatedAt,
                        ModifiedAt = file.ModifiedAt
                    });
                    bytes += file.Bytes;
                }

                var directCounts = CountDirectEntries(entries);
                drafts.Add(new StockOpticalDiscItemDraft
                {
                    MaterialName = materialName,
                    ItemName = pair.Key,
                    FullPath = root,
                    StoragePath = root,
                    IsWholeDisc = false,
                    Include = true,
                    DataOrganizationForm = ArchiveRegisterDomainValues.ElectronicDataOrganizationFormDirectory,
                    DataSizeMb = BytesToMb(bytes),
                    FileCount = directCounts.FileCount,
                    FolderCount = directCounts.FolderCount,
                    Entries = entries
                });
            }

            return drafts;
        }

        private static void AddExtensionFiles(
            string scanRoot,
            IReadOnlyList<FileInfo> files,
            Dictionary<string, List<ExtensionFile>> groups,
            ref int extensionlessFileCount)
        {
            foreach (var file in files)
            {
                AddExtensionFile(scanRoot, file, ReadFileMeasure(file), groups, ref extensionlessFileCount);
            }
        }

        private static void AddExtensionFile(
            string scanRoot,
            FileInfo file,
            FileMeasure measure,
            Dictionary<string, List<ExtensionFile>> groups,
            ref int extensionlessFileCount)
        {
            if (!measure.Counted)
            {
                return;
            }

            string extension = NormalizeFileExtension(file.Name);
            if (string.IsNullOrEmpty(extension))
            {
                extensionlessFileCount++;
                return;
            }

            if (!groups.TryGetValue(extension, out var list))
            {
                list = new List<ExtensionFile>();
                groups.Add(extension, list);
            }

            list.Add(new ExtensionFile(ToRelativeName(scanRoot, file.FullName), measure.Bytes, measure.CreatedAt, measure.ModifiedAt));
        }

        private static string ToRelativeName(string scanRoot, string fullName)
        {
            try
            {
                string relative = Path.GetRelativePath(scanRoot, fullName).Replace('/', '\\').Trim();
                if (!string.IsNullOrWhiteSpace(relative)
                    && !string.Equals(relative, ".", StringComparison.Ordinal)
                    && !relative.StartsWith("..", StringComparison.Ordinal))
                {
                    return relative;
                }
            }
            catch (ArgumentException)
            {
            }

            return Path.GetFileName(fullName);
        }

        /// <summary>
        /// 取最后一个后缀并忽略大小写。没有后缀时返回空字符串。
        /// </summary>
        private static string NormalizeFileExtension(string fileName)
        {
            string extension = Path.GetExtension(fileName)?.Trim() ?? string.Empty;
            if (extension.Length <= 1 || extension[0] != '.')
            {
                return string.Empty;
            }

            return extension[1..].ToLowerInvariant();
        }

        /// <summary>
        /// 整盘数据量使用一级文件夹子树与根目录散文件。文件数只计这一层的文件夹和散文件。
        /// </summary>
        private static StockOpticalDiscItemDraft BuildWholeDiscDraft(
            string root,
            string itemName,
            IReadOnlyList<DirectorySnapshot> folders,
            IReadOnlyList<FileInfo> looseFiles)
        {
            var entries = new List<ElectronicMediaContentScanEntry>();
            long bytes = 0;
            foreach (var folder in folders)
            {
                entries.Add(new ElectronicMediaContentScanEntry
                {
                    EntryKind = ArchiveRegisterDomainValues.ElectronicEntryKindDirectory,
                    EntryName = folder.Draft.ItemName,
                    SizeMb = folder.Draft.DataSizeMb,
                    CreatedAt = folder.CreatedAt,
                    ModifiedAt = folder.ModifiedAt
                });
                bytes += folder.Bytes;
            }

            foreach (var file in looseFiles)
            {
                var fileTimes = ReadFileMeasure(file);
                entries.Add(new ElectronicMediaContentScanEntry
                {
                    EntryKind = ArchiveRegisterDomainValues.ElectronicEntryKindFile,
                    EntryName = file.Name,
                    SizeMb = BytesToMb(fileTimes.Bytes),
                    CreatedAt = fileTimes.CreatedAt,
                    ModifiedAt = fileTimes.ModifiedAt
                });
                bytes += fileTimes.Bytes;
            }

            var directCounts = CountDirectEntries(entries);
            return new StockOpticalDiscItemDraft
            {
                MaterialName = string.Empty,
                ItemName = itemName?.Trim() ?? string.Empty,
                FullPath = root,
                StoragePath = root,
                IsWholeDisc = true,
                Include = true,
                DataOrganizationForm = ArchiveRegisterDomainValues.ElectronicDataOrganizationFormDirectory,
                DataSizeMb = BytesToMb(bytes),
                FileCount = directCounts.FileCount,
                FolderCount = directCounts.FolderCount,
                Entries = entries
            };
        }

        /// <summary>
        /// 所属目录一个项目、一个年度的子项。不改写一级文件夹和整盘统计。
        /// 一个项目：一级目录是资料名称，二级目录是资料子项。
        /// 一个年度：一级目录是项目，二级目录是资料名称，三级目录是资料子项。
        /// </summary>
        private static HierarchyScan CollectHierarchyDrafts(
            string root,
            IReadOnlyList<DirectoryInfo> rootFolders,
            int rootLooseFileCount)
        {
            var projectItems = new List<StockOpticalDiscItemDraft>();
            var yearItems = new List<StockOpticalDiscItemDraft>();
            var warnings = new List<string>();
            int filesInsideFirstLevel = 0;
            int filesInsideSecondLevel = 0;

            foreach (var first in rootFolders)
            {
                var firstFiles = EnumerateFilesSafe(first.FullName);
                var secondLevel = EnumerateBusinessDirectories(first.FullName).ToList();
                filesInsideFirstLevel += firstFiles.Count;

                foreach (var second in secondLevel)
                {
                    var projectSnapshot = BuildDirectorySnapshot(
                        second.FullName,
                        first.Name.Trim(),
                        second.Name.Trim(),
                        isWholeDisc: false);
                    if (projectSnapshot.Draft.Entries.Count == 0)
                    {
                        warnings.Add($"文件夹 [{first.Name}\\{second.Name}] 下没有一级文件或子目录，纳入后无法立档。");
                    }

                    projectItems.Add(projectSnapshot.Draft);

                    var secondFiles = EnumerateFilesSafe(second.FullName);
                    var thirdLevel = EnumerateBusinessDirectories(second.FullName).ToList();
                    filesInsideSecondLevel += secondFiles.Count;

                    foreach (var third in thirdLevel)
                    {
                        var yearSnapshot = BuildDirectorySnapshot(
                            third.FullName,
                            second.Name.Trim(),
                            third.Name.Trim(),
                            isWholeDisc: false);
                        yearSnapshot.Draft.CatalogProjectName = first.Name.Trim();
                        if (yearSnapshot.Draft.Entries.Count == 0)
                        {
                            warnings.Add($"文件夹 [{first.Name}\\{second.Name}\\{third.Name}] 下没有一级文件或子目录，纳入后无法立档。");
                        }

                        yearItems.Add(yearSnapshot.Draft);
                    }
                }
            }

            if (filesInsideFirstLevel > 0 && projectItems.Count > 0)
            {
                warnings.Add($"资料目录内另有 {filesInsideFirstLevel} 个散文件。目录为项目级别时不把它们建成子项，确认前须勾选忽略。");
            }

            if (filesInsideSecondLevel > 0 && yearItems.Count > 0)
            {
                warnings.Add($"资料名称目录内另有 {filesInsideSecondLevel} 个散文件。目录为年度级别时不把它们建成子项，确认前须勾选忽略。");
            }

            string folderYear = ResolveLeafFolderName(root);
            if (yearItems.Count > 0
                && !string.IsNullOrEmpty(folderYear)
                && (folderYear.Length != 4 || !folderYear.All(char.IsDigit)))
            {
                warnings.Add("末级文件夹名不是四位年度。目录为年度级别时已写入年度框，请改成四位数字；其子目录仍作为项目。");
            }

            return new HierarchyScan(
                projectItems,
                yearItems,
                rootLooseFileCount + filesInsideFirstLevel,
                rootLooseFileCount + filesInsideFirstLevel + filesInsideSecondLevel,
                warnings);
        }

        private readonly record struct HierarchyScan(
            IReadOnlyList<StockOpticalDiscItemDraft> ProjectItems,
            IReadOnlyList<StockOpticalDiscItemDraft> YearItems,
            int ProjectLooseFileCount,
            int YearLooseFileCount,
            IReadOnlyList<string> Warnings);

        private static IEnumerable<DirectoryInfo> EnumerateBusinessDirectories(string path)
        {
            DirectoryInfo[] directories;
            try
            {
                directories = new DirectoryInfo(path).GetDirectories();
            }
            catch (IOException)
            {
                return Array.Empty<DirectoryInfo>();
            }
            catch (UnauthorizedAccessException)
            {
                return Array.Empty<DirectoryInfo>();
            }

            return directories.Where(IsBusinessDirectory).OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase);
        }

        private static IReadOnlyList<FileInfo> EnumerateFilesSafe(string path)
        {
            try
            {
                return new DirectoryInfo(path).GetFiles()
                    .OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }
            catch (IOException)
            {
                return Array.Empty<FileInfo>();
            }
            catch (UnauthorizedAccessException)
            {
                return Array.Empty<FileInfo>();
            }
        }

        private static bool IsBusinessDirectory(DirectoryInfo directory)
        {
            string name = directory.Name.Trim();
            if (string.IsNullOrWhiteSpace(name))
            {
                return false;
            }

            if (name.StartsWith(".", StringComparison.Ordinal) || name.StartsWith("$", StringComparison.Ordinal))
            {
                return false;
            }

            if (IgnoredFolderNames.Contains(name))
            {
                return false;
            }

            try
            {
                if (directory.Attributes.HasFlag(FileAttributes.Hidden) || directory.Attributes.HasFlag(FileAttributes.System))
                {
                    return false;
                }
            }
            catch (IOException)
            {
                return false;
            }
            catch (UnauthorizedAccessException)
            {
                return false;
            }

            return true;
        }

        private static (int FileCount, int FolderCount) CountDirectEntries(
            IReadOnlyList<ElectronicMediaContentScanEntry> entries)
        {
            var counts = ElectronicContentEntryStatsSupport.CountEntryKinds(entries.Select(entry => entry.EntryKind));
            return (counts.FileCount, counts.DirectoryCount);
        }

        private static (long Bytes, int FileCount, DateTime? CreatedAt, DateTime? ModifiedAt) SummarizeDirectory(string path)
        {
            int fileCount = 0;
            long bytes = 0;
            DateTime? createdAt = null;
            DateTime? modifiedAt = null;
            try
            {
                foreach (var info in new DirectoryInfo(path).EnumerateFiles("*", RecursiveFileOptions))
                {
                    var measure = ReadFileMeasure(info);
                    if (!measure.Counted)
                    {
                        continue;
                    }

                    fileCount++;
                    bytes += measure.Bytes;
                    MergeTimeRange(ref createdAt, ref modifiedAt, measure.CreatedAt, measure.ModifiedAt);
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }

            return (bytes, fileCount, createdAt, modifiedAt);
        }

        private readonly record struct FileMeasure(long Bytes, DateTime? CreatedAt, DateTime? ModifiedAt, bool Counted);

        /// <summary>
        /// 使用枚举时已经带回的文件信息，避免再按路径 new FileInfo 对光盘做第二次查询。
        /// </summary>
        private static FileMeasure ReadFileMeasure(FileInfo info)
        {
            try
            {
                return new FileMeasure(info.Length, info.CreationTime, info.LastWriteTime, true);
            }
            catch (IOException)
            {
                return default;
            }
            catch (UnauthorizedAccessException)
            {
                return default;
            }
        }

        private static void MergeTimeRange(
            ref DateTime? createdAt,
            ref DateTime? modifiedAt,
            DateTime? created,
            DateTime? modified)
        {
            if (created != null && (createdAt == null || created < createdAt))
            {
                createdAt = created;
            }

            if (modified != null && (modifiedAt == null || modified > modifiedAt))
            {
                modifiedAt = modified;
            }
        }

        private static decimal BytesToMb(long bytes)
        {
            if (bytes <= 0)
            {
                return 0;
            }

            return Math.Round(bytes / 1024m / 1024m, 4);
        }
    }

    /// <summary>
    /// 存量光盘根目录扫描结果。
    /// </summary>
    public sealed class StockOpticalDiscDirectoryScanResult
    {
        public bool Succeeded { get; init; }

        public string ErrorMessage { get; init; } = string.Empty;

        public string RootPath { get; init; } = string.Empty;

        public string DefaultMaterialName { get; init; } = string.Empty;

        public int LooseFileCount { get; init; }

        /// <summary>所属目录一个项目时，项目目录和资料目录中不建子项的散文件数。</summary>
        public int ProjectLooseFileCount { get; init; }

        /// <summary>所属目录一个年度时，年度、项目、资料目录中不建子项的散文件数。</summary>
        public int YearLooseFileCount { get; init; }

        /// <summary>资料所属目录下没有后缀的文件数。按文件后缀指派资料子项时不建子项。</summary>
        public int ExtensionlessFileCount { get; init; }

        public StockOpticalDiscItemDraft? WholeDisc { get; init; }

        public IReadOnlyList<StockOpticalDiscItemDraft> Folders { get; init; } = Array.Empty<StockOpticalDiscItemDraft>();

        /// <summary>所属目录一个项目：一级目录为资料名称，二级目录为资料子项。</summary>
        public IReadOnlyList<StockOpticalDiscItemDraft> ProjectItems { get; init; } = Array.Empty<StockOpticalDiscItemDraft>();

        /// <summary>所属目录一个年度：一级目录为项目，二级目录为资料名称，三级目录为资料子项。</summary>
        public IReadOnlyList<StockOpticalDiscItemDraft> YearItems { get; init; } = Array.Empty<StockOpticalDiscItemDraft>();

        /// <summary>资料所属目录下一层文件按后缀分成的子项。子项名是后缀，资料名称默认同目录名。</summary>
        public IReadOnlyList<StockOpticalDiscItemDraft> Extensions { get; init; } = Array.Empty<StockOpticalDiscItemDraft>();

        public IReadOnlyList<string> Warnings { get; init; } = Array.Empty<string>();

        public static StockOpticalDiscDirectoryScanResult Fail(string message)
            => new() { Succeeded = false, ErrorMessage = message };
    }

    /// <summary>
    /// 可指派为一条资料子项的盘上目录。
    /// </summary>
    public sealed class StockOpticalDiscItemDraft
    {
        public string MaterialName { get; set; } = string.Empty;

        /// <summary>所属目录一个年度时，子项所属项目。空则沿用页面上的项目。</summary>
        public string CatalogProjectName { get; set; } = string.Empty;

        public string ItemName { get; set; } = string.Empty;

        public string FullPath { get; init; } = string.Empty;

        public string StoragePath { get; init; } = string.Empty;

        public string FilingStoragePath { get; set; } = string.Empty;

        /// <summary>是否为「所属目录一个子项」。</summary>
        public bool IsWholeDisc { get; init; }

        /// <summary>是否纳入本次立档。清空只取消勾选，行仍留在表中。</summary>
        public bool Include { get; set; } = true;

        public string DataOrganizationForm { get; init; } = string.Empty;

        public decimal DataSizeMb { get; init; }

        /// <summary>这一层直接文件数。按后缀指派时是该后缀的文件个数。</summary>
        public int FileCount { get; init; }

        /// <summary>这一层直接文件夹数。按后缀指派时为 0。</summary>
        public int FolderCount { get; init; }

        /// <summary>文件数量+文件夹数量，例如 3+1。</summary>
        public string FileFolderCountText =>
            ElectronicContentEntryStatsSupport.FormatFilePlusFolder(FileCount, FolderCount);

        public string SourceType { get; set; } = string.Empty;

        public string ProvideUnit { get; set; } = string.Empty;

        public string ConfidentialLevel { get; set; } = string.Empty;

        public string MaterialCategory { get; set; } = string.Empty;

        public string SubCategory { get; set; } = string.Empty;

        public IReadOnlyList<ElectronicMediaContentScanEntry> Entries { get; init; } = Array.Empty<ElectronicMediaContentScanEntry>();
    }
}
