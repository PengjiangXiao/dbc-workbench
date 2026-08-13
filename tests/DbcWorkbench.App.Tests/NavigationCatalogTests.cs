using DbcWorkbench.App.Presentation;

namespace DbcWorkbench.App.Test;

public sealed class NavigationCatalogTests
{
    [Test]
    public void All_ContainsThreeIndependentFileMaintenanceEntries()
    {
        Assert.That(NavigationCatalog.All.Select(item => item.Id), Is.EqualTo(new[]
        {
            "editor", "decoder", "diff", "check", "cgen", "export", "conversion", "merge", "encoding",
        }));
        Assert.Multiple(() =>
        {
            Assert.That(NavigationCatalog.All, Has.Count.EqualTo(9));
            Assert.That(NavigationCatalog.All.Select(item => item.Title), Does.Contain("文件转换"));
            Assert.That(NavigationCatalog.All.Select(item => item.Title), Does.Contain("DBC 合并"));
            Assert.That(NavigationCatalog.All.Select(item => item.Title), Does.Contain("编码转换"));
            Assert.That(NavigationCatalog.All.Select(item => item.Id), Does.Not.Contain("maintenance"));
        });
    }
}
