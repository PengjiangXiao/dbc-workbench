using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using DbcWorkbench.Core.Maintenance;
using EasyDbc.Models;
using EasyUDE;

namespace DbcWorkbench.Core.Test;

[NonParallelizable]
public sealed class CliMaintenanceTests
{
    private static readonly string Dotnet = ResolveDotnetHost();

    private static string ResolveDotnetHost()
    {
        foreach (string envVar in new[] { "DOTNET_HOST_PATH", "DBC_WORKBENCH_DOTNET" })
        {
            string? candidate = Environment.GetEnvironmentVariable(envVar);
            if (!string.IsNullOrWhiteSpace(candidate) && File.Exists(candidate))
                return candidate;
        }

        string? dotnetRoot = Environment.GetEnvironmentVariable("DOTNET_ROOT");
        if (!string.IsNullOrWhiteSpace(dotnetRoot))
        {
            string candidate = Path.Combine(dotnetRoot, OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet");
            if (File.Exists(candidate))
                return candidate;
        }

        string? processPath = Environment.ProcessPath;
        if (!string.IsNullOrWhiteSpace(processPath))
        {
            string fileName = Path.GetFileName(processPath);
            if (string.Equals(fileName, "dotnet.exe", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(fileName, "dotnet", StringComparison.OrdinalIgnoreCase))
            {
                return processPath;
            }
        }

        return "dotnet";
    }
    private static readonly string RepositoryRoot = FindRepositoryRoot();
    private static readonly string BuildConfiguration = GetBuildConfiguration();
    private static readonly string CliProject = Path.Combine(
        RepositoryRoot, "src", "DbcWorkbench.Cli", "DbcWorkbench.Cli.csproj");

    [TestCase(".xlsx")]
    [TestCase(".xls")]
    public void ExcelExport_AndExcelImport_ProcessRealFixtures(string workbookExtension)
    {
        using var fixture = new CliFixture();
        string source = fixture.WriteDbc("source.dbc", CreateDbcText(0x100, "SourceMessage", "Status"));
        string workbook = fixture.PathFor("matrix" + workbookExtension);
        string imported = fixture.PathFor("imported.dbc");

        CliResult exportResult = RunCli("excel-export", source, "--out", workbook);
        Assert.Multiple(() =>
        {
            Assert.That(exportResult.ExitCode, Is.EqualTo(0), exportResult.Stderr);
            Assert.That(File.Exists(workbook), Is.True);
        });

        CliResult importResult = RunCli(
            "excel-import", workbook, "--encoding", "auto", "--out", imported);
        Assert.Multiple(() =>
        {
            Assert.That(importResult.ExitCode, Is.EqualTo(0), importResult.Stderr);
            Assert.That(StrictDbcParser.ParsePath(imported).Messages.Single().Name, Is.EqualTo("SourceMessage"));
        });
    }

    [Test]
    public void ExcelExport_AndExcelImport_RestoreGb18030SourceEncoding()
    {
        using var fixture = new CliFixture();
        string source = fixture.PathFor("source-gb18030.dbc");
        string workbook = fixture.PathFor("matrix.xlsx");
        string imported = fixture.PathFor("imported-gb18030.dbc");
        string comment = string.Concat(Enumerable.Repeat("DCDC散热器温度；软件版本号；", 80));
        Encoding gb18030 = EncodingCatalog.GetStrictEncoding(TargetEncoding.GB18030);
        File.WriteAllText(
            source,
            CreateDbcText(0x100, "SourceMessage", "Status", comment),
            gb18030);

        CliResult exportResult = RunCli("excel-export", source, "--out", workbook);
        CliResult importResult = RunCli("excel-import", workbook, "--out", imported);

        Assert.Multiple(() =>
        {
            Assert.That(exportResult.ExitCode, Is.EqualTo(0), exportResult.Stderr);
            Assert.That(importResult.ExitCode, Is.EqualTo(0), importResult.Stderr);
            Assert.That(File.Exists(imported), Is.True, importResult.Stderr);
            Assert.That(importResult.Stdout, Does.Contain("编码：GB18030"));
        });

        string restored = gb18030.GetString(File.ReadAllBytes(imported));
        Assert.Multiple(() =>
        {
            Assert.That(restored, Does.Contain(comment));
            Assert.Throws<DecoderFallbackException>(() =>
                new UTF8Encoding(false, true).GetString(File.ReadAllBytes(imported)));
        });
    }

    [TestCase("UTF_8", TargetEncoding.UTF_8, "UTF-8")]
    [TestCase("UTF-8", TargetEncoding.UTF_8, "UTF-8")]
    [TestCase("GB18030", TargetEncoding.GB18030, "GB18030")]
    [TestCase("GBK", TargetEncoding.GBK, "GBK")]
    public void ExcelImport_ExplicitEncodingOverridesWorkbookMetadata(
        string argument,
        TargetEncoding expectedEncoding,
        string expectedDisplayName)
    {
        using var fixture = new CliFixture();
        string workbook = fixture.PathFor("matrix.xlsx");
        string imported = fixture.PathFor($"imported-{argument.Replace('-', '_')}.dbc");
        const string comment = "DCDC散热器温度；软件版本号";
        new MaintenanceService().ExportExcel(
            StrictDbcParser.ParseText(
                CreateDbcText(0x100, "SourceMessage", "Status", comment),
                "source.dbc"),
            workbook,
            "GB18030");

        CliResult importResult = RunCli(
            "excel-import", workbook, "--out", imported, "--encoding", argument);

        Assert.Multiple(() =>
        {
            Assert.That(importResult.ExitCode, Is.EqualTo(0), importResult.Stderr);
            Assert.That(importResult.Stdout, Does.Contain($"编码：{expectedDisplayName}"));
            Assert.That(File.Exists(imported), Is.True);
        });
        Assert.That(
            EncodingCatalog.GetStrictEncoding(expectedEncoding).GetString(File.ReadAllBytes(imported)),
            Does.Contain(comment));
    }

    [Test]
    public void ExcelImport_RejectsUnknownAndUnsupportedEncodingBeforeCreatingTarget()
    {
        using var fixture = new CliFixture();
        string workbook = fixture.PathFor("matrix.xlsx");
        new MaintenanceService().ExportExcel(
            StrictDbcParser.ParseText(
                CreateDbcText(0x100, "SourceMessage", "Status"),
                "source.dbc"),
            workbook);
        string unknownTarget = fixture.PathFor("unknown.dbc");
        string unsupportedTarget = fixture.PathFor("unsupported.dbc");
        string emptyTarget = fixture.PathFor("empty.dbc");

        CliResult unknown = RunCli(
            "excel-import", workbook, "--encoding", "NOT_AN_ENCODING", "--out", unknownTarget);
        CliResult unsupported = RunCli(
            "excel-import", workbook, "--encoding", "ISO_2022_CN", "--out", unsupportedTarget);
        CliResult empty = RunCli(
            "excel-import", workbook, "--encoding", string.Empty, "--out", emptyTarget);

        Assert.Multiple(() =>
        {
            Assert.That(unknown.ExitCode, Is.EqualTo(1));
            Assert.That(unknown.Stderr, Does.Contain("未知输出编码").And.Contain("NOT_AN_ENCODING"));
            Assert.That(unsupported.ExitCode, Is.EqualTo(1));
            Assert.That(unsupported.Stderr, Does.Contain("ISO_2022_CN").And.Contain("不支持"));
            Assert.That(empty.ExitCode, Is.EqualTo(1));
            Assert.That(empty.Stderr, Does.Contain("--encoding").And.Contain("非空"));
            Assert.That(File.Exists(unknownTarget), Is.False);
            Assert.That(File.Exists(unsupportedTarget), Is.False);
            Assert.That(File.Exists(emptyTarget), Is.False);
            Assert.That(TemporaryFiles(fixture), Is.Empty);
        });
    }

    [TestCase("--out", "--encoding", "UTF-8", "参数 --out 后必须提供目标 DBC 路径")]
    [TestCase("--encoding", "--out", "output.dbc", "参数 --encoding 后必须提供编码名称")]
    public void ExcelImport_OptionWithoutValueReportsTheMissingValue(
        string firstOption,
        string nextOption,
        string trailingValue,
        string expectedError)
    {
        using var fixture = new CliFixture();
        string workbook = fixture.PathFor("matrix.xlsx");

        CliResult result = RunCli(
            "excel-import", workbook, firstOption, nextOption, trailingValue);

        Assert.Multiple(() =>
        {
            Assert.That(result.ExitCode, Is.EqualTo(1));
            Assert.That(result.Stderr, Does.Contain(expectedError));
            Assert.That(result.Stderr, Does.Not.Contain("未知参数"));
            Assert.That(File.Exists(fixture.PathFor("output.dbc")), Is.False);
        });
    }

    [Test]
    public void Merge_ProcessesRealFixturesInInputOrder()
    {
        using var fixture = new CliFixture();
        string first = fixture.WriteDbc("first.dbc", CreateDbcText(0x100, "FirstMessage", "FirstSignal"));
        string second = fixture.WriteDbc("second.dbc", CreateDbcText(0x101, "SecondMessage", "SecondSignal"));
        string output = fixture.PathFor("merged.dbc");

        CliResult result = RunCli("merge", first, second, "--out", output);

        Assert.Multiple(() =>
        {
            Assert.That(result.ExitCode, Is.EqualTo(0), result.Stderr);
            Assert.That(
                StrictDbcParser.ParsePath(output).Messages.Select(message => message.Name),
                Is.EqualTo(new[] { "FirstMessage", "SecondMessage" }));
        });
    }

    [Test]
    public void Convert_ProcessesRealFixtureWithCatalogEncodingName()
    {
        using var fixture = new CliFixture();
        string source = fixture.WriteDbc(
            "source.dbc",
            CreateDbcText(0x100, "SourceMessage", "Status", "Chinese comment: \u4e2d\u6587"));
        string output = fixture.PathFor("converted.dbc");

        CliResult result = RunCli("convert", source, "--encoding", "GB18030", "--out", output);

        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        string convertedText = Encoding.GetEncoding("GB18030").GetString(File.ReadAllBytes(output));
        Assert.Multiple(() =>
        {
            Assert.That(result.ExitCode, Is.EqualTo(0), result.Stderr);
            Assert.That(convertedText, Does.Contain("\u4e2d\u6587"));
            Assert.That(StrictDbcParser.ParsePath(output).Messages.Single().Name, Is.EqualTo("SourceMessage"));
        });
    }

    [Test]
    public void Help_ListsEveryMaintenanceCommand()
    {
        CliResult result = RunCli("--help");

        Assert.Multiple(() =>
        {
            Assert.That(result.ExitCode, Is.EqualTo(0));
            Assert.That(result.Stdout, Does.Contain("excel-import"));
            Assert.That(result.Stdout, Does.Contain("excel-export"));
            Assert.That(result.Stdout, Does.Contain("merge"));
            Assert.That(result.Stdout, Does.Contain("convert"));
        });
    }

    [TestCase("excel-import")]
    [TestCase("excel-export")]
    [TestCase("merge")]
    [TestCase("convert")]
    public void MaintenanceCommand_MissingArgumentsReturnsOneAndUsage(string command)
    {
        CliResult result = RunCli(command);

        Assert.Multiple(() =>
        {
            Assert.That(result.ExitCode, Is.EqualTo(1));
            Assert.That(result.Stderr, Does.Contain(command));
            Assert.That(result.Stderr, Does.Contain(command.StartsWith("excel-") ? "用法：" : "Usage:"));
        });
    }

    [Test]
    public void Convert_RejectsUnknownAndExplicitlyUnsupportedEncoding()
    {
        using var fixture = new CliFixture();
        string source = fixture.WriteDbc("source.dbc", CreateDbcText(0x100, "Message", "Signal"));

        CliResult unknown = RunCli(
            "convert", source, "--encoding", "NOT_AN_ENCODING", "--out", fixture.PathFor("unknown.dbc"));
        CliResult unsupported = RunCli(
            "convert", source, "--encoding", "ISO_2022_CN", "--out", fixture.PathFor("unsupported.dbc"));

        Assert.Multiple(() =>
        {
            Assert.That(unknown.ExitCode, Is.EqualTo(1));
            Assert.That(unknown.Stderr, Does.Contain("Unknown encoding").And.Contain("NOT_AN_ENCODING"));
            Assert.That(unsupported.ExitCode, Is.EqualTo(1));
            Assert.That(unsupported.Stderr, Does.Contain("ISO_2022_CN").And.Contain("not supported"));
            Assert.That(File.Exists(fixture.PathFor("unknown.dbc")), Is.False);
            Assert.That(File.Exists(fixture.PathFor("unsupported.dbc")), Is.False);
        });
    }

    [Test]
    public void Convert_RejectsSameSourceAndTargetPath()
    {
        using var fixture = new CliFixture();
        string source = fixture.WriteDbc("source.dbc", CreateDbcText(0x100, "Message", "Signal"));
        byte[] original = File.ReadAllBytes(source);

        CliResult result = RunCli("convert", source, "--encoding", "UTF_8", "--out", source);

        Assert.Multiple(() =>
        {
            Assert.That(result.ExitCode, Is.EqualTo(1));
            Assert.That(result.Stderr, Does.Contain("must differ"));
            Assert.That(File.ReadAllBytes(source), Is.EqualTo(original));
        });
    }

    [Test]
    public void Convert_RejectsInvalidInputExtensionBeforeEncodingLookupOrFileAccess()
    {
        using var fixture = new CliFixture();
        string input = fixture.WriteDbc("source.txt", CreateDbcText(0x100, "Message", "Signal"));
        string output = fixture.PathFor("converted.dbc");
        byte[] original = File.ReadAllBytes(input);
        byte[] originalHash = SHA256.HashData(original);

        CliResult result = RunCli(
            "convert", input, "--encoding", "NOT_AN_ENCODING", "--out", output);

        AssertConvertExtensionRejected(result, fixture, input, output, original, originalHash);
    }

    [Test]
    public void Convert_RejectsInvalidOutputExtensionBeforeEncodingLookupOrFileAccess()
    {
        using var fixture = new CliFixture();
        string input = fixture.WriteDbc("source.dbc", CreateDbcText(0x100, "Message", "Signal"));
        string output = fixture.PathFor("converted.txt");
        byte[] original = File.ReadAllBytes(input);
        byte[] originalHash = SHA256.HashData(original);

        CliResult result = RunCli(
            "convert", input, "--encoding", "NOT_AN_ENCODING", "--out", output);

        AssertConvertExtensionRejected(result, fixture, input, output, original, originalHash);
    }

    [Test]
    public void ExcelImport_RejectsWindowsEquivalentInputAndOutputBeforeReading()
    {
        using var fixture = new CliFixture();
        string workbook = fixture.PathFor("matrix.xlsx");
        string dbc = fixture.WriteDbc("source.dbc", CreateDbcText(0x100, "Message", "Signal"));
        new MaintenanceService().ExportExcel(StrictDbcParser.ParsePath(dbc), workbook);
        byte[] original = File.ReadAllBytes(workbook);
        byte[] originalHash = SHA256.HashData(original);

        CliResult result = RunCli("excel-import", workbook, "--out", ChangeFileNameCase(workbook));

        AssertRejectedSamePath(result, fixture, workbook, original, originalHash);
    }

    [Test]
    public void ExcelExport_RejectsWindowsEquivalentInputAndOutputBeforeReading()
    {
        using var fixture = new CliFixture();
        string source = fixture.WriteDbc("source.dbc", CreateDbcText(0x100, "Message", "Signal"));
        byte[] original = File.ReadAllBytes(source);
        byte[] originalHash = SHA256.HashData(original);

        CliResult result = RunCli("excel-export", source, "--out", ChangeFileNameCase(source));

        AssertRejectedSamePath(result, fixture, source, original, originalHash);
    }

    [Test]
    public void Merge_RejectsOutputEqualToAnyInputBeforeReading()
    {
        using var fixture = new CliFixture();
        string first = fixture.WriteDbc("first.dbc", CreateDbcText(0x100, "First", "FirstSignal"));
        string second = fixture.WriteDbc("second.dbc", CreateDbcText(0x101, "Second", "SecondSignal"));
        byte[] firstBytes = File.ReadAllBytes(first);
        byte[] secondBytes = File.ReadAllBytes(second);
        byte[] firstHash = SHA256.HashData(firstBytes);
        byte[] secondHash = SHA256.HashData(secondBytes);

        CliResult result = RunCli("merge", first, second, "--out", ChangeFileNameCase(first));

        Assert.Multiple(() =>
        {
            Assert.That(result.ExitCode, Is.EqualTo(1));
            Assert.That(result.Stderr, Does.Contain("must differ").IgnoreCase);
            Assert.That(File.ReadAllBytes(first), Is.EqualTo(firstBytes));
            Assert.That(File.ReadAllBytes(second), Is.EqualTo(secondBytes));
            Assert.That(SHA256.HashData(File.ReadAllBytes(first)), Is.EqualTo(firstHash));
            Assert.That(SHA256.HashData(File.ReadAllBytes(second)), Is.EqualTo(secondHash));
            Assert.That(TemporaryFiles(fixture), Is.Empty);
        });
    }

    [TestCase("excel-import", "input.dbc", "output.dbc")]
    [TestCase("excel-import", "input.xlsx", "output.txt")]
    [TestCase("excel-export", "input.xlsx", "output.xlsx")]
    [TestCase("excel-export", "input.dbc", "output.dbc")]
    [TestCase("merge", "input.txt", "output.dbc")]
    [TestCase("merge", "input.dbc", "output.txt")]
    public void MaintenanceCommand_RejectsExtensionsOutsideItsContract(
        string command,
        string inputFileName,
        string outputFileName)
    {
        using var fixture = new CliFixture();
        string input = fixture.WriteDbc(inputFileName, CreateDbcText(0x100, "First", "FirstSignal"));
        string second = fixture.WriteDbc("second.dbc", CreateDbcText(0x101, "Second", "SecondSignal"));
        string output = fixture.PathFor(outputFileName);

        CliResult result = command == "merge"
            ? RunCli(command, input, second, "--out", output)
            : RunCli(command, input, "--out", output);

        Assert.Multiple(() =>
        {
            Assert.That(result.ExitCode, Is.EqualTo(1));
            Assert.That(result.Stderr, Does.Contain(command.StartsWith("excel-") ? "扩展名" : "extension").IgnoreCase);
            Assert.That(File.Exists(output), Is.False);
            Assert.That(TemporaryFiles(fixture), Is.Empty);
        });
    }

    [Test]
    public void Merge_RejectsSingleInputWithoutOutput()
    {
        using var fixture = new CliFixture();
        string source = fixture.WriteDbc("source.dbc", CreateDbcText(0x100, "Message", "Signal"));
        string output = fixture.PathFor("merged.dbc");

        CliResult result = RunCli("merge", source, "--out", output);

        Assert.Multiple(() =>
        {
            Assert.That(result.ExitCode, Is.EqualTo(1));
            Assert.That(result.Stderr, Does.Contain("at least two"));
            Assert.That(File.Exists(output), Is.False);
        });
    }

    [Test]
    public void Merge_NonBlockingConflictsWriteSummaryAndStillGenerate()
    {
        using var fixture = new CliFixture();
        string first = fixture.WriteDbc("first.dbc", CreateDbcText(0x100, "SharedMessage", "FirstSignal"));
        string second = fixture.WriteDbc("second.dbc", CreateDbcText(0x100, "SharedMessage", "SecondSignal"));
        string output = fixture.PathFor("merged.dbc");

        CliResult result = RunCli("merge", first, second, "--out", output);

        Assert.Multiple(() =>
        {
            Assert.That(result.ExitCode, Is.EqualTo(0), result.Stderr);
            Assert.That(result.Stderr, Does.Contain("merge conflict").IgnoreCase);
            Assert.That(result.Stderr, Does.Contain("DuplicateMessageName"));
            Assert.That(result.Stderr, Does.Contain("DuplicateFrameIdentity"));
            Assert.That(StrictDbcParser.ParsePath(output).Messages.Single().Signals.Single().Name,
                Is.EqualTo("FirstSignal"));
        });
    }

    [Test]
    public void Merge_BlockingConflictReturnsOneWithoutReplacingTargetOrLeavingPartialFile()
    {
        using var fixture = new CliFixture();
        string first = fixture.WriteDbc("first.dbc", CreateGlobalPropertyDbcText("Alpha", 0x100, "FirstMessage"));
        string second = fixture.WriteDbc("second.dbc", CreateGlobalPropertyDbcText("Beta", 0x101, "SecondMessage"));
        string output = fixture.PathFor("merged.dbc");
        byte[] original = "existing target"u8.ToArray();
        File.WriteAllBytes(output, original);

        CliResult result = RunCli("merge", first, second, "--out", output);

        Assert.Multiple(() =>
        {
            Assert.That(result.ExitCode, Is.EqualTo(1));
            Assert.That(result.Stderr, Does.Contain("blocking").IgnoreCase.And.Contain("ProjectName"));
            Assert.That(File.ReadAllBytes(output), Is.EqualTo(original));
            Assert.That(Directory.EnumerateFiles(fixture.Directory, "*.tmp.dbc"), Is.Empty);
        });
    }

    [TestCase("excel-import")]
    [TestCase("excel-export")]
    [TestCase("merge")]
    public void DbcWritingCommand_TargetWriteFailureReturnsOneWithoutPartialFile(string command)
    {
        using var fixture = new CliFixture();
        string source = fixture.WriteDbc("source.dbc", CreateDbcText(0x100, "Message", "Signal"));
        string second = fixture.WriteDbc("second.dbc", CreateDbcText(0x101, "Second", "SecondSignal"));
        string workbook = fixture.PathFor("source.xlsx");
        new MaintenanceService().ExportExcel(StrictDbcParser.ParsePath(source), workbook);
        string missingDirectoryTarget = Path.Combine(fixture.Directory, "missing", "output" +
            (command == "excel-export" ? ".xlsx" : ".dbc"));

        CliResult result = command switch
        {
            "excel-import" => RunCli(command, workbook, "--out", missingDirectoryTarget),
            "excel-export" => RunCli(command, source, "--out", missingDirectoryTarget),
            _ => RunCli(command, source, second, "--out", missingDirectoryTarget),
        };

        Assert.Multiple(() =>
        {
            Assert.That(result.ExitCode, Is.EqualTo(1));
            Assert.That(result.Stderr, Does.Contain(command.StartsWith("excel-") ? "失败" : "failed").IgnoreCase);
            Assert.That(File.Exists(missingDirectoryTarget), Is.False);
        });
    }

    [Test]
    public void MaintenanceCommand_RejectsUnknownExtraArgument()
    {
        using var fixture = new CliFixture();
        string source = fixture.WriteDbc("source.dbc", CreateDbcText(0x100, "Message", "Signal"));

        CliResult result = RunCli("excel-export", source, "--out", fixture.PathFor("out.xlsx"), "--mystery");

        Assert.Multiple(() =>
        {
            Assert.That(result.ExitCode, Is.EqualTo(1));
            Assert.That(result.Stderr, Does.Contain("未知参数").And.Contain("--mystery"));
        });
    }

    private static CliResult RunCli(params string[] arguments)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = Dotnet,
            WorkingDirectory = Path.GetDirectoryName(CliProject)!,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        startInfo.ArgumentList.Add("run");
        startInfo.ArgumentList.Add("--no-build");
        startInfo.ArgumentList.Add("--configuration");
        startInfo.ArgumentList.Add(BuildConfiguration);
        startInfo.ArgumentList.Add("--project");
        startInfo.ArgumentList.Add(CliProject);
        startInfo.ArgumentList.Add("--");
        foreach (string argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using Process process = Process.Start(startInfo)!;
        string stdout = process.StandardOutput.ReadToEnd();
        string stderr = process.StandardError.ReadToEnd();
        process.WaitForExit();
        return new CliResult(process.ExitCode, stdout, stderr);
    }

    private static void AssertRejectedSamePath(
        CliResult result,
        CliFixture fixture,
        string inputPath,
        byte[] original,
        byte[] originalHash)
    {
        Assert.Multiple(() =>
        {
            Assert.That(result.ExitCode, Is.EqualTo(1));
            Assert.That(result.Stderr, Does.Contain("必须不同"));
            Assert.That(File.ReadAllBytes(inputPath), Is.EqualTo(original));
            Assert.That(SHA256.HashData(File.ReadAllBytes(inputPath)), Is.EqualTo(originalHash));
            Assert.That(TemporaryFiles(fixture), Is.Empty);
        });
    }

    private static string FindRepositoryRoot()
    {
        DirectoryInfo? directory = new(TestContext.CurrentContext.TestDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "DBCWorkbench.sln")))
            directory = directory.Parent;
        return directory?.FullName
            ?? throw new DirectoryNotFoundException("Cannot locate DBCWorkbench.sln from the test output directory.");
    }

    private static string GetBuildConfiguration() => typeof(CliMaintenanceTests).Assembly
        .GetCustomAttributes<System.Reflection.AssemblyMetadataAttribute>()
        .Single(attribute => attribute.Key == "BuildConfiguration").Value!;

    private static void AssertConvertExtensionRejected(
        CliResult result,
        CliFixture fixture,
        string inputPath,
        string outputPath,
        byte[] original,
        byte[] originalHash)
    {
        Assert.Multiple(() =>
        {
            Assert.That(result.ExitCode, Is.EqualTo(1));
            Assert.That(result.Stderr, Does.Contain("extension").IgnoreCase);
            Assert.That(File.ReadAllBytes(inputPath), Is.EqualTo(original));
            Assert.That(SHA256.HashData(File.ReadAllBytes(inputPath)), Is.EqualTo(originalHash));
            Assert.That(File.Exists(outputPath), Is.False);
            Assert.That(TemporaryFiles(fixture), Is.Empty);
        });
    }

    private static string ChangeFileNameCase(string path)
    {
        string fileName = Path.GetFileName(path);
        return Path.Combine(Path.GetDirectoryName(path)!, fileName.ToUpperInvariant());
    }

    private static IEnumerable<string> TemporaryFiles(CliFixture fixture)
        => System.IO.Directory.EnumerateFiles(fixture.Directory, ".*.tmp*", SearchOption.AllDirectories);

    private static string CreateDbcText(uint id, string messageName, string signalName, string? comment = null)
    {
        string commentLine = comment is null ? string.Empty : $"CM_ SG_ {id} {signalName} \"{comment}\";\n";
        return $"""
            VERSION ""
            BU_: ECU Receiver
            BO_ {id} {messageName}: 8 ECU
             SG_ {signalName} : 0|8@1+ (1,0) [0|255] "" Receiver
            {commentLine}
            """;
    }

    private static string CreateGlobalPropertyDbcText(string value, uint id, string messageName)
    {
        return $"""
            VERSION ""
            BU_: ECU Receiver
            BO_ {id} {messageName}: 8 ECU
             SG_ Status : 0|8@1+ (1,0) [0|255] "" Receiver
            BA_DEF_ "ProjectName" STRING;
            BA_ "ProjectName" "{value}";

            """;
    }

    private sealed record CliResult(int ExitCode, string Stdout, string Stderr);

    private sealed class CliFixture : IDisposable
    {
        public CliFixture()
        {
            Directory = Path.Combine(Path.GetTempPath(), $"dbc-workbench-cli-maintenance-{Guid.NewGuid():N}");
            System.IO.Directory.CreateDirectory(Directory);
        }

        public string Directory { get; }

        public string PathFor(string fileName) => Path.Combine(Directory, fileName);

        public string WriteDbc(string fileName, string content)
        {
            string path = PathFor(fileName);
            File.WriteAllText(path, content, new UTF8Encoding(false));
            return path;
        }

        public void Dispose()
        {
            System.IO.Directory.Delete(Directory, recursive: true);
        }
    }
}
