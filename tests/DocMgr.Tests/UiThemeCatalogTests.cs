using DocMgr.Models.Shared;
using Xunit;

namespace DocMgr.Tests;

public sealed class UiThemeCatalogTests
{
    [Fact]
    public void Normalize_UnknownOrEmpty_FallsBackToFogGray()
    {
        Assert.Equal(UiThemeKeys.FogGray, UiThemeCatalog.Normalize(null));
        Assert.Equal(UiThemeKeys.FogGray, UiThemeCatalog.Normalize(""));
        Assert.Equal(UiThemeKeys.FogGray, UiThemeCatalog.Normalize("Unknown"));
        Assert.Equal(UiThemeKeys.FogGray, UiThemeKeys.Default);
    }

    [Fact]
    public void Normalize_KnownKeys_ArePreserved()
    {
        Assert.Equal(UiThemeKeys.InkBlue, UiThemeCatalog.Normalize("InkBlue"));
        Assert.Equal(UiThemeKeys.PineGreen, UiThemeCatalog.Normalize(" PineGreen "));
        Assert.Equal(UiThemeKeys.WarmUmber, UiThemeCatalog.Normalize(UiThemeKeys.WarmUmber));
        Assert.Equal(UiThemeKeys.Graphite, UiThemeCatalog.Normalize("Graphite"));
        Assert.Equal(UiThemeKeys.Taupe, UiThemeCatalog.Normalize(" Taupe "));
    }

    [Fact]
    public void Options_ContainNamedSchemesIncludingNeutrals()
    {
        Assert.Equal(14, UiThemeCatalog.Options.Count);
        Assert.Contains(UiThemeCatalog.Options, item => item.Key == UiThemeKeys.SurveyTeal && item.DisplayName == "测绘青绿");
        Assert.Contains(UiThemeCatalog.Options, item => item.Key == UiThemeKeys.InkBlue && item.DisplayName == "墨蓝");
        Assert.Contains(UiThemeCatalog.Options, item => item.Key == UiThemeKeys.PineGreen && item.DisplayName == "松柏绿");
        Assert.Contains(UiThemeCatalog.Options, item => item.Key == UiThemeKeys.WarmUmber && item.DisplayName == "暖褐");
        Assert.Contains(UiThemeCatalog.Options, item => item.Key == UiThemeKeys.SlateGray && item.DisplayName == "青灰");
        Assert.Contains(UiThemeCatalog.Options, item => item.Key == UiThemeKeys.StoneGray && item.DisplayName == "岩灰");
        Assert.Contains(UiThemeCatalog.Options, item => item.Key == UiThemeKeys.Graphite && item.DisplayName == "石墨");
        Assert.Contains(UiThemeCatalog.Options, item => item.Key == UiThemeKeys.CoolGray && item.DisplayName == "冷灰");
        Assert.Contains(UiThemeCatalog.Options, item => item.Key == UiThemeKeys.WarmGray && item.DisplayName == "暖灰");
        Assert.Contains(UiThemeCatalog.Options, item => item.Key == UiThemeKeys.SteelGray && item.DisplayName == "钢灰");
        Assert.Contains(UiThemeCatalog.Options, item => item.Key == UiThemeKeys.FogGray && item.DisplayName == "雾灰");
        Assert.Contains(UiThemeCatalog.Options, item => item.Key == UiThemeKeys.SandGray && item.DisplayName == "砂灰");
        Assert.Contains(UiThemeCatalog.Options, item => item.Key == UiThemeKeys.OliveGray && item.DisplayName == "橄榄灰");
        Assert.Contains(UiThemeCatalog.Options, item => item.Key == UiThemeKeys.Taupe && item.DisplayName == "灰褐");
    }
}
