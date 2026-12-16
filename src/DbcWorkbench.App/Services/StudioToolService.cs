using System.IO;
using DbcWorkbench.Core;
using DbcWorkbench.Core.Checks;
using DbcWorkbench.Core.CodeGen;
using DbcWorkbench.Core.Export;

namespace DbcWorkbench.App.Services;

public sealed class StudioToolService
{
    public DbcDiff Compare(string baselinePath, string revisedPath)
    {
        var baseline = DbcFileLoader.Load(baselinePath);
        var revised = DbcFileLoader.Load(revisedPath);
        return DbcComparer.Compare(baseline, revised);
    }

    public CheckReport Check(string path) => DbcChecker.Check(DbcFileLoader.Load(path));

    public string GenerateC(string path, bool includePhysical)
        => GenerateC(path, new CGeneratorOptions { IncludePhysical = includePhysical });

    public string GenerateC(string path, CGeneratorOptions options)
    {
        var dbc = DbcFileLoader.Load(path);
        return CGenerator.Generate(dbc, Path.GetFileName(path), options);
    }

    public string GenerateC(EasyDbc.Models.Dbc dbc, string dbcName, CGeneratorOptions options)
        => CGenerator.Generate(dbc, dbcName, options);

    public string Export(string path, string? nodeName)
    {
        var dbc = DbcFileLoader.Load(path);
        string name = Path.GetFileName(path);
        return string.IsNullOrWhiteSpace(nodeName)
            ? MatrixMarkdownExporter.Export(dbc, name)
            : NodeViewExporter.Export(dbc, nodeName.Trim(), name);
    }
}
