using DocMgr.Models.YearlyArchive;
using DocMgr.Services.YearlyArchive;

namespace DocMgr.Tests;

public class StockDirectClassificationMaintenanceSupportTests
{
    private static ArchiveRegisterPageDomainOptions Options() => new()
    {
        ElectronicMaterialCategories =
        [
            ArchiveRegisterDomainValues.ElectronicMaterialCategoryDocument,
            ArchiveRegisterDomainValues.ElectronicMaterialCategoryData,
            ArchiveRegisterDomainValues.ElectronicMaterialCategorySoftware
        ],
        ElectronicDocumentSubCategories = ["原始文档", "最终文档"],
        ElectronicDataSubCategories = ["过程数据", ArchiveRegisterDomainValues.DefaultStockDirectSubCategory],
        ElectronicSoftwareSubCategories = ["工具软件"],
        SimulatedMaterialCategories = ArchiveRegisterDomainValues.SimulatedMaterialCategories,
        SimulatedTextSubCategories = ArchiveRegisterDomainValues.SimulatedTextSubCategories,
        SimulatedMapSubCategories = ArchiveRegisterDomainValues.SimulatedMapSubCategories
    };

    [Fact]
    public void 电子数据类保留仍匹配的子类()
    {
        IReadOnlyList<string> options = StockDirectClassificationMaintenanceSupport.ResolveSubCategoryOptions(
            ArchiveRegisterDomainValues.MediaKindElectronic,
            ArchiveRegisterDomainValues.ElectronicMaterialCategoryData,
            Options());

        string picked = StockDirectClassificationMaintenanceSupport.PickSubCategory(
            ArchiveRegisterDomainValues.MediaKindElectronic,
            ArchiveRegisterDomainValues.ElectronicMaterialCategoryData,
            options,
            ArchiveRegisterDomainValues.DefaultStockDirectSubCategory);

        Assert.Equal(ArchiveRegisterDomainValues.DefaultStockDirectSubCategory, picked);
    }

    [Fact]
    public void 电子数据类对不上时改为最终成果数据()
    {
        IReadOnlyList<string> options = StockDirectClassificationMaintenanceSupport.ResolveSubCategoryOptions(
            ArchiveRegisterDomainValues.MediaKindElectronic,
            ArchiveRegisterDomainValues.ElectronicMaterialCategoryData,
            Options());

        string picked = StockDirectClassificationMaintenanceSupport.PickSubCategory(
            ArchiveRegisterDomainValues.MediaKindElectronic,
            ArchiveRegisterDomainValues.ElectronicMaterialCategoryData,
            options,
            ArchiveRegisterDomainValues.SimulatedSubCategoryPlanningDesign);

        Assert.Equal(ArchiveRegisterDomainValues.DefaultStockDirectSubCategory, picked);
    }

    [Fact]
    public void 电子文档类对不上时取列表首项()
    {
        IReadOnlyList<string> options = StockDirectClassificationMaintenanceSupport.ResolveSubCategoryOptions(
            ArchiveRegisterDomainValues.MediaKindElectronic,
            ArchiveRegisterDomainValues.ElectronicMaterialCategoryDocument,
            Options());

        string picked = StockDirectClassificationMaintenanceSupport.PickSubCategory(
            ArchiveRegisterDomainValues.MediaKindElectronic,
            ArchiveRegisterDomainValues.ElectronicMaterialCategoryDocument,
            options,
            "过程数据");

        Assert.Equal("原始文档", picked);
    }

    [Fact]
    public void 模拟图件类对不上时取列表首项()
    {
        IReadOnlyList<string> options = StockDirectClassificationMaintenanceSupport.ResolveSubCategoryOptions(
            ArchiveRegisterDomainValues.MediaKindSimulated,
            ArchiveRegisterDomainValues.SimulatedMaterialCategoryMap,
            Options());

        string picked = StockDirectClassificationMaintenanceSupport.PickSubCategory(
            ArchiveRegisterDomainValues.MediaKindSimulated,
            ArchiveRegisterDomainValues.SimulatedMaterialCategoryMap,
            options,
            ArchiveRegisterDomainValues.SimulatedSubCategoryPlanningDesign);

        Assert.Equal(ArchiveRegisterDomainValues.SimulatedSubCategoryOriginalMap, picked);
    }

    [Fact]
    public void 规范值取域值原文()
    {
        IReadOnlyList<string> categories = StockDirectClassificationMaintenanceSupport.ResolveMaterialCategoryOptions(
            ArchiveRegisterDomainValues.MediaKindElectronic,
            Options());

        Assert.Equal(
            ArchiveRegisterDomainValues.ElectronicMaterialCategoryData,
            StockDirectClassificationMaintenanceSupport.Canonical(" 数据类 ", categories));
        Assert.Null(StockDirectClassificationMaintenanceSupport.Canonical("文本类", categories));
    }
}
