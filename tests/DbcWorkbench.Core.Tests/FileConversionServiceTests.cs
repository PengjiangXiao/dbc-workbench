using DbcWorkbench.Core.Maintenance;
using DbcWorkbench.Core.Reporters;
using System.Text;
using EasyUDE;
using EasyDbc.Generators;
using EasyDbc.Models;
using static DbcWorkbench.Core.Test.DbcTestData;

namespace DbcWorkbench.Core.Test;

public class FileConversionServiceTests
{
    [TestCase(TargetEncoding.UTF_16LE, new byte[] { 0xFF, 0xFE })]
    [TestCase(TargetEncoding.UTF_16BE, new byte[] { 0xFE, 0xFF })]
    [TestCase(TargetEncoding.UTF_32LE, new byte[] { 0xFF, 0xFE, 0x00, 0x00 })]
    [TestCase(TargetEncoding.UTF_32BE, new byte[] { 0x00, 0x00, 0xFE, 0xFF })]
    public void ConvertRoundTrip_RestoresUnicodeSourceEncodingAndPreservesBom(
        TargetEncoding targetEncoding,
        byte[] expectedBom)
    {
        string directory = CreateTemporaryDirectory();
        string sourcePath = Path.Combine(directory, "source.dbc");
        string excelPath = Path.Combine(directory, "source.xlsx");
        string targetPath = Path.Combine(directory, "restored.dbc");
        Message message = Msg(0x123, "Status");
        message.Comment = "中文注释";
        WriteDbc(MakeDbc(new[] { Node("ECU") }, new[] { message }), sourcePath, targetEncoding);

        try
        {
            var service = new FileConversionService();
            FileConversionResult exported = service.ConvertDbcToExcel(sourcePath, excelPath);
            FileConversionResult imported = service.ConvertExcelToDbc(excelPath, targetPath);
            byte[] output = File.ReadAllBytes(targetPath);
            string text = EncodingCatalog.GetStrictEncoding(targetEncoding).GetString(output);

            Assert.Multiple(() =>
            {
                Assert.That(exported.SourceEncoding, Is.EqualTo(targetEncoding.ToString()));
                Assert.That(imported.OutputEncoding, Is.EqualTo(EncodingCatalog.GetDisplayName(targetEncoding)));
                Assert.That(output.Take(expectedBom.Length), Is.EqualTo(expectedBom));
                Assert.That(text.TrimStart('\uFEFF'), Does.Contain("中文注释"));
            });
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void ConvertRoundTrip_RestoresDetectedGb18030SourceEncodingAndChineseText()
    {
        string directory = CreateTemporaryDirectory();
        string sourcePath = Path.Combine(directory, "source-gb18030.dbc");
        string excelPath = Path.Combine(directory, "source-gb18030.xlsx");
        string targetPath = Path.Combine(directory, "restored-gb18030.dbc");
        const string comment = "HCU发出的发动机启动故障；DCDC散热器温度；软件版本号";
        Message message = Msg(0x123, "Status", transmitter: "HCU");
        message.Comment = comment;
        Dbc source = MakeDbc(new[] { Node("HCU") }, new[] { message });
        WriteDbc(source, sourcePath, TargetEncoding.GB18030);

        try
        {
            var service = new FileConversionService();
            FileConversionResult exported = service.ConvertDbcToExcel(sourcePath, excelPath);
            FileConversionResult imported = service.ConvertExcelToDbc(excelPath, targetPath);
            Encoding encoding = EncodingCatalog.GetStrictEncoding(TargetEncoding.GB18030);
            string outputText = encoding.GetString(File.ReadAllBytes(targetPath));

            Assert.Multiple(() =>
            {
                Assert.That(exported.SourceEncoding, Is.EqualTo("GB18030"));
                Assert.That(imported.OutputEncoding, Is.EqualTo("GB18030"));
                Assert.That(outputText, Does.Contain(comment));
                Assert.That(outputText, Does.Not.Contain('\uFFFD'));
                Assert.That(StrictDbcParser.ParseText(outputText, targetPath).Messages.Single().Comment,
                    Is.EqualTo(comment));
            });
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void ConvertExcelToDbc_ExplicitUtf8OverridesSourceEncodingMetadata()
    {
        string directory = CreateTemporaryDirectory();
        string sourcePath = Path.Combine(directory, "source-gb18030.dbc");
        string excelPath = Path.Combine(directory, "source.xlsx");
        string targetPath = Path.Combine(directory, "utf8.dbc");
        const string comment = "HCU发出的发动机启动故障；DCDC散热器温度；软件版本号；低压总线上最大直流电流";
        Message message = Msg(0x123, "Status", transmitter: "HCU");
        message.Comment = comment;
        Dbc source = MakeDbc(new[] { Node("HCU") }, new[] { message });
        WriteDbc(source, sourcePath, TargetEncoding.GB18030);

        try
        {
            var service = new FileConversionService();
            service.ConvertDbcToExcel(sourcePath, excelPath);
            FileConversionResult result = service.ConvertExcelToDbc(excelPath, targetPath, TargetEncoding.UTF_8);
            string output = new UTF8Encoding(false, true).GetString(File.ReadAllBytes(targetPath));

            Assert.Multiple(() =>
            {
                Assert.That(result.OutputEncoding, Is.EqualTo("UTF-8"));
                Assert.That(output, Does.Contain(comment));
            });
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void ConvertExcelToDbc_LegacyWorkbookWithChineseRequiresExplicitEncoding()
    {
        string directory = CreateTemporaryDirectory();
        string excelPath = Path.Combine(directory, "legacy.xlsx");
        string targetPath = Path.Combine(directory, "legacy.dbc");
        Message message = Msg(0x123, "Status");
        message.Comment = "中文注释";
        new MaintenanceService().ExportExcel(
            MakeDbc(new[] { Node("ECU") }, new[] { message }),
            excelPath);

        try
        {
            InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() =>
                new FileConversionService().ConvertExcelToDbc(excelPath, targetPath))!;

            Assert.Multiple(() =>
            {
                Assert.That(exception.Message, Does.Contain("没有记录源 DBC 编码"));
                Assert.That(exception.Message, Does.Contain("GBK").And.Contain("UTF-8"));
                Assert.That(File.Exists(targetPath), Is.False);
            });
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void ConvertExcelToDbc_LegacyWorkbookWithChineseAllowsExplicitGbk()
    {
        string directory = CreateTemporaryDirectory();
        string excelPath = Path.Combine(directory, "legacy.xlsx");
        string targetPath = Path.Combine(directory, "legacy-gbk.dbc");
        Message message = Msg(0x123, "Status");
        message.Comment = "DCDC散热器温度；软件版本号";
        new MaintenanceService().ExportExcel(
            MakeDbc(new[] { Node("ECU") }, new[] { message }),
            excelPath);

        try
        {
            FileConversionResult result = new FileConversionService().ConvertExcelToDbc(
                excelPath,
                targetPath,
                TargetEncoding.GBK);
            byte[] bytes = File.ReadAllBytes(targetPath);
            string text = EncodingCatalog.GetStrictEncoding(TargetEncoding.GBK).GetString(bytes);

            Assert.Multiple(() =>
            {
                Assert.That(result.SourceEncoding, Is.Null);
                Assert.That(result.OutputEncoding, Is.EqualTo("GBK"));
                Assert.That(text, Does.Contain(message.Comment));
                Assert.Throws<DecoderFallbackException>(() => new UTF8Encoding(false, true).GetString(bytes));
            });
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void ConvertExcelToDbc_LegacyAsciiWorkbookStillUsesUtf8WithoutBom()
    {
        string directory = CreateTemporaryDirectory();
        string excelPath = Path.Combine(directory, "legacy-ascii.xlsx");
        string targetPath = Path.Combine(directory, "legacy-ascii.dbc");
        Message message = Msg(0x123, "Status");
        message.Comment = "ASCII comment";
        new MaintenanceService().ExportExcel(
            MakeDbc(new[] { Node("ECU") }, new[] { message }),
            excelPath);

        try
        {
            FileConversionResult result = new FileConversionService().ConvertExcelToDbc(excelPath, targetPath);
            byte[] bytes = File.ReadAllBytes(targetPath);

            Assert.Multiple(() =>
            {
                Assert.That(result.SourceEncoding, Is.Null);
                Assert.That(result.OutputEncoding, Is.EqualTo("UTF-8"));
                Assert.That(bytes.Take(3), Is.Not.EqualTo(new byte[] { 0xEF, 0xBB, 0xBF }));
                Assert.That(new UTF8Encoding(false, true).GetString(bytes), Does.Contain(message.Comment));
            });
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void ConvertExcelToDbc_UnrepresentableCharacterKeepsExistingTargetAndCleansTemporaryFile()
    {
        string directory = CreateTemporaryDirectory();
        string excelPath = Path.Combine(directory, "emoji.xlsx");
        string targetPath = Path.Combine(directory, "existing.dbc");
        const string sentinel = "existing target";
        Message message = Msg(0x123, "Status");
        message.Comment = "emoji 😀";
        new MaintenanceService().ExportExcel(
            MakeDbc(new[] { Node("ECU") }, new[] { message }),
            excelPath);
        File.WriteAllText(targetPath, sentinel);

        try
        {
            InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() =>
                new FileConversionService().ConvertExcelToDbc(
                    excelPath,
                    targetPath,
                    TargetEncoding.GBK))!;

            Assert.Multiple(() =>
            {
                Assert.That(exception.Message, Does.Contain("GBK").And.Contain("无法表示"));
                Assert.That(File.ReadAllText(targetPath), Is.EqualTo(sentinel));
                Assert.That(Directory.EnumerateFiles(directory, ".existing.*.tmp.dbc"), Is.Empty);
            });
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void ConvertExcelToDbc_CorruptedWorkbookReportsChineseAndKeepsExistingTarget()
    {
        string directory = CreateTemporaryDirectory();
        string excelPath = Path.Combine(directory, "corrupted.xlsx");
        string targetPath = Path.Combine(directory, "existing.dbc");
        const string sentinel = "existing target";
        File.WriteAllBytes(excelPath, new byte[] { 0x50, 0x4B, 0x03, 0x04, 0x01 });
        File.WriteAllText(targetPath, sentinel);

        try
        {
            InvalidDataException exception = Assert.Throws<InvalidDataException>(() =>
                new FileConversionService().ConvertExcelToDbc(excelPath, targetPath))!;

            Assert.Multiple(() =>
            {
                Assert.That(exception.Message, Does.Contain("不是 DBC Workbench 编辑工作簿").Or.Contain("文件已经损坏"));
                Assert.That(exception.Message, Does.Not.Contain("Workbook").And.Not.Contain("required"));
                Assert.That(File.ReadAllText(targetPath), Is.EqualTo(sentinel));
                Assert.That(Directory.EnumerateFiles(directory, ".existing.*.tmp.dbc"), Is.Empty);
            });
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void SerializedModelsAreEquivalent_DetectsCustomPropertyChangesMissedByDiffReport()
    {
        Dbc expected = StrictDbcParser.ParseText(
            """
            VERSION ""
            NS_ :
            BS_:
            BU_: ECU
            BO_ 291 Status: 8 ECU
            BA_DEF_ BO_ "PrivateAttribute" STRING ;
            BA_ "PrivateAttribute" BO_ 291 "expected";
            """,
            "expected.dbc");
        Dbc actual = StrictDbcParser.ParseText(
            """
            VERSION ""
            NS_ :
            BS_:
            BU_: ECU
            BO_ 291 Status: 8 ECU
            BA_DEF_ BO_ "PrivateAttribute" STRING ;
            BA_ "PrivateAttribute" BO_ 291 "changed";
            """,
            "actual.dbc");

        var method = typeof(FileConversionService).GetMethod(
            "SerializedModelsAreEquivalent",
            System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);

        Assert.That(method, Is.Not.Null);
        Assert.That((bool)method!.Invoke(null, new object[] { expected, actual })!, Is.False);
    }

    [Test]
    public void ConvertDbcToExcel_StrictlyParsesAndReportsCounts()
    {
        string directory = CreateTemporaryDirectory();
        string sourcePath = Path.Combine(directory, "source.dbc");
        string targetPath = Path.Combine(directory, "converted.xlsx");
        Dbc source = MakeDbc(
            new[] { Node("ECU") },
            new[] { Msg(0x123, "Status", signals: new[] { Sig("State"), Sig("Counter", startBit: 8) }) });
        DbcGenerator.WriteToFile(source, sourcePath);

        try
        {
            FileConversionResult result = new FileConversionService().ConvertDbcToExcel(sourcePath, targetPath);

            Assert.Multiple(() =>
            {
                Assert.That(File.Exists(targetPath), Is.True);
                Assert.That(result.SourcePath, Is.EqualTo(Path.GetFullPath(sourcePath)));
                Assert.That(result.OutputPath, Is.EqualTo(Path.GetFullPath(targetPath)));
                Assert.That(result.MessageCount, Is.EqualTo(1));
                Assert.That(result.SignalCount, Is.EqualTo(2));
            });
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void ConvertExcelToDbc_WritesStrictlyParsableOutputAndReportsCounts()
    {
        string directory = CreateTemporaryDirectory();
        string excelPath = Path.Combine(directory, "source.xlsx");
        string dbcPath = Path.Combine(directory, "converted.dbc");
        Dbc source = MakeDbc(
            new[] { Node("ECU") },
            new[] { Msg(0x123, "Status", signals: new[] { Sig("State"), Sig("Counter", startBit: 8) }) });
        new MaintenanceService().ExportExcel(source, excelPath);

        try
        {
            FileConversionResult result = new FileConversionService().ConvertExcelToDbc(excelPath, dbcPath);
            Dbc parsed = StrictDbcParser.ParsePath(dbcPath);

            Assert.Multiple(() =>
            {
                Assert.That(parsed.Messages.Count(), Is.EqualTo(1));
                Assert.That(parsed.Messages.Single().Signals, Has.Count.EqualTo(2));
                Assert.That(result.MessageCount, Is.EqualTo(1));
                Assert.That(result.SignalCount, Is.EqualTo(2));
            });
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void ConvertExcelToDbc_RejectsDiffWorkbookWithoutReplacingExistingTarget()
    {
        string directory = CreateTemporaryDirectory();
        string excelPath = Path.Combine(directory, "diff.xlsx");
        string dbcPath = Path.Combine(directory, "existing.dbc");
        const string sentinel = "existing DBC must survive";
        File.WriteAllText(dbcPath, sentinel);
        new ExcelDiffReporter().WriteToFile(SmallDiff(), excelPath, "old.dbc", "new.dbc");

        try
        {
            InvalidDataException exception = Assert.Throws<InvalidDataException>(() =>
                new FileConversionService().ConvertExcelToDbc(excelPath, dbcPath))!;

            Assert.Multiple(() =>
            {
                Assert.That(exception.Message, Does.Contain("版本对比报告"));
                Assert.That(File.ReadAllText(dbcPath), Is.EqualTo(sentinel));
            });
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void ConvertDbcToExcel_InvalidSourceDoesNotReplaceExistingTarget()
    {
        string directory = CreateTemporaryDirectory();
        string sourcePath = Path.Combine(directory, "invalid.dbc");
        string targetPath = Path.Combine(directory, "existing.xlsx");
        byte[] sentinel = { 1, 2, 3, 4, 5 };
        File.WriteAllText(sourcePath, "this is not a DBC");
        File.WriteAllBytes(targetPath, sentinel);

        try
        {
            Assert.Throws<FormatException>(() =>
                new FileConversionService().ConvertDbcToExcel(sourcePath, targetPath));

            Assert.That(File.ReadAllBytes(targetPath), Is.EqualTo(sentinel));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void ConvertExcelToDbc_LockedTargetDoesNotReplaceItOrLeaveTemporaryFile()
    {
        string directory = CreateTemporaryDirectory();
        string excelPath = Path.Combine(directory, "source.xlsx");
        string dbcPath = Path.Combine(directory, "existing.dbc");
        const string sentinel = "existing DBC must survive";
        Dbc source = MakeDbc(
            new[] { Node("ECU") },
            new[] { Msg(0x123, "Status", signals: new[] { Sig("State") }) });
        new MaintenanceService().ExportExcel(source, excelPath);

        try
        {
            if (OperatingSystem.IsWindows())
            {
                File.WriteAllText(dbcPath, sentinel);
                using (var targetLock = new FileStream(dbcPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                {
                    Exception exception = Assert.Catch<Exception>(() =>
                        new FileConversionService().ConvertExcelToDbc(excelPath, dbcPath))!;
                    Assert.That(exception, Is.InstanceOf<IOException>().Or.InstanceOf<UnauthorizedAccessException>());
                }

                Assert.Multiple(() =>
                {
                    Assert.That(File.ReadAllText(dbcPath), Is.EqualTo(sentinel));
                    Assert.That(Directory.EnumerateFiles(directory, ".existing.*.tmp.dbc"), Is.Empty);
                });
            }
            else
            {
                Directory.CreateDirectory(dbcPath);
                string nestedSentinel = Path.Combine(dbcPath, "sentinel.txt");
                File.WriteAllText(nestedSentinel, sentinel);

                Exception exception = Assert.Catch<Exception>(() =>
                    new FileConversionService().ConvertExcelToDbc(excelPath, dbcPath))!;
                Assert.That(exception, Is.InstanceOf<IOException>().Or.InstanceOf<UnauthorizedAccessException>());

                Assert.Multiple(() =>
                {
                    Assert.That(Directory.Exists(dbcPath), Is.True);
                    Assert.That(File.ReadAllText(nestedSentinel), Is.EqualTo(sentinel));
                    Assert.That(Directory.EnumerateFiles(directory, ".existing.*.tmp.dbc"), Is.Empty);
                });
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void ConvertDbcToExcel_RejectsCaseInsensitiveSourceTargetAlias()
    {
        string directory = CreateTemporaryDirectory();
        string sourcePath = Path.Combine(directory, "source.dbc");
        File.WriteAllText(sourcePath, "VERSION \"\"");

        try
        {
            ArgumentException exception = Assert.Throws<ArgumentException>(() =>
                new FileConversionService().ConvertDbcToExcel(sourcePath, sourcePath.ToUpperInvariant()))!;

            Assert.That(exception.Message, Does.Contain("不能是同一路径").And.Contain("禁止覆盖源文件"));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void ConvertExcelToDbc_PreservesIndependentSignalContainer()
    {
        string directory = CreateTemporaryDirectory();
        string excelPath = Path.Combine(directory, "container.xlsx");
        string dbcPath = Path.Combine(directory, "container.dbc");
        Dbc source = StrictDbcParser.ParseText(
            """
            VERSION ""

            NS_ :

            BS_:

            BU_: ECU

            BO_ 3221225472 VECTOR__INDEPENDENT_SIG_MSG: 0 Vector__XXX
             SG_ IndependentSignal : 0|8@1+ (1,0) [0|255] "" ECU
            """,
            "container.dbc");
        new MaintenanceService().ExportExcel(source, excelPath);

        try
        {
            new FileConversionService().ConvertExcelToDbc(excelPath, dbcPath);
            Dbc parsed = StrictDbcParser.ParsePath(dbcPath);
            Message container = parsed.Messages.Single();

            Assert.Multiple(() =>
            {
                Assert.That(container.Name, Is.EqualTo("VECTOR__INDEPENDENT_SIG_MSG"));
                Assert.That(container.ID, Is.EqualTo(0x40000000));
                Assert.That(container.DLC, Is.Zero);
            });
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static void WriteDbc(Dbc dbc, string path, TargetEncoding targetEncoding)
    {
        Encoding encoding = EncodingCatalog.GetStrictEncoding(targetEncoding);
        using var writer = new StreamWriter(path, append: false, encoding);
        DbcGenerator.WriteToWriter(dbc, writer);
    }

    private static DbcDiff SmallDiff()
    {
        Dbc baseline = MakeDbc(new[] { Node("ECU") }, new[] { Msg(0x123, "Status", signals: new[] { Sig("State") }) });
        Dbc revised = MakeDbc(new[] { Node("ECU") }, new[] { Msg(0x124, "Status", signals: new[] { Sig("State") }) });
        return DbcComparer.Compare(baseline, revised);
    }

    private static string CreateTemporaryDirectory()
    {
        string directory = Path.Combine(Path.GetTempPath(), $"dbc-workbench-conversion-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        return directory;
    }
}
