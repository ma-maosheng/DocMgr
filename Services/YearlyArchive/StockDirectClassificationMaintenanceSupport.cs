using DocMgr.Models.YearlyArchive;

namespace DocMgr.Services.YearlyArchive
{
    /// <summary>
    /// 存量直办立档后的资料类型、所属子类域值。电子与模拟分开解析。
    /// </summary>
    public static class StockDirectClassificationMaintenanceSupport
    {
        private static readonly string[] ElectronicCategoryFallback =
        [
            ArchiveRegisterDomainValues.ElectronicMaterialCategoryDocument,
            ArchiveRegisterDomainValues.ElectronicMaterialCategoryData,
            ArchiveRegisterDomainValues.ElectronicMaterialCategorySoftware
        ];

        public static bool IsElectronic(string? mediaKind) =>
            string.Equals(mediaKind?.Trim(), ArchiveRegisterDomainValues.MediaKindElectronic, StringComparison.Ordinal);

        public static bool IsSimulated(string? mediaKind) =>
            string.Equals(mediaKind?.Trim(), ArchiveRegisterDomainValues.MediaKindSimulated, StringComparison.Ordinal);

        /// <summary>按介质取资料类型域值。页面域值为空时回退到内置列表。</summary>
        public static IReadOnlyList<string> ResolveMaterialCategoryOptions(
            string? mediaKind,
            ArchiveRegisterPageDomainOptions options)
        {
            ArgumentNullException.ThrowIfNull(options);
            if (IsElectronic(mediaKind))
            {
                return NonEmpty(options.ElectronicMaterialCategories, ElectronicCategoryFallback);
            }

            if (IsSimulated(mediaKind))
            {
                return NonEmpty(options.SimulatedMaterialCategories, ArchiveRegisterDomainValues.SimulatedMaterialCategories);
            }

            return Array.Empty<string>();
        }

        /// <summary>按介质和资料类型取所属子类域值。</summary>
        public static IReadOnlyList<string> ResolveSubCategoryOptions(
            string? mediaKind,
            string? materialCategory,
            ArchiveRegisterPageDomainOptions options)
        {
            ArgumentNullException.ThrowIfNull(options);
            string category = materialCategory?.Trim() ?? string.Empty;
            if (IsElectronic(mediaKind))
            {
                if (string.Equals(category, ArchiveRegisterDomainValues.ElectronicMaterialCategoryDocument, StringComparison.Ordinal))
                {
                    return options.ElectronicDocumentSubCategories;
                }

                if (string.Equals(category, ArchiveRegisterDomainValues.ElectronicMaterialCategoryData, StringComparison.Ordinal))
                {
                    return options.ElectronicDataSubCategories;
                }

                if (string.Equals(category, ArchiveRegisterDomainValues.ElectronicMaterialCategorySoftware, StringComparison.Ordinal))
                {
                    return options.ElectronicSoftwareSubCategories;
                }

                return Array.Empty<string>();
            }

            if (IsSimulated(mediaKind))
            {
                if (string.Equals(category, ArchiveRegisterDomainValues.SimulatedMaterialCategoryMap, StringComparison.Ordinal))
                {
                    return NonEmpty(options.SimulatedMapSubCategories, ArchiveRegisterDomainValues.SimulatedMapSubCategories);
                }

                if (string.Equals(category, ArchiveRegisterDomainValues.SimulatedMaterialCategoryText, StringComparison.Ordinal))
                {
                    return NonEmpty(options.SimulatedTextSubCategories, ArchiveRegisterDomainValues.SimulatedTextSubCategories);
                }
            }

            return Array.Empty<string>();
        }

        /// <summary>
        /// 资料类型变更后解析子类：仍在新列表中则保留；否则电子走直办默认，模拟取列表首项。
        /// </summary>
        public static string PickSubCategory(
            string? mediaKind,
            string? materialCategory,
            IReadOnlyList<string> options,
            string? current)
        {
            ArgumentNullException.ThrowIfNull(options);
            if (IsElectronic(mediaKind))
            {
                return ArchiveRegisterDomainValues.PickElectronicSubCategory(materialCategory, options, current);
            }

            string captured = current?.Trim() ?? string.Empty;
            string? matched = options.FirstOrDefault(option =>
                string.Equals(option, captured, StringComparison.Ordinal));
            return matched ?? options.FirstOrDefault() ?? string.Empty;
        }

        /// <summary>把录入值规范成域值列表中的原文。对不上时返回 null。</summary>
        public static string? Canonical(string? value, IReadOnlyList<string> options)
        {
            ArgumentNullException.ThrowIfNull(options);
            string trimmed = value?.Trim() ?? string.Empty;
            if (trimmed.Length == 0)
            {
                return null;
            }

            return options.FirstOrDefault(option =>
                string.Equals(option, trimmed, StringComparison.OrdinalIgnoreCase));
        }

        private static IReadOnlyList<string> NonEmpty(IReadOnlyList<string>? primary, IReadOnlyList<string> fallback)
        {
            if (primary != null && primary.Count > 0)
            {
                return primary;
            }

            return fallback;
        }
    }
}
