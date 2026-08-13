using System.Security.Cryptography;
using System.Text;
using System.Globalization;
using System.Collections.ObjectModel;
using DbcWorkbench.Core.Maintenance;
using EasyDbc.Generators;
using EasyDbc.Models;
using EasyDbc.Observers;
using EasyDbc.Parsers;
using EasyUDE;
using NPOI.XSSF.UserModel;
using static DbcWorkbench.Core.Test.DbcTestData;

namespace DbcWorkbench.Core.Test;

    public class MaintenanceServiceTests
    {
    [Test]
    public void ExportImport_FloatIntegerCycleTimeProperty_RoundTripsAsIntegerMilliseconds()
    {
        string directory = CreateTemporaryDirectory();
        string path = Path.Combine(directory, "float-cycle-time.xlsx");
        Message message = Msg(0x123, "StatusMessage", signals: new[] { Sig("Status") });
        message.CustomProperties["GenMsgCycleTime"] = CreateFloatProperty(
            "GenMsgCycleTime", 0, 300000, 0, 100.0);
        Dbc source = MakeDbc(new[] { Node("ECU") }, new[] { message });

        try
        {
            var service = new MaintenanceService();
            service.ExportExcel(source, path);

            using var input = File.OpenRead(path);
            using var workbook = new XSSFWorkbook(input);
            var sheet = workbook.GetSheet("Matrix");
            int cycleTimeColumn = FindHeaderColumn(sheet, "Cycle Time");

            Assert.That(sheet.GetRow(1).GetCell(cycleTimeColumn).StringCellValue, Is.EqualTo("100"));
            workbook.Close();
            Dbc imported = service.ImportExcel(path);
            Assert.That(
                imported.Messages.Single().CustomProperties["GenMsgCycleTime"].IntegerCustomProperty.Value,
                Is.EqualTo(100));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void ExportImport_MaximumSupportedCycleTime_RoundTripsWithoutLoss()
    {
        string directory = CreateTemporaryDirectory();
        string path = Path.Combine(directory, "maximum-cycle-time.xlsx");
        Message message = Msg(0x123, "StatusMessage", signals: new[] { Sig("Status") });
        message.CustomProperties["GenMsgCycleTime"] = CreateFloatProperty(
            "GenMsgCycleTime", 0, 4000000, 0, 3600000.0);
        Dbc source = MakeDbc(new[] { Node("ECU") }, new[] { message });

        try
        {
            var service = new MaintenanceService();
            service.ExportExcel(source, path);

            Dbc imported = service.ImportExcel(path);

            Assert.That(
                imported.Messages.Single().CustomProperties["GenMsgCycleTime"].IntegerCustomProperty.Value,
                Is.EqualTo(3600000));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void ExportExcel_RejectsCycleTimeAboveExcelMaximumBeforePublishingWorkbook()
    {
        string directory = CreateTemporaryDirectory();
        string path = Path.Combine(directory, "cycle-time-above-maximum.xlsx");
        const string sentinel = "existing workbook must survive";
        File.WriteAllText(path, sentinel);
        Message message = Msg(0x123, "StatusMessage", signals: new[] { Sig("Status") });
        message.CustomProperties["GenMsgCycleTime"] = CreateFloatProperty(
            "GenMsgCycleTime", 0, 4000000, 0, 3600001.0);
        Dbc source = MakeDbc(new[] { Node("ECU") }, new[] { message });

        try
        {
            InvalidOperationException exception = Assert.Throws<InvalidOperationException>(
                () => new MaintenanceService().ExportExcel(source, path))!;

            Assert.Multiple(() =>
            {
                Assert.That(exception.Message, Does.Contain("GenMsgCycleTime"));
                Assert.That(exception.Message, Does.Contain("3600001"));
                Assert.That(exception.Message, Does.Contain("0..3600000"));
                Assert.That(File.ReadAllText(path), Is.EqualTo(sentinel));
                Assert.That(Directory.GetFiles(directory, ".*.tmp.*"), Is.Empty);
            });
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void ExportExcel_RejectsFractionalFloatCycleTimeBeforePublishingWorkbook()
    {
        string directory = CreateTemporaryDirectory();
        string path = Path.Combine(directory, "float-fractional-cycle-time.xlsx");
        const string sentinel = "existing workbook must survive";
        File.WriteAllText(path, sentinel);
        Message message = Msg(0x123, "StatusMessage", signals: new[] { Sig("Status") });
        message.CustomProperties["GenMsgCycleTime"] = CreateFloatProperty(
            "GenMsgCycleTime", 0, 300000, 0, 12.5);
        Dbc source = MakeDbc(new[] { Node("ECU") }, new[] { message });

        try
        {
            InvalidOperationException exception = Assert.Throws<InvalidOperationException>(
                () => new MaintenanceService().ExportExcel(source, path))!;

            Assert.Multiple(() =>
            {
                Assert.That(exception.Message, Does.Contain("GenMsgCycleTime"));
                Assert.That(exception.Message, Does.Contain("12.5"));
                Assert.That(exception.Message, Does.Contain("非负整数毫秒"));
                Assert.That(File.ReadAllText(path), Is.EqualTo(sentinel));
                Assert.That(Directory.GetFiles(directory, ".*.tmp.*"), Is.Empty);
            });
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void ExportImport_PreservesMessageWithoutSignals()
    {
        string directory = CreateTemporaryDirectory();
        string path = Path.Combine(directory, "message-without-signals.xlsx");
        Dbc source = MakeDbc(
            new[] { Node("ECU") },
            new[] { Msg(0x123, "EmptyMessage", dlc: 8) });

        try
        {
            var service = new MaintenanceService();
            service.ExportExcel(source, path);

            Dbc imported = service.ImportExcel(path);

            Assert.Multiple(() =>
            {
                Assert.That(imported.Messages.Single().Name, Is.EqualTo("EmptyMessage"));
                Assert.That(imported.Messages.Single().Signals, Is.Empty);
                Assert.That(imported.Nodes.Select(node => node.Name), Does.Contain("ECU"));
            });
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void ExportImport_PreservesEmptyDbcNodes()
    {
        string directory = CreateTemporaryDirectory();
        string path = Path.Combine(directory, "empty-dbc.xlsx");
        Dbc source = MakeDbc(new[] { Node("ECU") }, Array.Empty<Message>());

        try
        {
            var service = new MaintenanceService();
            service.ExportExcel(source, path);

            Dbc imported = service.ImportExcel(path);

            Assert.Multiple(() =>
            {
                Assert.That(imported.Messages, Is.Empty);
                Assert.That(imported.Nodes.Select(node => node.Name), Does.Contain("ECU"));
            });
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void ExportExcel_RejectsNegativeIntegerCycleTimeBeforePublishingWorkbook()
    {
        string directory = CreateTemporaryDirectory();
        string path = Path.Combine(directory, "negative-integer-cycle.xlsx");
        const string sentinel = "existing workbook must survive";
        File.WriteAllText(path, sentinel);
        Dbc source = StrictDbcParser.ParseText(
            """
            VERSION ""

            NS_ :

            BS_:

            BU_: ECU

            BO_ 291 StatusMessage: 8 ECU

            BA_DEF_ BO_ "GenMsgCycleTime" INT -100 100;
            BA_ "GenMsgCycleTime" BO_ 291 -1;
            """,
            "negative-integer-cycle.dbc");

        try
        {
            InvalidOperationException exception = Assert.Throws<InvalidOperationException>(
                () => new MaintenanceService().ExportExcel(source, path))!;

            Assert.Multiple(() =>
            {
                Assert.That(exception.Message, Does.Contain("GenMsgCycleTime"));
                Assert.That(exception.Message, Does.Contain("-1"));
                Assert.That(exception.Message, Does.Contain("非负整数毫秒"));
                Assert.That(File.ReadAllText(path), Is.EqualTo(sentinel));
                Assert.That(Directory.GetFiles(directory, ".*.tmp.*"), Is.Empty);
            });
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [TestCase("cyclic")]
    [TestCase("cyclicIfActive")]
    [TestCase("noMsgSendType")]
    public void ExportImport_PreservesMessageSendType(string sendType)
    {
        string directory = CreateTemporaryDirectory();
        string path = Path.Combine(directory, $"send-type-{sendType}.xlsx");
        Message message = Msg(0x123, "StatusMessage", signals: new[] { Sig("Status") });
        message.CustomProperties["GenMsgSendType"] = CreateEnumMessageProperty(
            "GenMsgSendType",
            sendType,
            "cyclic",
            "reserved",
            "cyclicIfActive",
            "reserved",
            "reserved",
            "reserved",
            "reserved",
            "reserved",
            "noMsgSendType");
        Dbc source = MakeDbc(new[] { Node("ECU") }, new[] { message });

        try
        {
            var service = new MaintenanceService();
            service.ExportExcel(source, path);

            Dbc imported = service.ImportExcel(path);

            Assert.That(
                imported.Messages.Single().CustomProperties["GenMsgSendType"].EnumCustomProperty.Value,
                Is.EqualTo(sendType));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [TestCase("StandardCAN_FD", 0x123u, false)]
    [TestCase("ExtendedCAN_FD", 0x18FF01AAu, true)]
    public void ExportImport_PreservesCanFdFrameFormat(
        string frameFormat,
        uint messageId,
        bool isExtended)
    {
        string directory = CreateTemporaryDirectory();
        string path = Path.Combine(directory, $"frame-format-{frameFormat}.xlsx");
        Message message = Msg(
            messageId,
            "StatusMessage",
            isExtId: isExtended,
            signals: new[] { Sig("Status") });
        message.CustomProperties["VFrameFormat"] = CreateEnumMessageProperty(
            "VFrameFormat",
            frameFormat,
            "StandardCAN",
            "ExtendedCAN",
            "reserved",
            "J1939PG",
            "StandardCAN_FD",
            "ExtendedCAN_FD");
        Dbc source = MakeDbc(new[] { Node("ECU") }, new[] { message });

        try
        {
            var service = new MaintenanceService();
            service.ExportExcel(source, path);

            Dbc imported = service.ImportExcel(path);
            Message importedMessage = imported.Messages.Single();

            Assert.Multiple(() =>
            {
                CustomProperty frameProperty = importedMessage.CustomProperties["VFrameFormat"];
                Assert.That(
                    frameProperty.EnumCustomProperty.Value,
                    Is.EqualTo(frameFormat));
                Assert.That(
                    frameProperty.CustomPropertyDefinition.EnumCustomProperty.Values,
                    Does.Contain("StandardCAN_FD").And.Contain("ExtendedCAN_FD"));
                Assert.That(
                    Array.IndexOf(frameProperty.CustomPropertyDefinition.EnumCustomProperty.Values, "StandardCAN_FD"),
                    Is.EqualTo(14));
                Assert.That(
                    Array.IndexOf(frameProperty.CustomPropertyDefinition.EnumCustomProperty.Values, "ExtendedCAN_FD"),
                    Is.EqualTo(15));
                Assert.That(importedMessage.IsExtID, Is.EqualTo(isExtended));
            });

            using var writer = new StringWriter(CultureInfo.InvariantCulture);
            DbcGenerator.WriteToWriter(imported, writer);
            Dbc reparsed = StrictDbcParser.ParseText(writer.ToString(), $"{frameFormat}.dbc");
            Assert.That(
                reparsed.Messages.Single().CustomProperties["VFrameFormat"].EnumCustomProperty.Value,
                Is.EqualTo(frameFormat));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void ExportImport_PreservesVectorIndependentSignalContainer()
    {
        string directory = CreateTemporaryDirectory();
        string path = Path.Combine(directory, "independent-signal-container.xlsx");
        Dbc source = StrictDbcParser.ParseText(
            """
            VERSION ""

            NS_ :

            BS_:

            BU_: ECU

            BO_ 3221225472 VECTOR__INDEPENDENT_SIG_MSG: 0 Vector__XXX
             SG_ IndependentSignal : 0|8@1+ (1,0) [0|255] "" ECU
            """,
            "independent-signal-container.dbc");

        try
        {
            var service = new MaintenanceService();
            service.ExportExcel(source, path);

            Dbc imported = service.ImportExcel(path);
            Message container = imported.Messages.Single();

            Assert.Multiple(() =>
            {
                Assert.That(container.Name, Is.EqualTo("VECTOR__INDEPENDENT_SIG_MSG"));
                Assert.That(container.ID, Is.EqualTo(0x40000000));
                Assert.That(container.IsExtID, Is.True);
                Assert.That(container.DLC, Is.Zero);
                Assert.That(container.Signals.Single().Name, Is.EqualTo("IndependentSignal"));
            });
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void ExportImport_PreservesExtendedZeroIdVectorIndependentSignalContainer()
    {
        string directory = CreateTemporaryDirectory();
        string path = Path.Combine(directory, "extended-zero-independent-signal-container.xlsx");
        Dbc source = StrictDbcParser.ParseText(
            """
            VERSION ""

            NS_ :

            BS_:

            BU_: ECU

            BO_ 2147483648 VECTOR__INDEPENDENT_SIG_MSG: 0 Vector__XXX
             SG_ IndependentSignal : 0|8@1+ (1,0) [0|255] "" ECU
            """,
            "extended-zero-independent-signal-container.dbc");

        try
        {
            var service = new MaintenanceService();
            service.ExportExcel(source, path);

            Dbc imported = service.ImportExcel(path);
            Message container = imported.Messages.Single();

            Assert.Multiple(() =>
            {
                Assert.That(container.Name, Is.EqualTo("VECTOR__INDEPENDENT_SIG_MSG"));
                Assert.That(container.ID, Is.Zero);
                Assert.That(container.IsExtID, Is.True);
                Assert.That(container.DLC, Is.Zero);
                Assert.That(container.Signals.Single().Name, Is.EqualTo("IndependentSignal"));
            });
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void ImportExcel_AcceptsOrdinaryExtendedZeroIdMessage()
    {
        string directory = CreateTemporaryDirectory();
        string path = Path.Combine(directory, "ordinary-extended-zero-id.xlsx");
        Message message = Msg(
            0,
            "OrdinaryExtendedMessage",
            dlc: 8,
            isExtId: true,
            signals: new[] { Sig("Status") });
        message.CustomProperties["VFrameFormat"] = CreateEnumMessageProperty(
            "VFrameFormat",
            "ExtendedCAN",
            "StandardCAN",
            "ExtendedCAN");
        Dbc source = MakeDbc(new[] { Node("ECU") }, new[] { message });

        try
        {
            var service = new MaintenanceService();
            service.ExportExcel(source, path);

            Message imported = service.ImportExcel(path).Messages.Single();

            Assert.Multiple(() =>
            {
                Assert.That(imported.Name, Is.EqualTo("OrdinaryExtendedMessage"));
                Assert.That(imported.ID, Is.Zero);
                Assert.That(imported.IsExtID, Is.True);
                Assert.That(imported.DLC, Is.EqualTo(8));
            });
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void ImportExcel_RejectsContainerNameAndZeroDlcWithOrdinaryId()
    {
        string directory = CreateTemporaryDirectory();
        string path = Path.Combine(directory, "container-name-with-ordinary-id.xlsx");
        Dbc source = MakeDbc(
            new[] { Node("ECU") },
            new[]
            {
                Msg(
                    0x123,
                    "VECTOR__INDEPENDENT_SIG_MSG",
                    dlc: 0,
                    isExtId: true,
                    signals: new[] { Sig("Status") }),
            });

        try
        {
            var service = new MaintenanceService();
            Assert.That(
                new ExcelGenerator { IncludeSignalGroupColumns = true }.WriteToFile(source, path),
                Is.EqualTo(WriteStatus.Success));

            InvalidDataException exception = Assert.Throws<InvalidDataException>(() => service.ImportExcel(path))!;

            Assert.Multiple(() =>
            {
                Assert.That(exception.Message, Does.Contain("Message ID"));
                Assert.That(exception.Message, Does.Contain("VECTOR__INDEPENDENT_SIG_MSG"));
                Assert.That(exception.Message, Does.Contain("0x40000000"));
                Assert.That(exception.Message, Does.Contain("Data Length 为 0"));
            });
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [TestCase("00")]
    [TestCase("+0")]
    public void ImportExcel_AcceptsEquivalentZeroTextForIndependentContainerDlc(string zeroText)
    {
        string directory = CreateTemporaryDirectory();
        string path = Path.Combine(directory, $"container-dlc-{zeroText.Replace('+', 'p')}.xlsx");
        Dbc source = MakeDbc(
            new[] { Node("ECU") },
            new[]
            {
                Msg(
                    0x40000000,
                    "VECTOR__INDEPENDENT_SIG_MSG",
                    dlc: 0,
                    isExtId: true,
                    signals: new[] { Sig("Status") }),
            });

        try
        {
            var service = new MaintenanceService();
            service.ExportExcel(source, path);
            UpdateWorkbook(path, sheet =>
            {
                int nameColumn = FindHeaderColumn(sheet, "Message Name");
                int dlcColumn = FindHeaderColumn(sheet, "Data Length");
                int messageRow = Enumerable.Range(1, sheet.LastRowNum)
                    .Single(row => sheet.GetRow(row)?.GetCell(nameColumn)?.ToString()
                        == "VECTOR__INDEPENDENT_SIG_MSG");
                sheet.GetRow(messageRow).GetCell(dlcColumn).SetCellValue(zeroText);
            });

            Dbc imported = service.ImportExcel(path);

            Assert.That(imported.Messages.Single().DLC, Is.Zero);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void ImportExcel_AcceptsNumericZeroCellForIndependentContainerDlc()
    {
        string directory = CreateTemporaryDirectory();
        string path = Path.Combine(directory, "container-dlc-numeric-zero.xlsx");
        Dbc source = MakeDbc(
            new[] { Node("ECU") },
            new[]
            {
                Msg(
                    0x40000000,
                    "VECTOR__INDEPENDENT_SIG_MSG",
                    dlc: 0,
                    isExtId: true,
                    signals: new[] { Sig("Status") }),
            });

        try
        {
            var service = new MaintenanceService();
            service.ExportExcel(source, path);
            UpdateWorkbook(path, sheet =>
            {
                int nameColumn = FindHeaderColumn(sheet, "Message Name");
                int dlcColumn = FindHeaderColumn(sheet, "Data Length");
                int messageRow = Enumerable.Range(1, sheet.LastRowNum)
                    .Single(row => sheet.GetRow(row)?.GetCell(nameColumn)?.ToString()
                        == "VECTOR__INDEPENDENT_SIG_MSG");
                sheet.GetRow(messageRow).GetCell(dlcColumn).SetCellValue(0d);
            });

            Dbc imported = service.ImportExcel(path);

            Assert.That(imported.Messages.Single().DLC, Is.Zero);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void ImportExcel_RejectsIndependentContainerIdForOrdinaryMessage()
    {
        string directory = CreateTemporaryDirectory();
        string path = Path.Combine(directory, "ordinary-message-with-container-id.xlsx");
        Dbc source = MakeDbc(
            new[] { Node("ECU") },
            new[] { Msg(0x40000000, "OrdinaryMessage", isExtId: true, signals: new[] { Sig("Status") }) });

        try
        {
            var service = new MaintenanceService();
            Assert.That(
                new ExcelGenerator { IncludeSignalGroupColumns = true }.WriteToFile(source, path),
                Is.EqualTo(WriteStatus.Success));

            InvalidDataException exception = Assert.Throws<InvalidDataException>(() => service.ImportExcel(path))!;

            Assert.That(exception.Message, Does.Contain("Message ID").And.Contain("0x1FFFFFFF"));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void ImportExcel_RejectsIndependentContainerIdWhenContainerDlcIsNonZero()
    {
        string directory = CreateTemporaryDirectory();
        string path = Path.Combine(directory, "container-name-with-nonzero-dlc.xlsx");
        Dbc source = MakeDbc(
            new[] { Node("ECU") },
            new[]
            {
                Msg(
                    0x40000000,
                    "VECTOR__INDEPENDENT_SIG_MSG",
                    dlc: 8,
                    isExtId: true,
                    signals: new[] { Sig("Status") }),
            });

        try
        {
            var service = new MaintenanceService();
            Assert.That(
                new ExcelGenerator { IncludeSignalGroupColumns = true }.WriteToFile(source, path),
                Is.EqualTo(WriteStatus.Success));

            InvalidDataException exception = Assert.Throws<InvalidDataException>(() => service.ImportExcel(path))!;

            Assert.That(exception.Message, Does.Contain("（'Data Length'）").And.Contain("0x40000000"));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void ImportExcel_RejectsIndependentContainerIdWhenZeroDlcMessageHasOrdinaryName()
    {
        string directory = CreateTemporaryDirectory();
        string path = Path.Combine(directory, "zero-dlc-with-ordinary-name.xlsx");
        Dbc source = MakeDbc(
            new[] { Node("ECU") },
            new[]
            {
                Msg(
                    0x40000000,
                    "OrdinaryMessage",
                    dlc: 0,
                    isExtId: true,
                    signals: new[] { Sig("Status") }),
            });

        try
        {
            var service = new MaintenanceService();
            Assert.That(
                new ExcelGenerator { IncludeSignalGroupColumns = true }.WriteToFile(source, path),
                Is.EqualTo(WriteStatus.Success));

            InvalidDataException exception = Assert.Throws<InvalidDataException>(() => service.ImportExcel(path))!;

            Assert.That(exception.Message, Does.Contain("Message ID").And.Contain("0x40000000"));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void ImportExcel_RejectsExtendedMessageIdAboveTwentyNineBits()
    {
        string directory = CreateTemporaryDirectory();
        string path = Path.Combine(directory, "extended-id-above-29-bits.xlsx");
        Dbc source = MakeDbc(
            new[] { Node("ECU") },
            new[] { Msg(0x20000000, "ExtendedMessage", isExtId: true, signals: new[] { Sig("Status") }) });

        try
        {
            var service = new MaintenanceService();
            Assert.That(
                new ExcelGenerator { IncludeSignalGroupColumns = true }.WriteToFile(source, path),
                Is.EqualTo(WriteStatus.Success));

            InvalidDataException exception = Assert.Throws<InvalidDataException>(() => service.ImportExcel(path))!;

            Assert.That(exception.Message, Does.Contain("Message ID").And.Contain("0x1FFFFFFF"));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [TestCase("ExtendedCAN")]
    [TestCase("ExtendedCAN_FD")]
    [TestCase("J1939PG")]
    public void ImportExcel_ExplicitExtendedFrameFormatSetsExtendedIdForLowNumericId(string frameFormat)
    {
        string directory = CreateTemporaryDirectory();
        string path = Path.Combine(directory, $"low-id-{frameFormat}.xlsx");
        Message message = Msg(0x123, "StatusMessage", signals: new[] { Sig("Status") });
        message.CustomProperties["VFrameFormat"] = CreateEnumMessageProperty(
            "VFrameFormat", frameFormat,
            "StandardCAN", "ExtendedCAN", "reserved", "J1939PG",
            "reserved", "reserved", "reserved", "reserved",
            "reserved", "reserved", "reserved", "reserved",
            "reserved", "reserved", "StandardCAN_FD", "ExtendedCAN_FD");

        try
        {
            new MaintenanceService().ExportExcel(
                MakeDbc(new[] { Node("ECU") }, new[] { message }), path);

            Dbc imported = new MaintenanceService().ImportExcel(path);

            Assert.That(imported.Messages.Single().IsExtID, Is.True);

            using var writer = new StringWriter(CultureInfo.InvariantCulture);
            DbcGenerator.WriteToWriter(imported, writer);
            Dbc reparsed = StrictDbcParser.ParseText(writer.ToString(), $"low-id-{frameFormat}.dbc");
            Assert.Multiple(() =>
            {
                Assert.That(reparsed.Messages.Single().ID, Is.EqualTo(0x123));
                Assert.That(reparsed.Messages.Single().IsExtID, Is.True);
                Assert.That(
                    reparsed.Messages.Single().CustomProperties["VFrameFormat"].EnumCustomProperty.Value,
                    Is.EqualTo(frameFormat));
            });
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [TestCase("StandardCAN")]
    [TestCase("StandardCAN_FD")]
    public void ImportExcel_RejectsStandardFrameFormatWithIdAboveElevenBits(string frameFormat)
    {
        string directory = CreateTemporaryDirectory();
        string path = Path.Combine(directory, $"invalid-standard-{frameFormat}.xlsx");
        Message message = Msg(0x123, "StatusMessage", signals: new[] { Sig("Status") });
        message.CustomProperties["VFrameFormat"] = CreateEnumMessageProperty(
            "VFrameFormat", frameFormat,
            "StandardCAN", "ExtendedCAN", "reserved", "J1939PG",
            "reserved", "reserved", "reserved", "reserved",
            "reserved", "reserved", "reserved", "reserved",
            "reserved", "reserved", "StandardCAN_FD", "ExtendedCAN_FD");

        try
        {
            var service = new MaintenanceService();
            service.ExportExcel(MakeDbc(new[] { Node("ECU") }, new[] { message }), path);
            UpdateWorkbook(path, sheet =>
            {
                int idColumn = FindHeaderColumn(sheet, "Message ID");
                int nameColumn = FindHeaderColumn(sheet, "Message Name");
                int row = Enumerable.Range(1, sheet.LastRowNum)
                    .Single(index => !string.IsNullOrWhiteSpace(sheet.GetRow(index)?.GetCell(nameColumn)?.ToString()));
                sheet.GetRow(row).GetCell(idColumn).SetCellValue("0x18FF01AA");
            });

            InvalidDataException exception = Assert.Throws<InvalidDataException>(() => service.ImportExcel(path))!;
            Assert.Multiple(() =>
            {
                Assert.That(exception.Message, Does.Contain("Message ID"));
                Assert.That(exception.Message, Does.Contain(frameFormat));
                Assert.That(exception.Message, Does.Contain("11 位 CAN ID"));
            });
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    [NonParallelizable]
    public void DbcGenerator_FloatDefinitionsAndValuesRoundTripInvariantForAllObjectTypes()
    {
        CultureInfo originalCulture = CultureInfo.CurrentCulture;
        CultureInfo originalUiCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo culture = new("de-DE");
            CultureInfo.CurrentCulture = culture;
            CultureInfo.CurrentUICulture = culture;

            Node node = Node("ECU");
            Message message = Msg(0x123, "StatusMessage", signals: new[] { Sig("Status") });
            Signal signal = message.Signals.Single();
            node.CustomProperties["NodeFloat"] = CreateFloatProperty("NodeFloat", -2.5, 8.75, -1.25, 3.5);
            message.CustomProperties["MessageFloat"] = CreateFloatProperty("MessageFloat", -3.25, 9.5, -0.5, 4.75);
            signal.CustomProperties["SignalFloat"] = CreateFloatProperty("SignalFloat", -4.5, 10.25, 0.25, 5.5);
            CustomProperty global = CreateFloatProperty("GlobalFloat", -5.75, 11.5, 1.25, 6.75);
            Dbc source = new(new[] { node }, new[] { message }, Array.Empty<EnvironmentVariable>(), new[] { global });

            using var writer = new StringWriter(CultureInfo.InvariantCulture);
            DbcGenerator.WriteToWriter(source, writer);
            string generated = writer.ToString();
            Dbc reparsed = StrictDbcParser.ParseText(generated, "float-properties.dbc");

            Assert.Multiple(() =>
            {
                Assert.That(generated, Does.Contain("FLOAT -2.5 8.75"));
                Assert.That(generated, Does.Contain("FLOAT -3.25 9.5"));
                Assert.That(generated, Does.Contain("FLOAT -4.5 10.25"));
                Assert.That(generated, Does.Contain("FLOAT -5.75 11.5"));
                AssertFloatProperty(reparsed.Nodes.Single().CustomProperties["NodeFloat"], -2.5, 8.75, -1.25, 3.5);
                AssertFloatProperty(reparsed.Messages.Single().CustomProperties["MessageFloat"], -3.25, 9.5, -0.5, 4.75);
                AssertFloatProperty(reparsed.Messages.Single().Signals.Single().CustomProperties["SignalFloat"], -4.5, 10.25, 0.25, 5.5);
                AssertFloatProperty(reparsed.GlobalProperties.Single(), -5.75, 11.5, 1.25, 6.75);
            });
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
            CultureInfo.CurrentUICulture = originalUiCulture;
        }
    }

    [Test]
    public void ExportImport_PreservesEmptyValueTableDescription()
    {
        string directory = CreateTemporaryDirectory();
        string path = Path.Combine(directory, "empty-value-table-description.xlsx");
        Signal signal = Sig("Status");
        signal.ValueTableMap = new Dictionary<int, string> { [1] = string.Empty };
        Dbc source = MakeDbc(
            new[] { Node("ECU") },
            new[] { Msg(0x123, "StatusMessage", signals: new[] { signal }) });

        try
        {
            var service = new MaintenanceService();
            service.ExportExcel(source, path);

            Dbc imported = service.ImportExcel(path);

            Assert.That(imported.Messages.Single().Signals.Single().ValueTableMap[1], Is.Empty);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void ExportImport_PreservesSignalDefaultValue()
    {
        string directory = CreateTemporaryDirectory();
        string path = Path.Combine(directory, "default-value.xlsx");
        Signal signal = Sig("Status");
        signal.CustomProperties["GenSigStartValue"] = CreateFloatSignalProperty("GenSigStartValue", 12.5);
        Dbc source = MakeDbc(
            new[] { Node("ECU") },
            new[] { Msg(0x123, "StatusMessage", signals: new[] { signal }) });

        try
        {
            var service = new MaintenanceService();
            service.ExportExcel(source, path);

            Dbc imported = service.ImportExcel(path);

            Assert.That(DiffFormat.SafeInitialValue(imported.Messages.Single().Signals.Single()), Is.EqualTo(12.5));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [TestCase("de-DE")]
    [TestCase("fr-FR")]
    [NonParallelizable]
    public void ExportImport_PreservesDecimalSignalValuesUsingCurrentCulture(string cultureName)
    {
        CultureInfo originalCulture = CultureInfo.CurrentCulture;
        CultureInfo originalUiCulture = CultureInfo.CurrentUICulture;
        string directory = CreateTemporaryDirectory();
        string path = Path.Combine(directory, $"decimal-{cultureName}.xlsx");
        Signal signal = Sig("Temperature");
        signal.Factor = 0.5;
        signal.Offset = -1.25;
        signal.Minimum = -40.5;
        signal.Maximum = 125.75;
        signal.CustomProperties["GenSigStartValue"] = CreateFloatSignalProperty("GenSigStartValue", 12.5);
        Dbc source = MakeDbc(
            new[] { Node("ECU") },
            new[] { Msg(0x123, "StatusMessage", signals: new[] { signal }) });

        try
        {
            CultureInfo culture = new(cultureName);
            CultureInfo.CurrentCulture = culture;
            CultureInfo.CurrentUICulture = culture;
            var service = new MaintenanceService();

            service.ExportExcel(source, path);
            Dbc imported = service.ImportExcel(path);
            Signal importedSignal = imported.Messages.Single().Signals.Single();

            Assert.Multiple(() =>
            {
                Assert.That(importedSignal.Factor, Is.EqualTo(0.5));
                Assert.That(importedSignal.Offset, Is.EqualTo(-1.25));
                Assert.That(importedSignal.Minimum, Is.EqualTo(-40.5));
                Assert.That(importedSignal.Maximum, Is.EqualTo(125.75));
                Assert.That(DiffFormat.SafeInitialValue(importedSignal), Is.EqualTo(5.0));
            });
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
            CultureInfo.CurrentUICulture = originalUiCulture;
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void ImportExcel_LoadsFirstSheetAndOptionalColumns()
    {
        string directory = CreateTemporaryDirectory();
        string path = Path.Combine(directory, "optional-columns.xlsx");

        try
        {
            Signal mux = Sig("Mode", startBit: 0, length: 4);
            mux.Multiplexing = "M";
            Signal payload = Sig("Payload", startBit: 8, length: 8);
            payload.Multiplexing = "m1";
            payload.MultiplexRanges.Add(new SignalMultiplexRange(
                "Mode",
                new[] { new MultiplexRange(1, 3) }));
            Message message = Msg(0x123, "MuxMessage", signals: new[] { mux, payload });
            message.SignalGroups.Add(new SignalGroup("PayloadGroup", 2, new[] { "Payload" }));
            Dbc source = MakeDbc(new[] { Node("ECU") }, new[] { message });

            WriteStatus writeStatus = new ExcelGenerator().WriteToFile(source, path);
            Assert.That(writeStatus, Is.EqualTo(WriteStatus.Success));

            Dbc imported = new MaintenanceService().ImportExcel(path);

            Message importedMessage = imported.Messages.Single();
            Signal importedMux = importedMessage.Signals.Single(signal => signal.Name == "Mode");
            Signal importedPayload = importedMessage.Signals.Single(signal => signal.Name == "Payload");
            Assert.Multiple(() =>
            {
                Assert.That(importedMessage.Name, Is.EqualTo("MuxMessage"));
                Assert.That(importedMux.Multiplexing, Is.EqualTo("M"));
                Assert.That(importedPayload.Multiplexing, Is.EqualTo("m1"));
                Assert.That(importedPayload.MultiplexRanges.Single().MultiplexorSignalName, Is.EqualTo("Mode"));
                Assert.That(importedPayload.MultiplexRanges.Single().Ranges.Single().From, Is.EqualTo(1));
                Assert.That(importedPayload.MultiplexRanges.Single().Ranges.Single().To, Is.EqualTo(3));
                Assert.That(importedMessage.SignalGroups.Single().Name, Is.EqualTo("PayloadGroup"));
                Assert.That(importedMessage.SignalGroups.Single().Repetitions, Is.EqualTo(2));
                Assert.That(importedMessage.SignalGroups.Single().SignalNames, Is.EqualTo(new[] { "Payload" }));
            });
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void ImportExcel_RejectsOptionalColumnsOutOfStandardOrder()
    {
        string directory = CreateTemporaryDirectory();
        string path = Path.Combine(directory, "optional-columns-out-of-order.xlsx");
        Dbc source = MakeDbc(
            new[] { Node("ECU") },
            new[] { Msg(0x123, "StatusMessage", signals: new[] { Sig("Status") }) });

        try
        {
            Assert.That(new ExcelGenerator { IncludeSignalGroupColumns = true }.WriteToFile(source, path),
                Is.EqualTo(WriteStatus.Success));
            UpdateWorkbook(path, sheet =>
            {
                int multiplexing = FindHeaderColumn(sheet, "Multiplexing");
                int ranges = FindHeaderColumn(sheet, "Multiplex Ranges");
                sheet.GetRow(0).GetCell(multiplexing).SetCellValue("Multiplex Ranges");
                sheet.GetRow(0).GetCell(ranges).SetCellValue("Multiplexing");
            });

            InvalidDataException exception = Assert.Throws<InvalidDataException>(
                () => new MaintenanceService().ImportExcel(path))!;

            Assert.Multiple(() =>
            {
                Assert.That(exception.Message, Does.Contain("Multiplex Ranges"));
                Assert.That(exception.Message, Does.Contain("Multiplexing"));
                Assert.That(exception.Message, Does.Contain("顺序错误"));
            });
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [TestCase("Multiplexing")]
    [TestCase("Multiplex Ranges")]
    [TestCase("Signal Groups")]
    [TestCase("Multiplexing|Signal Groups")]
    public void ImportExcel_AcceptsOptionalColumnSubsetsInRelativeOrder(string headerList)
    {
        string[] retainedHeaders = headerList.Split('|');
        string directory = CreateTemporaryDirectory();
        string path = Path.Combine(directory, "optional-column-subset.xlsx");
        Signal mux = Sig("Mode", startBit: 0, length: 4);
        mux.Multiplexing = "M";
        Signal payload = Sig("Payload", startBit: 8, length: 8);
        payload.Multiplexing = "m1";
        payload.MultiplexRanges.Add(new SignalMultiplexRange(
            "Mode", new[] { new MultiplexRange(1, 3) }));
        Message message = Msg(0x123, "MuxMessage", signals: new[] { mux, payload });
        message.SignalGroups.Add(new SignalGroup("PayloadGroup", 2, new[] { "Payload" }));

        try
        {
            Assert.That(new ExcelGenerator { IncludeSignalGroupColumns = true }.WriteToFile(
                MakeDbc(new[] { Node("ECU") }, new[] { message }), path), Is.EqualTo(WriteStatus.Success));
            UpdateWorkbook(path, sheet => RetainOptionalColumns(sheet, retainedHeaders));

            Dbc imported = new MaintenanceService().ImportExcel(path);
            Message importedMessage = imported.Messages.Single();
            Signal importedMux = importedMessage.Signals.Single(signal => signal.Name == "Mode");
            Signal importedPayload = importedMessage.Signals.Single(signal => signal.Name == "Payload");

            Assert.Multiple(() =>
            {
                Assert.That(importedMux.Multiplexing,
                    Is.EqualTo(retainedHeaders.Contains("Multiplexing") ? "M" : string.Empty));
                Assert.That(importedPayload.MultiplexRanges.Count,
                    Is.EqualTo(retainedHeaders.Contains("Multiplex Ranges") ? 1 : 0));
                Assert.That(importedMessage.SignalGroups.Count,
                    Is.EqualTo(retainedHeaders.Contains("Signal Groups") ? 1 : 0));
            });
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [TestCase("Signal Groups|Multiplexing")]
    [TestCase("Multiplex Ranges|Multiplexing")]
    public void ImportExcel_RejectsOptionalColumnIndexRegression(string headerList)
    {
        AssertOptionalColumnOrderRejected(headerList.Split('|'), "顺序错误");
    }

    [TestCase("Multiplexing|Multiplexing")]
    [TestCase("Signal Groups|Signal Groups")]
    public void ImportExcel_RejectsDuplicateOptionalColumn(string headerList)
    {
        AssertOptionalColumnOrderRejected(headerList.Split('|'), "重复");
    }

    [TestCase("Signal Groups|Multiplexing")]
    [TestCase("Multiplexing|Multiplexing")]
    public void InvalidOptionalColumnOrderFailsMaintenanceAndDirectExcelParser(string headerList)
    {
        string[] headers = headerList.Split('|');
        string directory = CreateTemporaryDirectory();
        string path = Path.Combine(directory, "invalid-optional-columns-direct.xlsx");
        Dbc source = MakeDbc(
            new[] { Node("ECU") },
            new[] { Msg(0x123, "StatusMessage", signals: new[] { Sig("Status") }) });
        try
        {
            Assert.That(new ExcelGenerator { IncludeSignalGroupColumns = true }.WriteToFile(source, path),
                Is.EqualTo(WriteStatus.Success));
            UpdateWorkbook(path, sheet => RetainOptionalColumns(sheet, headers));

            Assert.That(
                () => new MaintenanceService().ImportExcel(path),
                Throws.TypeOf<InvalidDataException>());

            var observer = new SimpleFailureObserver();
            var parser = new ExcelParser(observer) { ParseSignalGroupColumns = true };
            ExcelParserState state = parser.ParseFirstSheetFromPath(path, out Dbc parsed);

            Assert.Multiple(() =>
            {
                Assert.That(state, Is.EqualTo(ExcelParserState.FormatError));
                Assert.That(parsed, Is.Null);
                Assert.That(observer.GetErrorList(), Is.Not.Empty);
            });
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void ImportExcel_RejectsInvalidSecondMessageIdWithCellLocation()
    {
        string directory = CreateTemporaryDirectory();
        string path = Path.Combine(directory, "bad-id.xlsx");
        Dbc source = MakeDbc(
            new[] { Node("ECU") },
            new[]
            {
                Msg(0x100, "First", signals: new[] { Sig("FirstSignal") }),
                Msg(0x200, "Second", signals: new[] { Sig("SecondSignal") }),
            });

        try
        {
            Assert.That(new ExcelGenerator().WriteToFile(source, path), Is.EqualTo(WriteStatus.Success));
            UpdateWorkbook(path, sheet =>
            {
                int nameColumn = FindHeaderColumn(sheet, "Message Name");
                int idColumn = FindHeaderColumn(sheet, "Message ID");
                var messageRows = Enumerable.Range(1, sheet.LastRowNum)
                    .Where(row => !string.IsNullOrWhiteSpace(sheet.GetRow(row)?.GetCell(nameColumn)?.ToString()))
                    .ToArray();
                sheet.GetRow(messageRows[1]).GetCell(idColumn).SetCellValue("not-an-id");
            });

            InvalidDataException exception = Assert.Throws<InvalidDataException>(
                () => new MaintenanceService().ImportExcel(path))!;

            Assert.Multiple(() =>
            {
                Assert.That(exception.Message, Does.Contain("Matrix"));
                Assert.That(exception.Message, Does.Contain("Message ID"));
                Assert.That(exception.Message, Does.Match("第 [0-9]+ 行"));
            });
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void ImportExcel_RejectsMissingRequiredColumn()
    {
        string directory = CreateTemporaryDirectory();
        string path = Path.Combine(directory, "missing-column.xlsx");
        Dbc source = MakeDbc(
            new[] { Node("ECU") },
            new[] { Msg(0x100, "Message", signals: new[] { Sig("Signal") }) });

        try
        {
            Assert.That(new ExcelGenerator().WriteToFile(source, path), Is.EqualTo(WriteStatus.Success));
            UpdateWorkbook(path, sheet =>
            {
                int signalNameColumn = FindHeaderColumn(sheet, "Signal Name");
                sheet.GetRow(0).GetCell(signalNameColumn).SetCellValue(string.Empty);
            });

            InvalidDataException exception = Assert.Throws<InvalidDataException>(
                () => new MaintenanceService().ImportExcel(path))!;
            Assert.Multiple(() =>
            {
                Assert.That(exception.Message, Does.Contain("Matrix"));
                Assert.That(exception.Message, Does.Contain("Signal Name"));
                Assert.That(exception.Message, Does.Contain("列"));
            });
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void ImportExcel_RejectsInvalidNodeHeader()
    {
        string directory = CreateTemporaryDirectory();
        string path = Path.Combine(directory, "bad-node.xlsx");
        Dbc source = MakeDbc(
            new[] { Node("ECU") },
            new[] { Msg(0x100, "Message", signals: new[] { Sig("Signal") }) });

        try
        {
            Assert.That(new ExcelGenerator().WriteToFile(source, path), Is.EqualTo(WriteStatus.Success));
            UpdateWorkbook(path, sheet =>
            {
                int nodeColumn = FindHeaderColumn(sheet, "ECU");
                sheet.GetRow(0).GetCell(nodeColumn).SetCellValue("Bad Node");
            });

            InvalidDataException exception = Assert.Throws<InvalidDataException>(
                () => new MaintenanceService().ImportExcel(path))!;
            Assert.Multiple(() =>
            {
                Assert.That(exception.Message, Does.Contain("Matrix"));
                Assert.That(exception.Message, Does.Contain("Bad Node"));
                Assert.That(exception.Message, Does.Contain("列"));
            });
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [TestCase("Minimum Physical", "not-a-number")]
    [TestCase("Maximum Physical", "not-a-number")]
    [TestCase("Default Value", "not-a-number")]
    [TestCase("Value Table", "1:MissingHexPrefix")]
    [TestCase("Multiplexing", "branch-one")]
    [TestCase("Multiplex Ranges", "Mode:not-a-range")]
    [TestCase("Signal Groups", "Bad Group!")]
    public void ImportExcel_RejectsInvalidOptionalSignalCellWithLocation(
        string headerName,
        string invalidValue)
    {
        string directory = CreateTemporaryDirectory();
        string path = Path.Combine(directory, "bad-signal-cell.xlsx");
        Signal first = Sig("First", startBit: 0);
        Signal second = Sig("Second", startBit: 8);
        Dbc source = MakeDbc(
            new[] { Node("ECU") },
            new[] { Msg(0x100, "Message", signals: new[] { first, second }) });

        try
        {
            Assert.That(new ExcelGenerator().WriteToFile(source, path), Is.EqualTo(WriteStatus.Success));
            int invalidRow = -1;
            int invalidColumn = -1;
            UpdateWorkbook(path, sheet =>
            {
                int signalNameColumn = FindHeaderColumn(sheet, "Signal Name");
                invalidColumn = FindHeaderColumn(sheet, headerName);
                invalidRow = Enumerable.Range(1, sheet.LastRowNum)
                    .Single(row => sheet.GetRow(row)?.GetCell(signalNameColumn)?.ToString() == "Second");
                sheet.GetRow(invalidRow).GetCell(invalidColumn, NPOI.SS.UserModel.MissingCellPolicy.CREATE_NULL_AS_BLANK)
                    .SetCellValue(invalidValue);
            });

            InvalidDataException exception = Assert.Throws<InvalidDataException>(
                () => new MaintenanceService().ImportExcel(path))!;

            Assert.Multiple(() =>
            {
                Assert.That(exception.Message, Does.Contain("Matrix"));
                Assert.That(exception.Message, Does.Contain($"第 {invalidRow + 1} 行"));
                Assert.That(exception.Message, Does.Contain($"第 {invalidColumn + 1} 列"));
                Assert.That(exception.Message, Does.Contain(headerName));
                Assert.That(exception.Message, Does.Contain(invalidValue));
            });
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [TestCase(true, "R")]
    [TestCase(false, "S")]
    [TestCase(false, "unexpected")]
    public void ImportExcel_RejectsInvalidNodeMarkerWithLocation(bool messageRow, string invalidValue)
    {
        string directory = CreateTemporaryDirectory();
        string path = Path.Combine(directory, "bad-node-marker.xlsx");
        Dbc source = MakeDbc(
            new[] { Node("ECU") },
            new[] { Msg(0x100, "Message", signals: new[] { Sig("Signal") }) });

        try
        {
            Assert.That(new ExcelGenerator().WriteToFile(source, path), Is.EqualTo(WriteStatus.Success));
            int invalidRow = -1;
            int invalidColumn = -1;
            UpdateWorkbook(path, sheet =>
            {
                int messageNameColumn = FindHeaderColumn(sheet, "Message Name");
                invalidColumn = FindHeaderColumn(sheet, "ECU");
                invalidRow = Enumerable.Range(1, sheet.LastRowNum)
                    .Single(row => messageRow == !string.IsNullOrWhiteSpace(
                        sheet.GetRow(row)?.GetCell(messageNameColumn)?.ToString()));
                sheet.GetRow(invalidRow).GetCell(invalidColumn, NPOI.SS.UserModel.MissingCellPolicy.CREATE_NULL_AS_BLANK)
                    .SetCellValue(invalidValue);
            });

            InvalidDataException exception = Assert.Throws<InvalidDataException>(
                () => new MaintenanceService().ImportExcel(path))!;
            Assert.Multiple(() =>
            {
                Assert.That(exception.Message, Does.Contain("Matrix"));
                Assert.That(exception.Message, Does.Contain($"第 {invalidRow + 1} 行"));
                Assert.That(exception.Message, Does.Contain($"第 {invalidColumn + 1} 列"));
                Assert.That(exception.Message, Does.Contain("ECU"));
                Assert.That(exception.Message, Does.Contain(invalidValue));
            });
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void ImportExcel_RejectsInvalidMessageCycleTimeWithLocation()
    {
        string directory = CreateTemporaryDirectory();
        string path = Path.Combine(directory, "bad-cycle.xlsx");
        Dbc source = MakeDbc(
            new[] { Node("ECU") },
            new[] { Msg(0x100, "Message", signals: new[] { Sig("Signal") }) });

        try
        {
            Assert.That(new ExcelGenerator().WriteToFile(source, path), Is.EqualTo(WriteStatus.Success));
            int row = -1;
            int column = -1;
            UpdateWorkbook(path, sheet =>
            {
                int messageNameColumn = FindHeaderColumn(sheet, "Message Name");
                column = FindHeaderColumn(sheet, "Cycle Time");
                row = Enumerable.Range(1, sheet.LastRowNum)
                    .Single(index => !string.IsNullOrWhiteSpace(sheet.GetRow(index)?.GetCell(messageNameColumn)?.ToString()));
                sheet.GetRow(row).GetCell(column).SetCellValue("bad-cycle");
            });

            InvalidDataException exception = Assert.Throws<InvalidDataException>(
                () => new MaintenanceService().ImportExcel(path))!;
            Assert.Multiple(() =>
            {
                Assert.That(exception.Message, Does.Contain($"第 {row + 1} 行"));
                Assert.That(exception.Message, Does.Contain($"第 {column + 1} 列"));
                Assert.That(exception.Message, Does.Contain("Cycle Time"));
                Assert.That(exception.Message, Does.Contain("bad-cycle"));
            });
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void ExportExcel_WritesRoundTripWorkbook()
    {
        string directory = CreateTemporaryDirectory();
        string path = Path.Combine(directory, "round-trip.xlsx");

        try
        {
            Signal payload = Sig("Payload", startBit: 8, factor: 0.5, unit: "km/h");
            payload.Multiplexing = "m1";
            payload.MultiplexRanges.Add(new SignalMultiplexRange(
                "Mode",
                new[] { new MultiplexRange(1, 2) }));
            Signal mode = Sig("Mode", startBit: 0, length: 4);
            mode.Multiplexing = "M";
            Message sourceMessage = Msg(0x321, "VehicleStatus", signals: new[] { payload, mode });
            sourceMessage.SignalGroups.Add(new SignalGroup("PayloadGroup", 1, new[] { "Payload" }));
            Dbc source = MakeDbc(
                new[] { Node("ECU") },
                new[] { sourceMessage });
            Signal[] originalOrder = sourceMessage.Signals.ToArray();
            var service = new MaintenanceService();

            service.ExportExcel(source, path);
            Dbc roundTrip = service.ImportExcel(path);

            Message message = roundTrip.Messages.Single();
            Signal roundTripPayload = message.Signals.Single(signal => signal.Name == "Payload");
            Assert.Multiple(() =>
            {
                Assert.That(sourceMessage.Signals, Is.EqualTo(originalOrder));
                Assert.That(sourceMessage.Signals[0], Is.SameAs(payload));
                Assert.That(sourceMessage.Signals[1], Is.SameAs(mode));
                Assert.That(message.ID, Is.EqualTo(0x321));
                Assert.That(message.Name, Is.EqualTo("VehicleStatus"));
                Assert.That(roundTripPayload.Factor, Is.EqualTo(0.5));
                Assert.That(roundTripPayload.Unit, Is.EqualTo("km/h"));
                Assert.That(roundTripPayload.Multiplexing, Is.EqualTo("m1"));
                Assert.That(roundTripPayload.MultiplexRanges.Single().Ranges.Single().From, Is.EqualTo(1));
                Assert.That(message.SignalGroups.Single().Name, Is.EqualTo("PayloadGroup"));
            });
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void ExportExcel_AutoFitsMatrixColumnsAndWrapsBoundedLongTextWithoutBreakingRoundTrip()
    {
        const int widthUnit = 256;
        string longDescription = string.Concat(Enumerable.Repeat("超长信号说明Description;", 40));
        Signal signal = Sig(
            "VehicleStatusSignalWithLongName",
            startBit: 0,
            length: 8,
            factor: 0.5,
            unit: "km/h");
        signal.Comment = longDescription;
        signal.ValueTableMap = Enumerable.Range(0, 30)
            .ToDictionary(value => value, value => $"状态{value}-{longDescription}");
        signal.Multiplexing = "m1";
        signal.MultiplexRanges.Add(new SignalMultiplexRange(
            "ModeSelectorWithLongName",
            new[] { new MultiplexRange(1, 200) }));
        Message message = Msg(
            0x321,
            "VehicleStatusMessageWithLongName",
            dlc: 8,
            signals: new[] { signal });
        message.SignalGroups.Add(new SignalGroup(
            "VehicleStatusSignalGroupWithLongName",
            1,
            new[] { signal.Name }));
        Dbc source = MakeDbc(new[] { Node("ECU") }, new[] { message });
        string directory = CreateTemporaryDirectory();
        string path = Path.Combine(directory, "adaptive-width.xlsx");

        try
        {
            var service = new MaintenanceService();
            service.ExportExcel(source, path);

            using (var input = File.OpenRead(path))
            using (var workbook = new XSSFWorkbook(input))
            {
                NPOI.SS.UserModel.ISheet sheet = workbook.GetSheet("Matrix");
                int messageId = FindHeaderColumn(sheet, "Message ID");
                int messageName = FindHeaderColumn(sheet, "Message Name");
                int signalName = FindHeaderColumn(sheet, "Signal Name");
                int description = FindHeaderColumn(sheet, "Description");
                int valueTable = FindHeaderColumn(sheet, "Value Table");
                int multiplexRanges = FindHeaderColumn(sheet, "Multiplex Ranges");
                int signalGroups = FindHeaderColumn(sheet, "Signal Groups");
                int receiverNode = FindHeaderColumn(sheet, "ECU");
                int signalRow = Enumerable.Range(1, sheet.LastRowNum)
                    .Single(row => sheet.GetRow(row).GetCell(signalName).StringCellValue == signal.Name);

                Assert.Multiple(() =>
                {
                    Assert.That(sheet.GetColumnWidth(messageId), Is.InRange(12 * widthUnit, 16 * widthUnit), "ID 列上限应较小");
                    Assert.That(sheet.GetColumnWidth(messageName), Is.InRange(24 * widthUnit, 32 * widthUnit));
                    Assert.That(sheet.GetColumnWidth(signalName), Is.InRange(24 * widthUnit, 32 * widthUnit));
                    Assert.That(sheet.GetColumnWidth(description), Is.InRange(32 * widthUnit, 48 * widthUnit));
                    Assert.That(sheet.GetColumnWidth(valueTable), Is.InRange(32 * widthUnit, 48 * widthUnit));
                    Assert.That(sheet.GetColumnWidth(multiplexRanges), Is.InRange(24 * widthUnit, 40 * widthUnit));
                    Assert.That(sheet.GetColumnWidth(signalGroups), Is.InRange(24 * widthUnit, 40 * widthUnit));
                    Assert.That(sheet.GetColumnWidth(receiverNode), Is.InRange(8 * widthUnit, 24 * widthUnit), "动态节点业务列也应自适应");
                    Assert.That(sheet.GetRow(signalRow).GetCell(description).CellStyle.WrapText, Is.True);
                    Assert.That(sheet.GetRow(signalRow).GetCell(valueTable).CellStyle.WrapText, Is.True);
                    Assert.That(sheet.GetRow(signalRow).GetCell(multiplexRanges).CellStyle.WrapText, Is.True);
                    Assert.That(sheet.GetRow(signalRow).GetCell(signalGroups).CellStyle.WrapText, Is.True);
                    Assert.That(sheet.PaneInformation?.IsFreezePane(), Is.True, "表头冻结窗格不得丢失");
                    Assert.That(sheet.GetRow(signalRow).OutlineLevel, Is.GreaterThan(0), "报文下的信号行分组不得丢失");
                    Assert.That(sheet.GetDataValidations().Count, Is.GreaterThan(0), "下拉数据验证不得丢失");
                });
            }

            Dbc roundTrip = service.ImportExcel(path);
            Signal importedSignal = roundTrip.Messages.Single().Signals.Single();
            Assert.Multiple(() =>
            {
                Assert.That(importedSignal.Comment, Is.EqualTo(longDescription));
                Assert.That(importedSignal.ValueTableMap, Is.EqualTo(signal.ValueTableMap));
                Assert.That(importedSignal.MultiplexRanges.Single().Ranges.Single().To, Is.EqualTo(200));
                Assert.That(roundTrip.Messages.Single().SignalGroups.Single().Name,
                    Is.EqualTo("VehicleStatusSignalGroupWithLongName"));
            });
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void ExportExcel_WritesHiddenEditableWorkbookMetadata()
    {
        string directory = CreateTemporaryDirectory();
        string path = Path.Combine(directory, "metadata.xlsx");
        Dbc source = MakeDbc(
            new[] { Node("ECU") },
            new[] { Msg(0x123, "Message", signals: new[] { Sig("Signal") }) });

        try
        {
            new MaintenanceService().ExportExcel(source, path);

            using var input = File.OpenRead(path);
            using var workbook = new XSSFWorkbook(input);
            NPOI.SS.UserModel.ISheet metadata = workbook.GetSheet("_DBC_WORKBENCH_METADATA");
            int metadataIndex = workbook.GetSheetIndex(metadata);
            var values = Enumerable.Range(0, metadata.LastRowNum + 1)
                .ToDictionary(
                    row => metadata.GetRow(row).GetCell(0).StringCellValue,
                    row => metadata.GetRow(row).GetCell(1).StringCellValue,
                    StringComparer.Ordinal);

            Assert.Multiple(() =>
            {
                Assert.That(metadata, Is.Not.Null);
                Assert.That(workbook.IsSheetHidden(metadataIndex), Is.True);
                Assert.That(values["Product"], Is.EqualTo("DBC Workbench"));
                Assert.That(values["WorkbookType"], Is.EqualTo("DbcEditableMatrix"));
                Assert.That(values["SchemaVersion"], Is.EqualTo("1"));
            });
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void ImportExcel_RejectsNewDiffReportWithChineseWorkbookTypeMessage()
    {
        string directory = CreateTemporaryDirectory();
        string path = Path.Combine(directory, "diff.xlsx");
        Dbc baseline = MakeDbc(new[] { Node("ECU") }, Array.Empty<Message>());
        Dbc revised = MakeDbc(
            new[] { Node("ECU") },
            new[] { Msg(0x123, "Message", signals: new[] { Sig("Signal") }) });

        try
        {
            new DbcWorkbench.Core.Reporters.ExcelDiffReporter()
                .WriteToFile(DbcComparer.Compare(baseline, revised), path, "old.dbc", "new.dbc");

            InvalidDataException exception = Assert.Throws<InvalidDataException>(
                () => new MaintenanceService().ImportExcel(path))!;

            Assert.That(
                exception.Message,
                Is.EqualTo("所选文件是版本对比报告，不能转换为 DBC；请选择 DBC 编辑工作簿。"));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void ImportExcel_RejectsLegacyDiffReportWithChineseWorkbookTypeMessage()
    {
        string directory = CreateTemporaryDirectory();
        string path = Path.Combine(directory, "legacy-diff.xlsx");

        try
        {
            using (var workbook = new XSSFWorkbook())
            {
                NPOI.SS.UserModel.ISheet sheet = workbook.CreateSheet("DBC Diff");
                sheet.CreateRow(0).CreateCell(0).SetCellValue("Category");
                using var output = File.Create(path);
                workbook.Write(output);
            }

            InvalidDataException exception = Assert.Throws<InvalidDataException>(
                () => new MaintenanceService().ImportExcel(path))!;

            Assert.That(
                exception.Message,
                Is.EqualTo("所选文件是版本对比报告，不能转换为 DBC；请选择 DBC 编辑工作簿。"));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void ImportExcel_RejectsOrdinaryWorkbookWithChineseWorkbookTypeMessage()
    {
        string directory = CreateTemporaryDirectory();
        string path = Path.Combine(directory, "ordinary.xlsx");

        try
        {
            using (var workbook = new XSSFWorkbook())
            {
                NPOI.SS.UserModel.ISheet sheet = workbook.CreateSheet("Sheet1");
                sheet.CreateRow(0).CreateCell(0).SetCellValue("Ordinary spreadsheet");
                using var output = File.Create(path);
                workbook.Write(output);
            }

            InvalidDataException exception = Assert.Throws<InvalidDataException>(
                () => new MaintenanceService().ImportExcel(path))!;

            Assert.That(exception.Message, Does.Contain("不是 DBC Workbench 编辑工作簿"));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void ImportExcel_RejectsOrdinaryWorkbookNamedMatrixWithChineseWorkbookTypeMessage()
    {
        string directory = CreateTemporaryDirectory();
        string path = Path.Combine(directory, "ordinary-matrix.xlsx");

        try
        {
            using (var workbook = new XSSFWorkbook())
            {
                NPOI.SS.UserModel.ISheet sheet = workbook.CreateSheet("Matrix");
                sheet.CreateRow(0).CreateCell(0).SetCellValue("Ordinary spreadsheet");
                using var output = File.Create(path);
                workbook.Write(output);
            }

            InvalidDataException exception = Assert.Throws<InvalidDataException>(
                () => new MaintenanceService().ImportExcel(path))!;

            Assert.That(exception.Message, Does.Contain("不是 DBC Workbench 编辑工作簿"));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void ImportExcel_RejectsDamagedWorkbookWithChineseWorkbookTypeMessage()
    {
        string directory = CreateTemporaryDirectory();
        string path = Path.Combine(directory, "damaged.xlsx");

        try
        {
            File.WriteAllText(path, "not an Excel workbook");

            InvalidDataException exception = Assert.Throws<InvalidDataException>(
                () => new MaintenanceService().ImportExcel(path))!;

            Assert.That(exception.Message, Does.Contain("不是 DBC Workbench 编辑工作簿"));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void ImportExcel_ReportsEditableWorkbookStructureErrorsInChinese()
    {
        string directory = CreateTemporaryDirectory();
        string path = Path.Combine(directory, "invalid-node.xlsx");
        Dbc source = MakeDbc(new[] { Node("ECU") }, new[] { Msg(0x123, "Status") });

        try
        {
            new MaintenanceService().ExportExcel(source, path);
            UpdateWorkbookFile(path, workbook =>
            {
                NPOI.SS.UserModel.IRow header = workbook.GetSheetAt(0).GetRow(0);
                header.GetCell(header.LastCellNum - 1).SetCellValue("bad node!");
            });

            InvalidDataException exception = Assert.Throws<InvalidDataException>(
                () => new MaintenanceService().ImportExcel(path))!;

            Assert.Multiple(() =>
            {
                Assert.That(exception.Message, Does.Contain("节点名称必须是有效的 DBC 标识符"));
                Assert.That(exception.Message,
                    Does.Not.Contain("must").And.Not.Contain("required").And.Not.Contain("Workbook"));
            });
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void ImportExcel_DoesNotTrustForgedEditableMetadataOnOrdinaryWorkbook()
    {
        string directory = CreateTemporaryDirectory();
        string path = Path.Combine(directory, "forged-editable.xlsx");

        try
        {
            using (var workbook = new XSSFWorkbook())
            {
                workbook.CreateSheet("Sheet1").CreateRow(0).CreateCell(0)
                    .SetCellValue("Ordinary spreadsheet");
                WriteWorkbookMetadata(workbook, "DbcEditableMatrix");
                using var output = File.Create(path);
                workbook.Write(output);
            }

            InvalidDataException exception = Assert.Throws<InvalidDataException>(
                () => new MaintenanceService().ImportExcel(path))!;

            Assert.That(exception.Message, Does.Contain("不是 DBC Workbench 编辑工作簿"));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void ImportExcel_UsesLegacyDiffStructureWhenMetadataFalselyClaimsEditable()
    {
        string directory = CreateTemporaryDirectory();
        string path = Path.Combine(directory, "forged-editable-diff.xlsx");

        try
        {
            using (var workbook = new XSSFWorkbook())
            {
                workbook.CreateSheet("DBC Diff").CreateRow(0).CreateCell(0)
                    .SetCellValue("Category");
                WriteWorkbookMetadata(workbook, "DbcEditableMatrix");
                using var output = File.Create(path);
                workbook.Write(output);
            }

            InvalidDataException exception = Assert.Throws<InvalidDataException>(
                () => new MaintenanceService().ImportExcel(path))!;

            Assert.That(
                exception.Message,
                Is.EqualTo("所选文件是版本对比报告，不能转换为 DBC；请选择 DBC 编辑工作簿。"));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void ImportExcel_UsesMatrixStructureWhenMetadataFalselyClaimsDiffReport()
    {
        string directory = CreateTemporaryDirectory();
        string path = Path.Combine(directory, "forged-diff-matrix.xlsx");
        Dbc source = MakeDbc(
            new[] { Node("ECU") },
            new[] { Msg(0x123, "Message", signals: new[] { Sig("Signal") }) });

        try
        {
            new MaintenanceService().ExportExcel(source, path);
            UpdateWorkbookFile(path, workbook => WriteWorkbookMetadata(workbook, "DbcDiffReport"));

            Dbc imported = new MaintenanceService().ImportExcel(path);

            Assert.That(imported.Messages.Single().Name, Is.EqualTo("Message"));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void ImportExcel_UsesFirstBusinessSheetWhenMetadataSheetIsFirst()
    {
        string directory = CreateTemporaryDirectory();
        string path = Path.Combine(directory, "metadata-first.xlsx");
        Dbc source = MakeDbc(
            new[] { Node("ECU") },
            new[] { Msg(0x123, "Message", signals: new[] { Sig("Signal") }) });

        try
        {
            new MaintenanceService().ExportExcel(source, path);
            UpdateWorkbookFile(path, workbook =>
                workbook.SetSheetOrder("_DBC_WORKBENCH_METADATA", 0));

            Dbc imported = new MaintenanceService().ImportExcel(path);

            Assert.That(imported.Messages.Single().Name, Is.EqualTo("Message"));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [TestCase(".XLS")]
    [TestCase(".XLSX")]
    public void ImportExcel_AcceptsUppercaseWorkbookExtension(string uppercaseExtension)
    {
        string directory = CreateTemporaryDirectory();
        string lowercasePath = Path.Combine(
            directory,
            $"source{uppercaseExtension.ToLowerInvariant()}");
        string uppercasePath = Path.Combine(directory, $"source{uppercaseExtension}");
        Dbc source = MakeDbc(
            new[] { Node("ECU") },
            new[] { Msg(0x123, "Message", signals: new[] { Sig("Signal") }) });

        try
        {
            new MaintenanceService().ExportExcel(source, lowercasePath);
            File.Move(lowercasePath, uppercasePath);

            Dbc imported = new MaintenanceService().ImportExcel(uppercasePath);

            Assert.That(imported.Messages.Single().Name, Is.EqualTo("Message"));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [TestCase("Frame Format")]
    [TestCase("Description")]
    [TestCase("Factor")]
    [TestCase("Unit")]
    public void ImportExcel_LegacyMatrixWithPhysicallyDeletedMiddleColumnKeepsPreciseValidationError(
        string deletedHeader)
    {
        string directory = CreateTemporaryDirectory();
        string path = Path.Combine(directory, "legacy-missing-description.xlsx");
        Dbc source = MakeDbc(
            new[] { Node("ECU") },
            new[] { Msg(0x123, "Message", signals: new[] { Sig("Signal") }) });

        try
        {
            Assert.That(new ExcelGenerator { IncludeSignalGroupColumns = true }.WriteToFile(source, path),
                Is.EqualTo(WriteStatus.Success));
            UpdateWorkbook(path, sheet => DeleteColumn(sheet, FindHeaderColumn(sheet, deletedHeader)));

            InvalidDataException exception = Assert.Throws<InvalidDataException>(
                () => new MaintenanceService().ImportExcel(path))!;

            Assert.Multiple(() =>
            {
                Assert.That(exception.Message, Does.Contain("Matrix"));
                Assert.That(exception.Message, Does.Contain(deletedHeader));
                Assert.That(exception.Message, Does.Contain("列"));
            });
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void ExportExcel_FailureDoesNotReplaceExistingTarget()
    {
        string directory = CreateTemporaryDirectory();
        string path = Path.Combine(directory, "existing.xlsx");
        Directory.CreateDirectory(path);
        string marker = Path.Combine(path, "marker.txt");
        byte[] original = "existing target"u8.ToArray();
        File.WriteAllBytes(marker, original);
        Dbc source = MakeDbc(
            new[] { Node("ECU") },
            new[] { Msg(0x123, "Message", signals: new[] { Sig("Signal") }) });

        try
        {
            var service = new MaintenanceService();

            Exception? exception = Assert.Catch(
                () => service.ExportExcel(source, path));

            Assert.Multiple(() =>
            {
                Assert.That(exception, Is.Not.Null);
                Assert.That(Directory.Exists(path), Is.True);
                Assert.That(File.ReadAllBytes(marker), Is.EqualTo(original));
                Assert.That(Directory.EnumerateFileSystemEntries(directory), Is.EqualTo(new[] { path }));
                Assert.That(Directory.EnumerateFiles(path), Is.EqualTo(new[] { marker }));
            });
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void AnalyzeMerge_ReportsDuplicateNodeMessageNameAndFrameIdentity()
    {
        Dbc first = MakeDbc(
            new[] { Node("SharedNode") },
            new[]
            {
                Msg(0x100, "SharedMessage"),
                Msg(0x200, "FirstFrameName", isExtId: true),
            });
        Dbc second = MakeDbc(
            new[] { Node("SharedNode") },
            new[]
            {
                Msg(0x101, "SharedMessage"),
                Msg(0x200, "SecondFrameName", isExtId: true),
            });
        var inputs = new[]
        {
            new MergeInput("base.dbc", first),
            new MergeInput("overlay.dbc", second),
        };

        MergeAnalysis analysis = new MaintenanceService().AnalyzeMerge(inputs);

        Assert.That(analysis.Conflicts, Has.Count.EqualTo(3));
        AssertConflict(
            analysis,
            MergeConflictKind.DuplicateNodeName,
            "SharedNode",
            "base.dbc",
            "overlay.dbc");
        AssertConflict(
            analysis,
            MergeConflictKind.DuplicateMessageName,
            "SharedMessage",
            "base.dbc",
            "overlay.dbc");
        AssertConflict(
            analysis,
            MergeConflictKind.DuplicateFrameIdentity,
            "0x200 (extended)",
            "base.dbc",
            "overlay.dbc");
    }

    [Test]
    public void AnalyzeMerge_RejectsBlankSourceNameAndReturnsReadOnlyConflictSnapshot()
    {
        Dbc dbc = MakeDbc(
            new[] { Node("ECU") },
            new[] { Msg(1, "Message", signals: new[] { Sig("Signal") }) });
        var service = new MaintenanceService();

        Assert.That(
            () => service.AnalyzeMerge(new[] { new MergeInput(" ", dbc) }),
            Throws.ArgumentException.With.Message.Contains("来源名称"));

        MergeAnalysis analysis = service.AnalyzeMerge(new[]
        {
            new MergeInput("a.dbc", dbc),
            new MergeInput("b.dbc", dbc),
        });
        Assert.That(analysis.Conflicts, Is.InstanceOf<System.Collections.ObjectModel.ReadOnlyCollection<MergeConflict>>());
        Assert.That(
            () => ((IList<MergeConflict>)analysis.Conflicts).Clear(),
            Throws.TypeOf<NotSupportedException>());
    }

    [Test]
    public void Merge_IdenticalGlobalPropertyFirstWinsAndRoundTrips()
    {
        Dbc first = StrictDbcParser.ParseText(CreateGlobalPropertyDbcText("Alpha"), "first.dbc");
        Dbc second = StrictDbcParser.ParseText(CreateGlobalPropertyDbcText("Alpha", 292, "OtherMessage"), "second.dbc");
        var service = new MaintenanceService();

        MergeResult result = service.Merge(new[]
        {
            new MergeInput("first.dbc", first),
            new MergeInput("second.dbc", second),
        });

        Assert.Multiple(() =>
        {
            Assert.That(result.Dbc.GlobalProperties, Has.Exactly(1).Items);
            Assert.That(result.Dbc.GlobalProperties.Single().StringCustomProperty.Value, Is.EqualTo("Alpha"));
            Assert.That(result.Conflicts.Any(conflict => conflict.IsBlocking), Is.False);
        });

        using var writer = new StringWriter(CultureInfo.InvariantCulture);
        DbcGenerator.WriteToWriter(result.Dbc, writer);
        Dbc reparsed = StrictDbcParser.ParseText(writer.ToString(), "merged.dbc");
        Assert.That(reparsed.GlobalProperties, Has.Exactly(1).Items);
    }

    [Test]
    public void Merge_DifferentGlobalPropertyValueIsBlocking()
    {
        Dbc first = StrictDbcParser.ParseText(CreateGlobalPropertyDbcText("Alpha"), "first.dbc");
        Dbc second = StrictDbcParser.ParseText(CreateGlobalPropertyDbcText("Beta", 292, "OtherMessage"), "second.dbc");
        var inputs = new[]
        {
            new MergeInput("first.dbc", first),
            new MergeInput("second.dbc", second),
        };
        var service = new MaintenanceService();

        MergeAnalysis analysis = service.AnalyzeMerge(inputs);

        MergeConflict conflict = analysis.Conflicts.Single(item => item.Kind == MergeConflictKind.GlobalPropertyValue);
        Assert.Multiple(() =>
        {
            Assert.That(conflict.Identity, Is.EqualTo("ProjectName"));
            Assert.That(conflict.IsBlocking, Is.True);
            Assert.That(conflict.Detail, Does.Contain("属性值"));
            Assert.That(analysis.HasBlockingConflicts, Is.True);
            Assert.That(() => service.Merge(inputs), Throws.InvalidOperationException.With.Message.Contains("ProjectName"));
        });
    }

    [Test]
    public void Merge_DifferentGlobalPropertyDefinitionIsBlocking()
    {
        Dbc first = StrictDbcParser.ParseText(CreateGlobalPropertyDbcText("Alpha"), "first.dbc");
        Dbc second = StrictDbcParser.ParseText(CreateIntegerGlobalPropertyDbcText(), "second.dbc");
        var inputs = new[]
        {
            new MergeInput("first.dbc", first),
            new MergeInput("second.dbc", second),
        };
        var service = new MaintenanceService();

        MergeAnalysis analysis = service.AnalyzeMerge(inputs);

        MergeConflict conflict = analysis.Conflicts.Single(item => item.Kind == MergeConflictKind.GlobalPropertyDefinition);
        Assert.Multiple(() =>
        {
            Assert.That(conflict.Identity, Is.EqualTo("ProjectName"));
            Assert.That(conflict.IsBlocking, Is.True);
            Assert.That(conflict.Detail, Does.Contain("属性定义"));
            Assert.That(analysis.HasBlockingConflicts, Is.True);
            Assert.That(() => service.Merge(inputs), Throws.InvalidOperationException.With.Message.Contains("ProjectName"));
        });
    }

    [Test]
    public void Merge_FirstInputWinsAndRequiresAtLeastTwoInputs()
    {
        Signal firstSignal = Sig("FirstSignal");
        Message firstMessage = Msg(0x100, "SharedMessage", signals: new[] { firstSignal });
        firstMessage.SignalGroups.Add(new SignalGroup("FirstGroup", 1, new[] { "FirstSignal" }));
        var environment = new EnvironmentVariable
        {
            Name = "Temperature",
            Type = EnvDataType.Integer,
            Unit = "degC",
            IntegerEnvironmentVariable = new NumericEnvironmentVariable<int>
            {
                Minimum = -40,
                Maximum = 125,
                Default = 20,
            },
            AccessNodes = new[] { "FirstNode" },
            ValueTableMap = new Dictionary<int, string>(),
        };
        Node firstNode = Node("FirstNode");
        firstNode.EnvironmentVariables.Add(environment.Name, environment);
        var propertyDefinition = new CustomPropertyDefinition(null!)
        {
            Name = "ProjectName",
            DataType = CustomPropertyDataType.String,
            StringCustomProperty = new StringCustomPropertyDefinition { Default = string.Empty },
        };
        var globalProperty = new CustomProperty(propertyDefinition)
        {
            StringCustomProperty = new CustomPropertyValue<string> { Value = "Base" },
        };
        Dbc first = new(
            new[] { firstNode },
            new[] { firstMessage },
            new[] { environment },
            new[] { globalProperty });

        Message losingDuplicate = Msg(0x200, "SharedMessage", signals: new[] { Sig("LosingSignal") });
        Signal uniqueSignal = Sig("UniqueSignal");
        Message uniqueMessage = Msg(0x300, "UniqueMessage", signals: new[] { uniqueSignal });
        Dbc second = MakeDbc(new[] { Node("SecondNode") }, new[] { losingDuplicate, uniqueMessage });
        var inputs = new List<MergeInput>
        {
            new("first.dbc", first),
            new("second.dbc", second),
        };
        var service = new MaintenanceService();

        Assert.That(
            () => service.Merge(new[] { inputs[0] }),
            Throws.ArgumentException.With.Message.Contains("至少需要两个"));

        MergeResult result = service.Merge(inputs);

        Message mergedShared = result.Dbc.Messages.Single(message => message.Name == "SharedMessage");
        Message mergedUnique = result.Dbc.Messages.Single(message => message.Name == "UniqueMessage");
        Assert.Multiple(() =>
        {
            Assert.That(mergedShared.ID, Is.EqualTo(0x100));
            Assert.That(mergedShared.Signals.Single().Name, Is.EqualTo("FirstSignal"));
            Assert.That(mergedShared.SignalGroups.Single().Name, Is.EqualTo("FirstGroup"));
            Assert.That(mergedShared.Signals.Single().Parent, Is.SameAs(mergedShared));
            Assert.That(mergedUnique.Signals.Single().Parent, Is.SameAs(mergedUnique));
            Assert.That(result.Dbc.EnvironmentVariables.Single(), Is.Not.SameAs(environment));
            Assert.That(result.Dbc.Nodes.Single(node => node.Name == "FirstNode"), Is.Not.SameAs(firstNode));
            Assert.That(result.Dbc.Nodes.Single(node => node.Name == "FirstNode").EnvironmentVariables[environment.Name], Is.SameAs(result.Dbc.EnvironmentVariables.Single()));
            Assert.That(result.Dbc.GlobalProperties.Single(), Is.Not.SameAs(globalProperty));
            Assert.That(mergedShared, Is.Not.SameAs(firstMessage));
            Assert.That(mergedShared.Signals.Single(), Is.Not.SameAs(firstSignal));
            Assert.That(result.Conflicts.Any(conflict => conflict.Kind == MergeConflictKind.DuplicateMessageName), Is.True);
            Assert.That(inputs, Has.Count.EqualTo(2));
            Assert.That(first.Messages, Has.Exactly(1).Items);
            Assert.That(second.Messages, Has.Exactly(2).Items);
        });
    }

    [Test]
    public void Merge_DeepCopiesAndNormalizesDuplicateEnvironmentReferences()
    {
        EnvironmentVariable firstEnvironment = CreateIntegerEnvironment("E", 1);
        Node firstNode = Node("FirstNode");
        firstNode.EnvironmentVariables.Add("E", firstEnvironment);
        Dbc first = new(
            new[] { firstNode },
            new[] { Msg(1, "FirstMessage", signals: new[] { Sig("FirstSignal") }) },
            new[] { firstEnvironment },
            Array.Empty<CustomProperty>());

        EnvironmentVariable secondEnvironment = CreateIntegerEnvironment("E", 2);
        Node uniqueSecondNode = Node("UniqueSecondNode");
        uniqueSecondNode.EnvironmentVariables.Add("E", secondEnvironment);
        Dbc second = new(
            new[] { uniqueSecondNode },
            new[] { Msg(2, "SecondMessage", signals: new[] { Sig("SecondSignal") }) },
            new[] { secondEnvironment },
            Array.Empty<CustomProperty>());

        MergeResult result = new MaintenanceService().Merge(new[]
        {
            new MergeInput("first.dbc", first),
            new MergeInput("second.dbc", second),
        });

        EnvironmentVariable mergedEnvironment = result.Dbc.EnvironmentVariables.Single(item => item.Name == "E");
        Node mergedSecondNode = result.Dbc.Nodes.Single(item => item.Name == "UniqueSecondNode");
        Message mergedFirstMessage = result.Dbc.Messages.Single(item => item.Name == "FirstMessage");
        Assert.Multiple(() =>
        {
            Assert.That(mergedEnvironment.IntegerEnvironmentVariable.Default, Is.EqualTo(1));
            Assert.That(mergedEnvironment, Is.Not.SameAs(firstEnvironment));
            Assert.That(mergedEnvironment, Is.Not.SameAs(secondEnvironment));
            Assert.That(mergedSecondNode, Is.Not.SameAs(uniqueSecondNode));
            Assert.That(mergedSecondNode.EnvironmentVariables["E"], Is.SameAs(mergedEnvironment));
            Assert.That(mergedFirstMessage, Is.Not.SameAs(first.Messages.Single()));
            Assert.That(mergedFirstMessage.Signals.Single(), Is.Not.SameAs(first.Messages.Single().Signals.Single()));
        });

        mergedEnvironment.IntegerEnvironmentVariable.Default = 99;
        mergedFirstMessage.Name = "Changed";
        Assert.Multiple(() =>
        {
            Assert.That(firstEnvironment.IntegerEnvironmentVariable.Default, Is.EqualTo(1));
            Assert.That(secondEnvironment.IntegerEnvironmentVariable.Default, Is.EqualTo(2));
            Assert.That(first.Messages.Single().Name, Is.EqualTo("FirstMessage"));
        });
    }

    [Test]
    public void EncodingCatalog_ContainsEveryUpstreamValueAndPrioritizesCommonEncodings()
    {
        TargetEncoding[] upstream = Enum.GetValues<TargetEncoding>();

        IReadOnlyList<EncodingOption> options = EncodingCatalog.Options;

        Assert.Multiple(() =>
        {
            Assert.That(options.Select(option => option.Value), Is.Unique);
            Assert.That(options.Select(option => option.Value), Is.EquivalentTo(upstream));
            Assert.That(
                options.Take(9).Select(option => option.Value.ToString()),
                Is.EqualTo(new[]
                {
                    "UTF_8",
                    "GB18030",
                    "GBK",
                    "GB2312",
                    "UTF_16LE",
                    "UTF_16BE",
                    "Big5",
                    "Shift_JIS",
                    "EUC_KR",
                }),
                string.Join(", ", upstream.Select(value => value.ToString())));
            Assert.That(options.All(option => !string.IsNullOrWhiteSpace(option.DisplayName)), Is.True);
        });
    }

    [Test]
    public void EncodingCatalog_OptionsIsReadOnlyCollection()
    {
        Assert.Multiple(() =>
        {
            Assert.That(EncodingCatalog.Options, Is.InstanceOf<ReadOnlyCollection<EncodingOption>>());
            Assert.That(
                () => ((IList<EncodingOption>)EncodingCatalog.Options).Clear(),
                Throws.TypeOf<NotSupportedException>());
        });
    }

    [Test]
    public void EncodingCatalog_Iso2022CnHasStrictEncodingButMarksUpstreamConverterUnsupported()
    {
        EncodingOption option = EncodingCatalog.Options.Single(
            item => item.Value.ToString() == "ISO_2022_CN");

        Assert.Multiple(() =>
        {
            Assert.That(option.IsSupported, Is.False);
            Assert.That(option.UnsupportedReason, Does.Contain("EasyUDE"));
            Assert.That(EncodingCatalog.GetStrictEncoding(option.Value).GetBytes("ASCII"), Is.Not.Empty);
        });
    }

    [Test]
    public void ConvertEncoding_RejectsOptionUnsupportedByUpstreamConverter()
    {
        TargetEncoding encoding = Enum.GetValues<TargetEncoding>()
            .Single(value => value.ToString() == "ISO_2022_CN");

        Assert.That(
            () => new MaintenanceService().ConvertEncoding("source.dbc", "target.dbc", encoding),
            Throws.TypeOf<NotSupportedException>().With.Message.Contains("EasyUDE"));
    }

    private static IEnumerable<EncodingOption> AllEncodingOptions()
    {
        return EncodingCatalog.Options;
    }

    [TestCaseSource(nameof(AllEncodingOptions))]
    public void EncodingCatalog_EachOptionDeclaresStrictEncodingSupport(EncodingOption option)
    {
        Encoding encoding = EncodingCatalog.GetStrictEncoding(option.Value);

        Assert.Multiple(() =>
        {
            Assert.That(encoding.GetBytes("ASCII DBC"), Is.Not.Empty);
            Assert.That(encoding.EncoderFallback, Is.TypeOf<EncoderExceptionFallback>());
            Assert.That(encoding.DecoderFallback, Is.TypeOf<DecoderExceptionFallback>());
            Assert.That(option.IsSupported ? option.UnsupportedReason : null, Is.Null);
            if (!option.IsSupported)
            {
                Assert.That(option.UnsupportedReason, Is.Not.Null.And.Not.Empty);
            }
        });
    }

    private static IEnumerable<EncodingOption> SupportedEncodingOptions()
    {
        return EncodingCatalog.Options.Where(option => option.IsSupported);
    }

    [TestCaseSource(nameof(SupportedEncodingOptions))]
    public void ConvertEncoding_EachSupportedOptionConvertsAndStrictlyReadsAsciiDbc(EncodingOption option)
    {
        string directory = CreateTemporaryDirectory();
        string sourcePath = Path.Combine(directory, "source.dbc");
        string targetPath = Path.Combine(directory, "target.dbc");
        File.WriteAllText(sourcePath, CreateValidDbcText("ASCII comment"), new UTF8Encoding(false));

        try
        {
            new MaintenanceService().ConvertEncoding(sourcePath, targetPath, option.Value);

            Encoding encoding = EncodingCatalog.GetStrictEncoding(option.Value);
            string converted = encoding.GetString(File.ReadAllBytes(targetPath));
            Assert.Multiple(() =>
            {
                Assert.That(converted, Does.Contain("StatusMessage"));
                Assert.That(converted, Does.Contain("ASCII comment"));
            });
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void FullModelEquivalence_DetectsNodeEnvironmentAndGlobalPropertyChanges()
    {
        Dbc baseline = CreateFullModel(
            nodeComment: "baseline node",
            environmentDefault: 20,
            globalValue: "baseline project");

        Assert.Multiple(() =>
        {
            Assert.That(
                DbcModelEquivalence.AreEquivalent(
                    baseline,
                    CreateFullModel("changed node", 20, "baseline project")),
                Is.False,
                "Node comments are part of the preserved model.");
            Assert.That(
                DbcModelEquivalence.AreEquivalent(
                    baseline,
                    CreateFullModel("baseline node", 21, "baseline project")),
                Is.False,
                "Environment variable values are part of the preserved model.");
            Assert.That(
                DbcModelEquivalence.AreEquivalent(
                    baseline,
                    CreateFullModel("baseline node", 20, "changed project")),
                Is.False,
                "Global property values are part of the preserved model.");
            Assert.That(
                DbcModelEquivalence.AreEquivalent(
                    baseline,
                    CreateFullModel("baseline node", 20, "baseline project")),
                Is.True);
        });
    }

    [Test]
    public void FullModelEquivalence_IgnoresParserDerivedIsIntegerFlag()
    {
        Dbc first = MakeDbc(
            new[] { Node("ECU") },
            new[] { Msg(0x123, "Status", signals: new[] { Sig("Value", factor: 1) }) });
        Dbc second = DbcDeepCloner.Clone(first);
        first.Messages.Single().Signals.Single().IsInteger = false;
        second.Messages.Single().Signals.Single().IsInteger = true;

        Assert.That(DbcModelEquivalence.AreEquivalent(first, second), Is.True,
            "IsInteger is derived from the serialized factor token and is not an independent DBC field.");
    }

    [Test]
    public async Task StrictDbcParser_ConcurrentValidAndInvalidParsesDoNotShareObserverState()
    {
        string valid = CreateValidDbcText("valid");
        string invalid = "BO_ invalid";
        Task[] tasks = Enumerable.Range(0, 40).Select(index => Task.Run(() =>
        {
            if (index % 2 == 0)
            {
                Dbc dbc = StrictDbcParser.ParseText(valid, $"valid-{index}");
                Assert.That(dbc.Messages.Single().Name, Is.EqualTo("StatusMessage"));
            }
            else
            {
                FormatException exception = Assert.Throws<FormatException>(
                    () => StrictDbcParser.ParseText(invalid, $"invalid-{index}"))!;
                Assert.That(exception.Message, Does.Contain($"invalid-{index}"));
            }
        })).ToArray();

        await Task.WhenAll(tasks);
    }

    [Test]
    public void StrictDbcParser_InvalidMessageSyntaxUsesChineseDiagnosticWithoutUpstreamEnglish()
    {
        FormatException exception = Assert.Throws<FormatException>(
            () => StrictDbcParser.ParseText("BO_ invalid", "invalid-message.dbc"))!;

        Assert.Multiple(() =>
        {
            Assert.That(exception.Message, Does.Contain("报文语法错误"));
            Assert.That(exception.Message, Does.Contain("第 1 行"));
            Assert.That(exception.Message, Does.Contain("[BO_]"));
            Assert.That(exception.Message, Does.Not.Contain("syntax error").IgnoreCase);
            Assert.That(exception.Message, Does.Not.Contain("at line").IgnoreCase);
        });
    }

    [Test]
    public void StrictDbcParser_DuplicateMessageUsesChineseDiagnosticWithoutUpstreamEnglish()
    {
        string text = CreateValidDbcText("valid") + Environment.NewLine
            + "BO_ 291 DuplicateMessage: 8 ECU";

        FormatException exception = Assert.Throws<FormatException>(
            () => StrictDbcParser.ParseText(text, "duplicate-message.dbc"))!;

        Assert.Multiple(() =>
        {
            Assert.That(exception.Message, Does.Contain("报文 ID 291 重复"));
            Assert.That(exception.Message, Does.Contain("第 13 行"));
            Assert.That(exception.Message, Does.Not.Contain("Duplicated").IgnoreCase);
            Assert.That(exception.Message, Does.Not.Contain("at line").IgnoreCase);
        });
    }

    [Test]
    public void StrictDbcParser_UnknownSyntaxUsesChineseDiagnosticWithoutUpstreamEnglish()
    {
        FormatException exception = Assert.Throws<FormatException>(
            () => StrictDbcParser.ParseText("THIS_IS_NOT_DBC", "unknown.dbc"))!;

        Assert.Multiple(() =>
        {
            Assert.That(exception.Message, Does.Contain("无法识别的 DBC 语法"));
            Assert.That(exception.Message, Does.Contain("第 1 行"));
            Assert.That(exception.Message, Does.Not.Contain("Unknown syntax").IgnoreCase);
            Assert.That(exception.Message, Does.Not.Contain("at line").IgnoreCase);
        });
    }

    [Test]
    public void StrictDbcParser_LocalizesEveryUpstreamDiagnosticTemplate()
    {
        string[] diagnostics =
        {
            "Duplicated message (ID 291) at line 4",
            "Duplicated node 'VCU' at line 2",
            "Duplicated signal 'Speed' in message (ID 291) at line 8",
            "Duplicated value table 'States' at line 9",
            "Duplicated environment variable 'Temperature' at line 10",
            "Duplicated custom property 'CycleTime' at line 11",
            "Duplicated custom property 'Comment' in node 'VCU' at line 12",
            "Duplicated custom property 'Range' in environment variable 'Temperature' at line 13",
            "Duplicated custom property 'Project' among global properties at line 14",
            "Duplicated custom property 'CycleTime' in message (ID 291) at line 15",
            "Duplicated custom property 'Unit' in signal 'Speed' at line 16",
            "Duplicated environment variable 'Temperature' in node 'VCU' at line 17",
            "[CM_] Comment syntax error at line 18",
            "[ENVVAR_DATA_] Environment data variable syntax error at line 19",
            "[BO_] Message syntax error at line 20",
            "[EV_] Environment variable syntax error at line 21",
            "[BU_] Node syntax error at line 22",
            "[BA_DEF_] Property definition syntax error at line 23",
            "[BA_] Property syntax error at line 24",
            "[BA_DEF_DEF_] Property default value syntax error at line 25",
            "[SG_] Signal syntax error at line 26",
            "[SIG_VALTYPE_] Signal value type syntax error at line 27",
            "[VAL_TABLE_] Value table definition syntax error at line 28",
            "[VAL_] Value table syntax error at line 29",
            "Signal 'Speed' in message (ID 291) not found at line 30",
            "Node 'VCU' not found at line 31",
            "Message (ID 291) not found at line 32",
            "Environment variable 'Temperature' not found at line 33",
            "Custom property 'CycleTime' not found at line 34",
            "Table map 'States' not found at line 35",
            "Out of bound value [999] for 'CycleTime' property at line 36",
            "Out of index value [9] for 'Mode' property at line 37",
            "[BO_TX_BU_] Extra message transmitters syntax error at line 38",
            "Duplicate additional transmitter 'HCU' in message '291' at line 39",
            "Unknown syntax at line 40",
            "No message has been defined yet at line 41",
        };
        string[] forbidden =
        {
            " at line ", "Duplicated", "Duplicate ", "syntax error", "not found",
            "Out of ", "Unknown syntax", "No message has been defined",
        };

        foreach (string diagnostic in diagnostics)
        {
            string localized = StrictDbcParser.LocalizeParserError(diagnostic);

            Assert.Multiple(() =>
            {
                Assert.That(localized, Does.Match(@"第 \d+ 行"), diagnostic);
                foreach (string english in forbidden)
                {
                    Assert.That(localized, Does.Not.Contain(english).IgnoreCase, diagnostic);
                }
            });
        }
    }

    [Test]
    public void ExcelParserStateText_ReturnsChineseForEveryEnumValue()
    {
        foreach (ExcelParserState state in Enum.GetValues<ExcelParserState>())
        {
            string text = MaintenanceService.ExcelParserStateText(state);

            Assert.Multiple(() =>
            {
                Assert.That(text, Is.Not.Empty, state.ToString());
                Assert.That(text, Is.Not.EqualTo(state.ToString()), state.ToString());
                Assert.That(text, Does.Not.Contain("Error").IgnoreCase, state.ToString());
                Assert.That(text, Does.Not.Contain("Success").IgnoreCase, state.ToString());
            });
        }
    }

    [Test]
    public void WriteStatusText_ReturnsChineseForEveryEnumValue()
    {
        foreach (WriteStatus status in Enum.GetValues<WriteStatus>())
        {
            string text = MaintenanceService.WriteStatusText(status);

            Assert.Multiple(() =>
            {
                Assert.That(text, Is.Not.Empty, status.ToString());
                Assert.That(text, Is.Not.EqualTo(status.ToString()), status.ToString());
                Assert.That(text, Does.Not.Contain("Error").IgnoreCase, status.ToString());
                Assert.That(text, Does.Not.Contain("Success").IgnoreCase, status.ToString());
            });
        }
    }

    [Test]
    public void ConvertEncoding_PreservesSourceAndRoundTripsTarget()
    {
        string directory = CreateTemporaryDirectory();
        string sourcePath = Path.Combine(directory, "source.dbc");
        string targetPath = Path.Combine(directory, "target.dbc");
        Signal signal = Sig("Status");
        signal.Comment = "中文状态";
        Dbc source = MakeDbc(
            new[] { Node("ECU") },
            new[] { Msg(0x123, "StatusMessage", signals: new[] { signal }) });
        DbcGenerator.WriteToFile(source, sourcePath);
        byte[] sourceHash = SHA256.HashData(File.ReadAllBytes(sourcePath));

        try
        {
            new MaintenanceService().ConvertEncoding(sourcePath, targetPath, TargetEncoding.GB18030);

            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            string targetText = Encoding.GetEncoding("GB18030").GetString(File.ReadAllBytes(targetPath));
            string sourceText = new UTF8Encoding(false, true).GetString(File.ReadAllBytes(sourcePath));
            var observer = new SimpleFailureObserver();
            Parser.SetParsingFailuresObserver(observer);
            Dbc parsed = Parser.Parse(targetText);
            Parser.SetParsingFailuresObserver(new SilentFailureObserver());

            Assert.Multiple(() =>
            {
                Assert.That(SHA256.HashData(File.ReadAllBytes(sourcePath)), Is.EqualTo(sourceHash));
                Assert.That(targetText, Does.Contain("中文状态"));
                Assert.That(targetText, Is.EqualTo(sourceText));
                Assert.That(observer.GetErrorList(), Is.Empty);
                Assert.That(parsed.Messages.Single().Name, Is.EqualTo("StatusMessage"));
                Assert.That(parsed.Messages.Single().Signals.Single().Comment, Is.EqualTo("中文状态"));
            });
        }
        finally
        {
            Parser.SetParsingFailuresObserver(new SilentFailureObserver());
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void ConvertEncoding_RejectsSamePathByDefault()
    {
        string directory = CreateTemporaryDirectory();
        string path = Path.Combine(directory, "same.dbc");
        File.WriteAllText(path, CreateValidDbcText("plain comment"), new UTF8Encoding(false));

        try
        {
            var service = new MaintenanceService();

            Assert.That(
                () => service.ConvertEncoding(path, path, TargetEncoding.UTF_8),
                Throws.ArgumentException.With.Message.Contains("不能是同一路径"));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void ConvertEncoding_DoesNotExposeSourceOverwriteOption()
    {
        var method = typeof(MaintenanceService).GetMethod(nameof(MaintenanceService.ConvertEncoding));

        Assert.That(method, Is.Not.Null);
        Assert.That(method!.GetParameters(), Has.Length.EqualTo(3));
    }

    [Test]
    public void ConvertEncoding_CorruptInputLeavesNoTargetOrTemporaryFile()
    {
        string directory = CreateTemporaryDirectory();
        string sourcePath = Path.Combine(directory, "corrupt.dbc");
        string targetPath = Path.Combine(directory, "target.dbc");
        File.WriteAllText(sourcePath, "BO_ not-a-valid-message", new UTF8Encoding(false));

        try
        {
            var service = new MaintenanceService();

            Assert.That(
                () => service.ConvertEncoding(sourcePath, targetPath, TargetEncoding.GB18030),
                Throws.TypeOf<FormatException>().With.Message.Contains("DBC 解析失败"));
            Assert.Multiple(() =>
            {
                Assert.That(File.Exists(targetPath), Is.False);
                Assert.That(Directory.EnumerateFiles(directory), Is.EqualTo(new[] { sourcePath }));
            });
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void ConvertEncoding_UnrepresentableCharacterIsRejected()
    {
        string directory = CreateTemporaryDirectory();
        string sourcePath = Path.Combine(directory, "chinese.dbc");
        string targetPath = Path.Combine(directory, "ascii.dbc");
        File.WriteAllText(sourcePath, CreateValidDbcText("中文注释"), new UTF8Encoding(false));

        try
        {
            var service = new MaintenanceService();

            InvalidOperationException exception = Assert.Throws<InvalidOperationException>(
                () => service.ConvertEncoding(sourcePath, targetPath, TargetEncoding.ASCII))!;
            Assert.Multiple(() =>
            {
                Assert.That(exception.Message, Does.Contain("无法表示"));
                Assert.That(exception.Message, Does.Contain("ASCII"));
                Assert.That(File.Exists(targetPath), Is.False);
                Assert.That(Directory.EnumerateFiles(directory), Is.EqualTo(new[] { sourcePath }));
            });
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void ConvertEncoding_FailureDoesNotReplaceExistingTarget()
    {
        string directory = CreateTemporaryDirectory();
        string sourcePath = Path.Combine(directory, "chinese.dbc");
        string targetPath = Path.Combine(directory, "existing.dbc");
        File.WriteAllText(sourcePath, CreateValidDbcText("中文注释"), new UTF8Encoding(false));
        byte[] originalTarget = "existing target bytes"u8.ToArray();
        File.WriteAllBytes(targetPath, originalTarget);

        try
        {
            var service = new MaintenanceService();

            Assert.That(
                () => service.ConvertEncoding(sourcePath, targetPath, TargetEncoding.ASCII),
                Throws.Exception);
            Assert.Multiple(() =>
            {
                Assert.That(File.ReadAllBytes(targetPath), Is.EqualTo(originalTarget));
                Assert.That(
                    Directory.EnumerateFiles(directory).OrderBy(path => path),
                    Is.EqualTo(new[] { sourcePath, targetPath }.OrderBy(path => path)));
            });
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static string CreateTemporaryDirectory()
    {
        string path = Path.Combine(Path.GetTempPath(), $"dbc-workbench-maintenance-{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }

    private static string CreateValidDbcText(string comment)
    {
        return $$"""
            VERSION ""

            NS_ :

            BS_:

            BU_: ECU

            BO_ 291 StatusMessage: 8 ECU
             SG_ Status : 0|8@1+ (1,0) [0|255] "" ECU

            CM_ SG_ 291 Status "{{comment}}";
            """;
    }

    private static string CreateGlobalPropertyDbcText(
        string value,
        int messageId = 291,
        string messageName = "StatusMessage")
    {
        return $$"""
            VERSION ""

            NS_ :

            BS_:

            BU_: ECU

            BO_ {{messageId}} {{messageName}}: 8 ECU
             SG_ Status : 0|8@1+ (1,0) [0|255] "" ECU

            BA_DEF_ "ProjectName" STRING;
            BA_DEF_DEF_ "ProjectName" "";
            BA_ "ProjectName" "{{value}}";
            """;
    }

    private static string CreateIntegerGlobalPropertyDbcText()
    {
        return """
            VERSION ""

            NS_ :

            BS_:

            BU_: ECU

            BO_ 292 OtherMessage: 8 ECU
             SG_ Status : 0|8@1+ (1,0) [0|255] "" ECU

            BA_DEF_ "ProjectName" INT 0 10;
            BA_DEF_DEF_ "ProjectName" 0;
            BA_ "ProjectName" 1;
            """;
    }

    private static CustomProperty CreateFloatSignalProperty(string name, double value)
    {
        var definition = new CustomPropertyDefinition(null!)
        {
            Name = name,
            DataType = CustomPropertyDataType.Float,
            FloatCustomProperty = new NumericCustomPropertyDefinition<double>
            {
                Minimum = -1000,
                Maximum = 1000,
                Default = 0,
            },
        };
        return new CustomProperty(definition)
        {
            FloatCustomProperty = new CustomPropertyValue<double> { Value = value },
        };
    }

    private static CustomProperty CreateEnumMessageProperty(
        string name,
        string value,
        params string[] values)
    {
        var definition = new CustomPropertyDefinition(null!)
        {
            Name = name,
            DataType = CustomPropertyDataType.Enum,
            EnumCustomProperty = new EnumCustomPropertyDefinition
            {
                Default = values[0],
                Values = values,
            },
        };
        return new CustomProperty(definition)
        {
            EnumCustomProperty = new CustomPropertyValue<string> { Value = value },
        };
    }

    private static CustomProperty CreateFloatProperty(
        string name,
        double minimum,
        double maximum,
        double defaultValue,
        double value)
    {
        var definition = new CustomPropertyDefinition(null!)
        {
            Name = name,
            DataType = CustomPropertyDataType.Float,
            FloatCustomProperty = new NumericCustomPropertyDefinition<double>
            {
                Minimum = minimum,
                Maximum = maximum,
                Default = defaultValue,
            },
        };
        return new CustomProperty(definition)
        {
            FloatCustomProperty = new CustomPropertyValue<double> { Value = value },
        };
    }

    private static void AssertFloatProperty(
        CustomProperty property,
        double minimum,
        double maximum,
        double defaultValue,
        double value)
    {
        Assert.That(property.CustomPropertyDefinition.FloatCustomProperty.Minimum, Is.EqualTo(minimum));
        Assert.That(property.CustomPropertyDefinition.FloatCustomProperty.Maximum, Is.EqualTo(maximum));
        Assert.That(property.CustomPropertyDefinition.FloatCustomProperty.Default, Is.EqualTo(defaultValue));
        Assert.That(property.FloatCustomProperty.Value, Is.EqualTo(value));
    }

    private static Dbc CreateFullModel(
        string nodeComment,
        int environmentDefault,
        string globalValue)
    {
        var environment = new EnvironmentVariable
        {
            Name = "Temperature",
            Type = EnvDataType.Integer,
            Unit = "degC",
            Comment = "Ambient temperature",
            Access = EnvAccessibility.Read,
            ID = 7,
            AccessNodes = new[] { "ECU" },
            ValueTableMap = new Dictionary<int, string> { [20] = "Nominal" },
            IntegerEnvironmentVariable = new NumericEnvironmentVariable<int>
            {
                Minimum = -40,
                Maximum = 125,
                Default = environmentDefault,
            },
        };
        Node node = Node("ECU");
        node.Comment = nodeComment;
        node.EnvironmentVariables.Add(environment.Name, environment);

        var definition = new CustomPropertyDefinition(null!)
        {
            Name = "ProjectName",
            DataType = CustomPropertyDataType.String,
            StringCustomProperty = new StringCustomPropertyDefinition { Default = string.Empty },
        };
        var property = new CustomProperty(definition)
        {
            StringCustomProperty = new CustomPropertyValue<string> { Value = globalValue },
        };

        return new Dbc(
            new[] { node },
            new[] { Msg(0x123, "StatusMessage", signals: new[] { Sig("Status") }) },
            new[] { environment },
            new[] { property });
    }

    private static EnvironmentVariable CreateIntegerEnvironment(string name, int defaultValue)
    {
        return new EnvironmentVariable
        {
            Name = name,
            Type = EnvDataType.Integer,
            AccessNodes = Array.Empty<string>(),
            ValueTableMap = new Dictionary<int, string>(),
            IntegerEnvironmentVariable = new NumericEnvironmentVariable<int>
            {
                Minimum = 0,
                Maximum = 100,
                Default = defaultValue,
            },
        };
    }

    private static void UpdateWorkbook(string path, Action<NPOI.SS.UserModel.ISheet> update)
    {
        XSSFWorkbook workbook;
        using (var input = File.OpenRead(path))
        {
            workbook = new XSSFWorkbook(input);
        }

        update(workbook.GetSheetAt(0));
        using var output = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
        workbook.Write(output);
        workbook.Close();
    }

    private static void UpdateWorkbookFile(string path, Action<XSSFWorkbook> update)
    {
        XSSFWorkbook workbook;
        using (var input = File.OpenRead(path))
        {
            workbook = new XSSFWorkbook(input);
        }

        update(workbook);
        using var output = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
        workbook.Write(output);
        workbook.Close();
    }

    private static void WriteWorkbookMetadata(XSSFWorkbook workbook, string workbookType)
    {
        const string metadataSheetName = "_DBC_WORKBENCH_METADATA";
        int existingIndex = workbook.GetSheetIndex(metadataSheetName);
        if (existingIndex >= 0) workbook.RemoveSheetAt(existingIndex);

        NPOI.SS.UserModel.ISheet metadata = workbook.CreateSheet(metadataSheetName);
        string[,] entries =
        {
            { "Product", "DBC Workbench" },
            { "WorkbookType", workbookType },
            { "SchemaVersion", "1" },
        };
        for (int row = 0; row < entries.GetLength(0); row++)
        {
            NPOI.SS.UserModel.IRow target = metadata.CreateRow(row);
            target.CreateCell(0).SetCellValue(entries[row, 0]);
            target.CreateCell(1).SetCellValue(entries[row, 1]);
        }
        NPOI.SS.UserModel.IWorkbook typedWorkbook = workbook;
        typedWorkbook.SetSheetHidden(
            typedWorkbook.GetSheetIndex(metadata),
            NPOI.SS.UserModel.SheetVisibility.Hidden);
    }

    private static void DeleteColumn(NPOI.SS.UserModel.ISheet sheet, int deletedColumn)
    {
        for (int rowIndex = sheet.FirstRowNum; rowIndex <= sheet.LastRowNum; rowIndex++)
        {
            NPOI.SS.UserModel.IRow? row = sheet.GetRow(rowIndex);
            if (row is null) continue;

            int lastColumn = row.LastCellNum - 1;
            for (int column = deletedColumn; column < lastColumn; column++)
            {
                NPOI.SS.UserModel.ICell target = row.GetCell(
                    column,
                    NPOI.SS.UserModel.MissingCellPolicy.CREATE_NULL_AS_BLANK);
                NPOI.SS.UserModel.ICell? source = row.GetCell(column + 1);
                target.SetCellValue(source?.ToString() ?? string.Empty);
            }

            NPOI.SS.UserModel.ICell? trailing = row.GetCell(lastColumn);
            if (trailing is not null) row.RemoveCell(trailing);
        }
    }

    private static void RetainOptionalColumns(
        NPOI.SS.UserModel.ISheet sheet,
        IReadOnlyList<string> retainedHeaders)
    {
        string[] optionalHeaders = { "Multiplexing", "Multiplex Ranges", "Signal Groups" };
        int optionalStart = optionalHeaders.Select(header => FindHeaderColumn(sheet, header)).Min();
        int nodeColumn = optionalStart + optionalHeaders.Length;
        var sourceColumns = optionalHeaders.ToDictionary(
            header => header,
            header => FindHeaderColumn(sheet, header),
            StringComparer.Ordinal);
        var values = Enumerable.Range(0, sheet.LastRowNum + 1)
            .ToDictionary(
                row => row,
                row => sourceColumns.ToDictionary(
                    item => item.Key,
                    item => sheet.GetRow(row)?.GetCell(item.Value)?.ToString() ?? string.Empty,
                    StringComparer.Ordinal));
        var nodeValues = Enumerable.Range(0, sheet.LastRowNum + 1)
            .ToDictionary(row => row, row => sheet.GetRow(row)?.GetCell(nodeColumn)?.ToString() ?? string.Empty);

        for (int row = 0; row <= sheet.LastRowNum; row++)
        {
            NPOI.SS.UserModel.IRow targetRow = sheet.GetRow(row);
            for (int column = optionalStart; column <= nodeColumn; column++)
            {
                targetRow.GetCell(column)?.SetCellValue(string.Empty);
            }
            for (int index = 0; index < retainedHeaders.Count; index++)
            {
                targetRow.GetCell(optionalStart + index).SetCellValue(values[row][retainedHeaders[index]]);
            }
            int compactedNodeColumn = optionalStart + retainedHeaders.Count;
            targetRow.GetCell(compactedNodeColumn).SetCellValue(nodeValues[row]);
            for (int column = compactedNodeColumn + 1; column <= nodeColumn; column++)
            {
                NPOI.SS.UserModel.ICell? trailingCell = targetRow.GetCell(column);
                if (trailingCell is not null) targetRow.RemoveCell(trailingCell);
            }
        }
    }

    private static void AssertOptionalColumnOrderRejected(
        IReadOnlyList<string> headers,
        string expectedDetail)
    {
        string directory = CreateTemporaryDirectory();
        string path = Path.Combine(directory, "invalid-optional-columns.xlsx");
        Dbc source = MakeDbc(
            new[] { Node("ECU") },
            new[] { Msg(0x123, "StatusMessage", signals: new[] { Sig("Status") }) });
        try
        {
            Assert.That(new ExcelGenerator { IncludeSignalGroupColumns = true }.WriteToFile(source, path),
                Is.EqualTo(WriteStatus.Success));
            UpdateWorkbook(path, sheet => RetainOptionalColumns(sheet, headers));

            InvalidDataException exception = Assert.Throws<InvalidDataException>(
                () => new MaintenanceService().ImportExcel(path))!;
            Assert.Multiple(() =>
            {
                Assert.That(exception.Message, Does.Contain("Matrix"));
                Assert.That(exception.Message, Does.Contain("第 1 行"));
                Assert.That(exception.Message, Does.Contain("列"));
                Assert.That(exception.Message, Does.Contain(headers.Last()));
                Assert.That(exception.Message, Does.Contain(expectedDetail).IgnoreCase);
            });
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static int FindHeaderColumn(NPOI.SS.UserModel.ISheet sheet, string normalizedHeader)
    {
        NPOI.SS.UserModel.IRow header = sheet.GetRow(0);
        for (int column = 0; column < header.LastCellNum; column++)
        {
            string value = header.GetCell(column)?.ToString() ?? string.Empty;
            if (NormalizeHeader(value) == normalizedHeader)
            {
                return column;
            }
        }

        Assert.Fail($"Header '{normalizedHeader}' was not found.");
        return -1;
    }

    private static string NormalizeHeader(string value)
    {
        return string.Join(' ', value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }

    private static void AssertConflict(
        MergeAnalysis analysis,
        MergeConflictKind kind,
        string identity,
        string firstSource,
        string conflictingSource)
    {
        MergeConflict conflict = analysis.Conflicts.Single(item => item.Kind == kind);
        Assert.Multiple(() =>
        {
            Assert.That(conflict.Identity, Is.EqualTo(identity));
            Assert.That(conflict.FirstSourceOrder, Is.EqualTo(1));
            Assert.That(conflict.FirstSourceName, Is.EqualTo(firstSource));
            Assert.That(conflict.ConflictingSourceOrder, Is.EqualTo(2));
            Assert.That(conflict.ConflictingSourceName, Is.EqualTo(conflictingSource));
        });
    }
}
