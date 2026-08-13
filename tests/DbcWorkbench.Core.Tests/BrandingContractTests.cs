using System.Reflection;

namespace DbcWorkbench.Core.Test;

public sealed class BrandingContractTests
{
    [Test]
    public void CoreAssembly_UsesWorkbenchIdentity()
    {
        Assert.That(typeof(DbcComparer).Assembly.GetName().Name, Is.EqualTo("DbcWorkbench.Core"));
    }

    [Test]
    public void CliAssembly_UsesWorkbenchIdentity()
    {
        string configuration = typeof(BrandingContractTests).Assembly
            .GetCustomAttributes<System.Reflection.AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "BuildConfiguration").Value!;
        DirectoryInfo? root = new(TestContext.CurrentContext.TestDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "DBCWorkbench.sln")))
            root = root.Parent;
        Assert.That(root, Is.Not.Null, "Cannot locate DBCWorkbench.sln from the test output directory.");

        string cliAssembly = Path.Combine(
            root!.FullName, "src", "DbcWorkbench.Cli", "bin", configuration, "net8.0", "DbcWorkbench.Cli.dll");
        Assert.That(System.Reflection.AssemblyName.GetAssemblyName(cliAssembly).Name,
            Is.EqualTo("DbcWorkbench.Cli"));
    }
}
