using DbcWorkbench.Core;
using DbcWorkbench.Core.Checks;
using DbcWorkbench.Core.CodeGen;
using DbcWorkbench.Core.Export;
using DbcWorkbench.Core.Maintenance;
using DbcWorkbench.Core.Reporters;
using EasyDbc.Generators;
using EasyDbc.Models;
using EasyDbc.Observers;
using EasyDbc.Parsers;
using EasyUDE;

// Windows 控制台默认 GBK，输出 UTF-8 会乱码；尝试切 UTF-8（重定向等场景失败则忽略）。
try
{
    Console.OutputEncoding = System.Text.Encoding.UTF8;
    Console.SetError(new StreamWriter(Console.OpenStandardError(), new System.Text.UTF8Encoding(false))
    {
        AutoFlush = true,
    });
}
catch { /* 忽略 */ }

// 子命令入口：dbc-workbench <diff|check|gen-c|export> ...
// 兼容：直接给两个 .dbc（无子命令）时默认当作 diff。
// 退出码：0=正常/无破坏性；2=有破坏性变更或体检 Error；1=参数/运行错误。

try
{
    return Dispatch(args);
}
catch (Exception ex)
{
    return Fail($"运行失败：{ex.Message}");
}

static int Dispatch(string[] arguments)
{
    if (arguments.Length == 0 || arguments[0] is "-h" or "--help")
    {
        PrintTopUsage();
        return arguments.Length == 0 ? 1 : 0;
    }

    string cmd = arguments[0];
    string[] rest = arguments.Skip(1).ToArray();
    return cmd switch
    {
        "diff" => RunDiff(rest),
        "check" => RunCheck(rest),
        "gen-c" => RunGenC(rest),
        "export" => RunExport(rest),
        "excel-import" => RunExcelImport(rest),
        "excel-export" => RunExcelExport(rest),
        "merge" => RunMerge(rest),
        "convert" => RunConvert(rest),
        _ when File.Exists(cmd) && cmd.EndsWith(".dbc", StringComparison.OrdinalIgnoreCase) => RunDiff(arguments),
        _ => Fail($"未知子命令：{cmd}（可用：diff / check / gen-c / export / excel-import / excel-export / merge / convert，或 -h 看帮助）"),
    };
}

// ============ diff 子命令 ============
static int RunDiff(string[] a)
{
    if (a.Length < 2)
    {
        Console.Error.WriteLine("用法：dbc-workbench diff <旧.dbc> <新.dbc> [--md 报告.md] [--xlsx 报告.xlsx] [--no-expand]");
        return 1;
    }

    string baselinePath = a[0];
    string revisedPath = a[1];
    string? mdPath = null;
    string? xlsxPath = null;
    bool expandAdded = true;

    for (int i = 2; i < a.Length; i++)
    {
        switch (a[i])
        {
            case "--md":
                if (i + 1 >= a.Length) return Fail("--md 后缺少输出路径");
                mdPath = a[++i];
                break;
            case "--xlsx":
                if (i + 1 >= a.Length) return Fail("--xlsx 后缺少输出路径");
                xlsxPath = a[++i];
                break;
            case "--no-expand":
                expandAdded = false;
                break;
            default:
                return Fail($"未知参数：{a[i]}");
        }
    }

    if (!File.Exists(baselinePath)) return Fail($"找不到旧版文件：{baselinePath}");
    if (!File.Exists(revisedPath)) return Fail($"找不到新版文件：{revisedPath}");

    DbcDiff diff;
    try
    {
        var baseline = ParseDbcStrict(baselinePath);
        var revised = ParseDbcStrict(revisedPath);
        diff = DbcComparer.Compare(baseline, revised);
    }
    catch (Exception ex)
    {
        return Fail($"解析/对比出错：{ex.Message}");
    }

    string baselineName = Path.GetFileName(baselinePath);
    string revisedName = Path.GetFileName(revisedPath);

    var md = new MarkdownDiffReporter(expandAdded);
    if (mdPath == null && xlsxPath == null)
    {
        Console.WriteLine(md.Render(diff, baselineName, revisedName));
    }
    else
    {
        if (mdPath != null)
        {
            md.WriteToFile(diff, mdPath, baselineName, revisedName);
            Console.WriteLine($"已生成 Markdown 报告：{mdPath}");
        }
        if (xlsxPath != null)
        {
            new ExcelDiffReporter(expandAdded).WriteToFile(diff, xlsxPath, baselineName, revisedName);
            Console.WriteLine($"已生成 Excel 报告：{xlsxPath}");
        }
    }

    var s = diff.Summary;
    Console.WriteLine();
    Console.WriteLine($"汇总：报文 +{s.MessagesAdded}/-{s.MessagesRemoved}/~{s.MessagesModified}/重命名{s.MessagesRenamed}，" +
                      $"信号 +{s.SignalsAdded}/-{s.SignalsRemoved}/~{s.SignalsModified}，" +
                      $"节点 +{s.NodesAdded}/-{s.NodesRemoved}");
    if (s.CorruptedComments > 0)
        Console.WriteLine($"📄 检测到 {s.CorruptedComments} 处注释编码损坏（源文件问题，非本工具）");
    if (s.BreakingChanges > 0)
    {
        Console.WriteLine($"⚠️ 破坏性变更 {s.BreakingChanges} 条");
        return 2;
    }
    Console.WriteLine("✅ 未检测到破坏性变更");
    return 0;
}

// ============ check 子命令 ============
static int RunCheck(string[] a)
{
    if (a.Length < 1)
    {
        Console.Error.WriteLine("用法：dbc-workbench check <dbc> [--md 报告.md]");
        return 1;
    }
    string dbcPath = a[0];
    string? mdPath = null;
    for (int i = 1; i < a.Length; i++)
    {
        if (a[i] == "--md")
        {
            if (i + 1 >= a.Length) return Fail("--md 后缺少输出路径");
            mdPath = a[++i];
        }
        else return Fail($"未知参数：{a[i]}");
    }
    if (!File.Exists(dbcPath)) return Fail($"找不到文件：{dbcPath}");

    CheckReport report;
    try
    {
        var dbc = ParseDbcStrict(dbcPath);
        report = DbcChecker.Check(dbc);
    }
    catch (Exception ex)
    {
        return Fail($"解析/体检出错：{ex.Message}");
    }

    string name = Path.GetFileName(dbcPath);
    if (mdPath != null)
    {
        File.WriteAllText(mdPath, CheckReporter.RenderMarkdown(report, name), new System.Text.UTF8Encoding(false));
        Console.WriteLine($"已生成体检报告：{mdPath}");
    }
    else
    {
        Console.WriteLine(CheckReporter.RenderMarkdown(report, name));
    }

    Console.WriteLine($"体检：Error {report.ErrorCount} / Warning {report.WarningCount}");
    return report.ErrorCount > 0 ? 2 : 0;
}

// ============ gen-c 子命令 ============
static int RunGenC(string[] a)
{
    if (a.Length < 1)
    {
        Console.Error.WriteLine("用法：dbc-workbench gen-c <dbc> [--out 目录] [--no-phys] [--node 节点名] [--enums] [--init] [--e2e]");
        return 1;
    }
    string dbcPath = a[0];
    string outDir = ".";
    bool includePhys = true;
    string? targetNode = null;
    bool includeEnums = false;
    bool includeInit = false;
    bool includeE2E = false;
    for (int i = 1; i < a.Length; i++)
    {
        switch (a[i])
        {
            case "--out":
                if (i + 1 >= a.Length) return Fail("--out 后缺少目录");
                outDir = a[++i];
                break;
            case "--no-phys":
                includePhys = false;
                break;
            case "--node":
                if (i + 1 >= a.Length) return Fail("--node 后缺少节点名");
                targetNode = a[++i];
                break;
            case "--enums":
                includeEnums = true;
                break;
            case "--init":
                includeInit = true;
                break;
            case "--e2e":
                includeE2E = true;
                break;
            default:
                return Fail($"未知参数：{a[i]}");
        }
    }
    if (!File.Exists(dbcPath)) return Fail($"找不到文件：{dbcPath}");

    string code;
    try
    {
        var dbc = ParseDbcStrict(dbcPath);
        code = CGenerator.Generate(dbc, Path.GetFileName(dbcPath), new CGeneratorOptions
        {
            IncludePhysical = includePhys,
            TargetNode = targetNode,
            IncludeValueTableEnums = includeEnums,
            IncludeInitHelpers = includeInit,
            IncludeE2EHooks = includeE2E,
        });
    }
    catch (Exception ex)
    {
        return Fail($"解析/生成出错：{ex.Message}");
    }

    Directory.CreateDirectory(outDir);
    string suffix = string.IsNullOrWhiteSpace(targetNode) ? string.Empty : $"_{targetNode.Trim()}";
    string outPath = Path.Combine(outDir, Path.GetFileNameWithoutExtension(dbcPath) + suffix + ".h");
    File.WriteAllText(outPath, code, new System.Text.UTF8Encoding(false));
    Console.WriteLine($"已生成 C 头文件：{outPath}");
    return 0;
}

// ============ export 子命令 ============
static int RunExport(string[] a)
{
    if (a.Length < 1)
    {
        Console.Error.WriteLine("用法：dbc-workbench export <dbc> [--md 报告.md] [--node 节点名]");
        Console.Error.WriteLine("  不指定 --node → 矩阵总览；指定 --node → 该节点 Tx/Rx 视角");
        return 1;
    }
    string dbcPath = a[0];
    string? mdPath = null;
    string? node = null;
    for (int i = 1; i < a.Length; i++)
    {
        switch (a[i])
        {
            case "--md":
                if (i + 1 >= a.Length) return Fail("--md 后缺少输出路径");
                mdPath = a[++i];
                break;
            case "--node":
                if (i + 1 >= a.Length) return Fail("--node 后缺少节点名");
                node = a[++i];
                break;
            default:
                return Fail($"未知参数：{a[i]}");
        }
    }
    if (!File.Exists(dbcPath)) return Fail($"找不到文件：{dbcPath}");

    string content;
    try
    {
        var dbc = ParseDbcStrict(dbcPath);
        string name = Path.GetFileName(dbcPath);
        content = node == null
            ? MatrixMarkdownExporter.Export(dbc, name)
            : NodeViewExporter.Export(dbc, node, name);
    }
    catch (Exception ex)
    {
        return Fail($"解析/导出出错：{ex.Message}");
    }

    if (mdPath != null)
    {
        File.WriteAllText(mdPath, content, new System.Text.UTF8Encoding(false));
        Console.WriteLine($"已生成导出：{mdPath}");
    }
    else
    {
        Console.WriteLine(content);
    }
    return 0;
}

// ============ maintenance 子命令 ============
static int RunExcelImport(string[] a)
{
    const string usage =
        "用法：dbc-workbench excel-import <xlsx> --out <dbc> " +
        "[--encoding auto|UTF_8|UTF-8|GB18030|GBK]";
    if (!TryParseExcelImportArguments(
            a,
            usage,
            out string inputPath,
            out string outputPath,
            out EasyUDE.TargetEncoding? outputEncoding,
            out int errorCode))
    {
        return errorCode;
    }
    inputPath = Path.GetFullPath(inputPath);
    outputPath = Path.GetFullPath(outputPath);
    if (PathsEqual(inputPath, outputPath)) return Fail("输入路径和输出路径必须不同。");
    if (!HasExtension(inputPath, ".xlsx", ".xls"))
        return Fail("Excel 导入的源文件扩展名必须是 .xlsx 或 .xls。");
    if (!HasExtension(outputPath, ".dbc"))
        return Fail("Excel 导入的目标文件扩展名必须是 .dbc。");
    if (!File.Exists(inputPath)) return Fail($"未找到输入文件：{inputPath}");

    try
    {
        FileConversionResult result = new FileConversionService().ConvertExcelToDbc(
            inputPath,
            outputPath,
            outputEncoding);
        Console.WriteLine($"Excel 工作簿已导入：{outputPath}（编码：{result.OutputEncoding}）");
        return 0;
    }
    catch (Exception ex)
    {
        return Fail($"Excel 导入失败：{ex.Message}");
    }
}

static bool TryParseExcelImportArguments(
    string[] arguments,
    string usage,
    out string inputPath,
    out string outputPath,
    out EasyUDE.TargetEncoding? outputEncoding,
    out int errorCode)
{
    inputPath = string.Empty;
    outputPath = string.Empty;
    outputEncoding = null;
    errorCode = 1;
    if (arguments.Length == 0)
    {
        Console.Error.WriteLine(usage);
        return false;
    }

    inputPath = arguments[0];
    string? parsedOutput = null;
    string? encodingName = null;
    for (int i = 1; i < arguments.Length; i++)
    {
        switch (arguments[i])
        {
            case "--out":
                if (parsedOutput is not null)
                {
                    errorCode = Fail("参数 --out 不能重复。");
                    return false;
                }
                if (HasMissingOptionValue(arguments, i))
                {
                    errorCode = Fail("参数 --out 后必须提供目标 DBC 路径。");
                    return false;
                }
                parsedOutput = arguments[++i];
                break;
            case "--encoding":
                if (encodingName is not null)
                {
                    errorCode = Fail("参数 --encoding 不能重复。");
                    return false;
                }
                if (HasMissingOptionValue(arguments, i))
                {
                    errorCode = Fail("参数 --encoding 后必须提供编码名称。");
                    return false;
                }
                encodingName = arguments[++i];
                break;
            default:
                errorCode = Fail($"未知参数：{arguments[i]}");
                return false;
        }
    }

    if (parsedOutput is null)
    {
        errorCode = Fail($"缺少必需参数 --out。{usage}");
        return false;
    }

    if (encodingName is not null && string.IsNullOrWhiteSpace(encodingName))
    {
        errorCode = Fail("参数 --encoding 后必须提供非空编码名称。");
        return false;
    }

    if (encodingName is not null
        && !string.Equals(encodingName, "auto", StringComparison.OrdinalIgnoreCase))
    {
        if (!EncodingCatalog.TryResolve(encodingName, out EasyUDE.TargetEncoding resolved))
        {
            errorCode = Fail($"未知输出编码：{encodingName}。");
            return false;
        }

        EncodingOption? option = EncodingCatalog.Options.FirstOrDefault(item => item.Value.Equals(resolved));
        if (option is null || !option.IsSupported)
        {
            string reason = option?.UnsupportedReason ?? "当前运行环境不支持该编码。";
            errorCode = Fail($"输出编码 {encodingName} 不支持：{reason}");
            return false;
        }

        if (resolved is not EasyUDE.TargetEncoding.UTF_8
            and not EasyUDE.TargetEncoding.GB18030
            and not EasyUDE.TargetEncoding.GBK)
        {
            errorCode = Fail(
                $"excel-import 不支持输出编码 {encodingName}；" +
                "可用值：auto、UTF_8、UTF-8、GB18030、GBK。");
            return false;
        }
        outputEncoding = resolved;
    }

    outputPath = parsedOutput;
    errorCode = 0;
    return true;
}

static int RunExcelExport(string[] a)
{
    const string usage = "用法：dbc-workbench excel-export <dbc> --out <xlsx>";
    if (!TryParseInputAndOutput(a, usage, out string inputPath, out string outputPath, out int errorCode))
    {
        return errorCode;
    }
    inputPath = Path.GetFullPath(inputPath);
    outputPath = Path.GetFullPath(outputPath);
    if (PathsEqual(inputPath, outputPath)) return Fail("输入路径和输出路径必须不同。");
    if (!HasExtension(inputPath, ".dbc"))
        return Fail("Excel 导出的源文件扩展名必须是 .dbc。");
    if (!HasExtension(outputPath, ".xlsx", ".xls"))
        return Fail("Excel 导出的目标文件扩展名必须是 .xlsx 或 .xls。");
    if (!File.Exists(inputPath)) return Fail($"未找到输入文件：{inputPath}");

    try
    {
        FileConversionResult result = new FileConversionService().ConvertDbcToExcel(inputPath, outputPath);
        string detectedEncoding = result.SourceEncoding is null
            ? string.Empty
            : $"（源 DBC 编码：{EncodingCatalog.GetDisplayName(Enum.Parse<EasyUDE.TargetEncoding>(result.SourceEncoding))}）";
        Console.WriteLine($"Excel 工作簿已导出：{outputPath}{detectedEncoding}");
        return 0;
    }
    catch (Exception ex)
    {
        return Fail($"Excel 导出失败：{ex.Message}");
    }
}

static int RunMerge(string[] a)
{
    const string usage = "Usage: dbc-workbench merge <a.dbc> <b.dbc> [...] --out <merged.dbc>";
    if (a.Length == 0)
    {
        Console.Error.WriteLine(usage);
        return 1;
    }

    var inputPaths = new List<string>();
    string? outputPath = null;
    for (int i = 0; i < a.Length; i++)
    {
        if (a[i] == "--out")
        {
            if (outputPath is not null) return Fail("Duplicate argument: --out");
            if (i + 1 >= a.Length) return Fail("--out requires an output path");
            outputPath = a[++i];
        }
        else if (a[i].StartsWith("--", StringComparison.Ordinal))
        {
            return Fail($"Unknown argument: {a[i]}");
        }
        else if (outputPath is not null)
        {
            return Fail($"Unknown argument: {a[i]}");
        }
        else
        {
            inputPaths.Add(a[i]);
        }
    }

    if (inputPaths.Count < 2) return Fail($"DBC merge requires at least two inputs. {usage}");
    if (outputPath is null) return Fail($"Missing required argument: --out. {usage}");
    inputPaths = inputPaths.Select(Path.GetFullPath).ToList();
    outputPath = Path.GetFullPath(outputPath);
    if (inputPaths.Any(inputPath => PathsEqual(inputPath, outputPath)))
        return Fail("Merge output path must differ from every input path.");
    string? invalidInputExtension = inputPaths.FirstOrDefault(path => !HasExtension(path, ".dbc"));
    if (invalidInputExtension is not null)
        return Fail($"DBC merge input extension must be .dbc: {invalidInputExtension}");
    if (!HasExtension(outputPath, ".dbc"))
        return Fail("DBC merge output extension must be .dbc.");
    string? missingInput = inputPaths.FirstOrDefault(path => !File.Exists(path));
    if (missingInput is not null) return Fail($"Input file not found: {missingInput}");

    try
    {
        var service = new MaintenanceService();
        MergeInput[] inputs = inputPaths
            .Select(path => new MergeInput(path, ParseDbcStrict(path)))
            .ToArray();
        MergeAnalysis analysis = service.AnalyzeMerge(inputs);
        WriteMergeConflictSummary(analysis.Conflicts);
        if (analysis.HasBlockingConflicts)
        {
            return Fail("Merge stopped because blocking conflicts must be resolved.");
        }

        MergeResult result = service.Merge(inputs);
        WriteDbcAtomically(result.Dbc, outputPath);
        Console.WriteLine($"Merged {inputPaths.Count} DBC files: {outputPath}");
        return 0;
    }
    catch (Exception ex)
    {
        return Fail($"DBC merge failed: {ex.Message}");
    }
}

static int RunConvert(string[] a)
{
    const string usage = "Usage: dbc-workbench convert <dbc> --encoding <name> --out <converted.dbc>";
    if (a.Length == 0)
    {
        Console.Error.WriteLine(usage);
        return 1;
    }

    string inputPath = a[0];
    string? encodingName = null;
    string? outputPath = null;
    for (int i = 1; i < a.Length; i++)
    {
        switch (a[i])
        {
            case "--encoding":
                if (encodingName is not null) return Fail("Duplicate argument: --encoding");
                if (i + 1 >= a.Length) return Fail("--encoding requires a name");
                encodingName = a[++i];
                break;
            case "--out":
                if (outputPath is not null) return Fail("Duplicate argument: --out");
                if (i + 1 >= a.Length) return Fail("--out requires an output path");
                outputPath = a[++i];
                break;
            default:
                return Fail($"Unknown argument: {a[i]}");
        }
    }

    if (encodingName is null) return Fail($"Missing required argument: --encoding. {usage}");
    if (outputPath is null) return Fail($"Missing required argument: --out. {usage}");
    inputPath = Path.GetFullPath(inputPath);
    outputPath = Path.GetFullPath(outputPath);
    if (PathsEqual(inputPath, outputPath)) return Fail("Input and output paths must differ.");
    if (!HasExtension(inputPath, ".dbc"))
        return Fail("Encoding conversion input extension must be .dbc.");
    if (!HasExtension(outputPath, ".dbc"))
        return Fail("Encoding conversion output extension must be .dbc.");
    if (!File.Exists(inputPath)) return Fail($"Input file not found: {inputPath}");

    EncodingOption? option = EncodingCatalog.Options.FirstOrDefault(item =>
        string.Equals(item.Value.ToString(), encodingName, StringComparison.OrdinalIgnoreCase)
        || string.Equals(item.DisplayName, encodingName, StringComparison.OrdinalIgnoreCase));
    if (option is null) return Fail($"Unknown encoding: {encodingName}");
    if (!option.IsSupported)
    {
        return Fail($"Encoding {option.Value} is not supported: {option.UnsupportedReason}");
    }

    try
    {
        new MaintenanceService().ConvertEncoding(inputPath, outputPath, option.Value);
        Console.WriteLine($"Converted DBC encoding to {option.DisplayName}: {outputPath}");
        return 0;
    }
    catch (Exception ex)
    {
        return Fail($"Encoding conversion failed: {ex.Message}");
    }
}

static bool TryParseInputAndOutput(
    string[] arguments,
    string usage,
    out string inputPath,
    out string outputPath,
    out int errorCode)
{
    inputPath = string.Empty;
    outputPath = string.Empty;
    errorCode = 1;
    if (arguments.Length == 0)
    {
        Console.Error.WriteLine(usage);
        return false;
    }

    inputPath = arguments[0];
    string? parsedOutput = null;
    for (int i = 1; i < arguments.Length; i++)
    {
        if (arguments[i] != "--out")
        {
            errorCode = Fail($"未知参数：{arguments[i]}");
            return false;
        }
        if (parsedOutput is not null)
        {
            errorCode = Fail("参数 --out 不能重复。");
            return false;
        }
        if (HasMissingOptionValue(arguments, i))
        {
            errorCode = Fail("参数 --out 后必须提供目标路径。");
            return false;
        }
        parsedOutput = arguments[++i];
    }

    if (parsedOutput is null)
    {
        errorCode = Fail($"缺少必需参数 --out。{usage}");
        return false;
    }
    outputPath = parsedOutput;
    errorCode = 0;
    return true;
}

static bool HasMissingOptionValue(string[] arguments, int optionIndex) =>
    optionIndex + 1 >= arguments.Length
    || arguments[optionIndex + 1].StartsWith("--", StringComparison.Ordinal);

static void WriteMergeConflictSummary(IReadOnlyList<MergeConflict> conflicts)
{
    if (conflicts.Count == 0) return;

    int blocking = conflicts.Count(conflict => conflict.IsBlocking);
    Console.Error.WriteLine($"Merge conflicts: {conflicts.Count} total, {blocking} blocking.");
    foreach (MergeConflict conflict in conflicts)
    {
        Console.Error.WriteLine(
            $"  {conflict.Kind}: {conflict.Identity} ({conflict.FirstSourceName} -> {conflict.ConflictingSourceName})"
            + (conflict.IsBlocking ? " [blocking]" : string.Empty));
    }
}

static void WriteDbcAtomically(Dbc dbc, string path)
{
    string targetPath = Path.GetFullPath(path);
    string? directory = Path.GetDirectoryName(targetPath);
    if (directory is null) throw new ArgumentException("The output path must include a directory.", nameof(path));

    string temporaryPath = Path.Combine(
        directory,
        $".{Path.GetFileNameWithoutExtension(targetPath)}.{Guid.NewGuid():N}.tmp.dbc");
    Exception? primaryException = null;
    try
    {
        DbcGenerator.WriteToFile(dbc, temporaryPath);
        ParseDbcStrict(temporaryPath);
        File.Move(temporaryPath, targetPath, overwrite: true);
    }
    catch (Exception exception)
    {
        primaryException = exception;
        throw;
    }
    finally
    {
        TryDeleteTemporaryFile(temporaryPath, primaryException is not null);
    }
}

static bool PathsEqual(string firstPath, string secondPath)
    => string.Equals(
        Path.GetFullPath(firstPath),
        Path.GetFullPath(secondPath),
        StringComparison.OrdinalIgnoreCase);

static bool HasExtension(string path, params string[] allowedExtensions)
{
    string extension = Path.GetExtension(path);
    return allowedExtensions.Any(allowed =>
        string.Equals(extension, allowed, StringComparison.OrdinalIgnoreCase));
}

static void TryDeleteTemporaryFile(string path, bool suppressFailure)
{
    try
    {
        if (File.Exists(path)) File.Delete(path);
    }
    catch when (suppressFailure)
    {
    }
}

static int Fail(string message)
{
    Console.Error.WriteLine($"错误：{message}");
    return 1;
}

static Dbc ParseDbcStrict(string path)
{
    return DbcWorkbench.Core.Maintenance.StrictDbcParser.ParsePath(path);
}

static void PrintTopUsage()
{
    Console.WriteLine("DBC Workbench —— DBC 文件工具集（离线，不碰总线硬件）");
    Console.WriteLine();
    Console.WriteLine("用法：dbc-workbench <子命令> [参数]");
    Console.WriteLine();
    Console.WriteLine("子命令：");
    Console.WriteLine("  diff    <旧.dbc> <新.dbc> [--md p] [--xlsx p] [--no-expand]   版本语义对比");
    Console.WriteLine("  check   <dbc> [--md p]                                        DBC 体检/DRC");
    Console.WriteLine("  gen-c   <dbc> [--out dir] [--no-phys] [--node ECU] [--enums] [--init] [--e2e]  DBC→C 代码生成");
    Console.WriteLine("  export  <dbc> [--md p] [--node 名]                            单文件导出");
    Console.WriteLine("  excel-import <xlsx> --out <dbc> [--encoding auto|UTF_8|UTF-8|GB18030|GBK]");
    Console.WriteLine("  excel-export <dbc> --out <xlsx>                               DBC→Excel");
    Console.WriteLine("  merge   <a.dbc> <b.dbc> [...] --out <merged.dbc>              合并 DBC");
    Console.WriteLine("  convert <dbc> --encoding <name> --out <converted.dbc>          转换 DBC 编码");
    Console.WriteLine();
    Console.WriteLine("兼容：dbc-workbench <旧.dbc> <新.dbc> ... 等价于 dbc-workbench diff ...");
}
