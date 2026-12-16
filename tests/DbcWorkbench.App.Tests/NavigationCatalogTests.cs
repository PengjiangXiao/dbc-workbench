using DbcWorkbench.App.Presentation;

namespace DbcWorkbench.App.Test;

public sealed class NavigationCatalogTests
{
    [Test]
    public void All_ContainsThreeIndependentFileMaintenanceEntriesAndMilestone2Pages()
    {
        Assert.That(NavigationCatalog.All.Select(item => item.Id), Is.EqualTo(new[]
        {
            "editor", "decoder", "diff", "check", "cgen", "export", "conversion", "merge", "encoding",
            "analysis", "logreplay",
        }));
        Assert.Multiple(() =>
        {
            Assert.That(NavigationCatalog.All, Has.Count.EqualTo(11));
            Assert.That(NavigationCatalog.All.Select(item => item.Title), Does.Contain("文件转换"));
            Assert.That(NavigationCatalog.All.Select(item => item.Title), Does.Contain("DBC 合并"));
            Assert.That(NavigationCatalog.All.Select(item => item.Title), Does.Contain("编码转换"));
            Assert.That(NavigationCatalog.All.Select(item => item.Title), Does.Contain("总线与拓扑"));
            Assert.That(NavigationCatalog.All.Select(item => item.Title), Does.Contain("日志回放"));
            Assert.That(NavigationCatalog.All.Select(item => item.Id), Does.Not.Contain("maintenance"));
        });
    }
}
