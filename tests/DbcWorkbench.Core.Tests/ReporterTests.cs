using DbcWorkbench.Core.Reporters;
using DbcWorkbench.Core.IO;
using DbcWorkbench.Core.Excel;
using EasyDbc.Generators;
using EasyDbc.Models;
using NPOI.XSSF.UserModel;
using static DbcWorkbench.Core.Test.DbcTestData;

namespace DbcWorkbench.Core.Test
{
    public class ReporterTests
    {
        private static DbcDiff SmallDiff()
        {
            var baseline = MakeDbc(new[] { Node("A") }, new[]
            {
                Msg(200, "MsgDlc", dlc: 6),
                Msg(300, "MsgRemoved", dlc: 8),
            });
            var revised = MakeDbc(new[] { Node("A") }, new[]
            {
                Msg(200, "MsgDlc", dlc: 8),   // DLC 破坏性变更
                Msg(400, "MsgAdded", dlc: 8), // 新增
            });
            return DbcComparer.Compare(baseline, revised);
        }

        [Test]
        public void Markdown_ContainsSummaryAndBreakingMark()
        {
            var diff = SmallDiff();
            var md = new MarkdownDiffReporter().Render(diff, "old.dbc", "new.dbc");

            Assert.That(md, Does.Contain("# DBC 对比报告"));
            Assert.That(md, Does.Contain("## 汇总"));
            Assert.That(md, Does.Contain("MsgAdded"));
            Assert.That(md, Does.Contain("MsgRemoved"));
            Assert.That(md, Does.Contain("⚠️"));            // 破坏性标记
            Assert.That(md, Does.Contain("数据长度DLC"));
        }

        [Test]
        public void Markdown_NoChange_SaysIdentical()
        {
            var same = MakeDbc(new[] { Node("A") }, new[] { Msg(1, "M", dlc: 8) });
            var diff = DbcComparer.Compare(same, MakeDbc(new[] { Node("A") }, new[] { Msg(1, "M", dlc: 8) }));

            var md = new MarkdownDiffReporter().Render(diff, "a.dbc", "b.dbc");
            Assert.That(md, Does.Contain("语义一致"));
        }

        [Test]
        public void Markdown_NoSemanticChange_WithCorruptedComment_StillWarns()
        {
            var baselineMessage = Msg(1, "M", dlc: 8);
            baselineMessage.Comment = "损坏�注释";
            var baseline = MakeDbc(new[] { Node("A") }, new[] { baselineMessage });
            var revisedMessage = Msg(1, "M", dlc: 8);
            revisedMessage.Comment = "损坏�注释";
            var revised = MakeDbc(new[] { Node("A") }, new[] { revisedMessage });

            var md = new MarkdownDiffReporter().Render(
                DbcComparer.Compare(baseline, revised), "a.dbc", "b.dbc");

            Assert.That(md, Does.Contain("语义一致"));
            Assert.That(md, Does.Contain("1 处注释编码损坏"));
        }

        [Test]
        public void Markdown_WriteToFile_ProducesUtf8File()
        {
            var diff = SmallDiff();
            var path = Path.Combine(Path.GetTempPath(), $"dbcdiff_test_{Guid.NewGuid():N}.md");
            try
            {
                new MarkdownDiffReporter().WriteToFile(diff, path, "old.dbc", "new.dbc");
                Assert.That(File.Exists(path), Is.True);
                var text = File.ReadAllText(path);
                Assert.That(text, Does.Contain("DBC 对比报告"));
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
            }
        }

        [Test]
        public void Excel_WriteToFile_ProducesNonEmptyXlsx()
        {
            var diff = SmallDiff();
            var path = Path.Combine(Path.GetTempPath(), $"dbcdiff_test_{Guid.NewGuid():N}.xlsx");
            try
            {
                new ExcelDiffReporter().WriteToFile(diff, path, "old.dbc", "new.dbc");
                Assert.That(File.Exists(path), Is.True);
                Assert.That(new FileInfo(path).Length, Is.GreaterThan(0));
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
            }
        }

        [Test]
        public void Excel_WriteToFile_FailureDoesNotReplaceExistingTarget()
        {
            string directory = Path.Combine(Path.GetTempPath(), $"dbcdiff_test_{Guid.NewGuid():N}");
            Directory.CreateDirectory(directory);
            string path = Path.Combine(directory, "existing.xlsx");
            const string sentinel = "existing report must survive";
            File.WriteAllText(path, sentinel);

            try
            {
                Assert.Throws<ArgumentNullException>(() =>
                    new ExcelDiffReporter().WriteToFile(null!, path, "old.dbc", "new.dbc"));
                Assert.That(File.ReadAllText(path), Is.EqualTo(sentinel));
            }
            finally
            {
                Directory.Delete(directory, recursive: true);
            }
        }

        [Test]
        public void AtomicFileWriter_ReplacementFailurePreservesTargetAndCleansTemporaryFile()
        {
            string directory = Path.Combine(Path.GetTempPath(), $"atomic_writer_{Guid.NewGuid():N}");
            Directory.CreateDirectory(directory);
            string targetPath = Path.Combine(directory, "existing.xlsx");
            string temporaryPath = Path.Combine(directory, ".existing.test.tmp.xlsx");
            const string sentinel = "existing report must survive";

            try
            {
                if (OperatingSystem.IsWindows())
                {
                    File.WriteAllText(targetPath, sentinel);
                    using (var targetLock = new FileStream(
                        targetPath,
                        FileMode.Open,
                        FileAccess.ReadWrite,
                        FileShare.None))
                    {
                        Exception exception = Assert.Catch<Exception>(() => AtomicFileWriter.Write(
                            targetPath,
                            temporaryPath,
                            output =>
                            {
                                using var writer = new StreamWriter(output, leaveOpen: true);
                                writer.Write("replacement report");
                            }))!;
                        Assert.That(
                            exception,
                            Is.InstanceOf<IOException>().Or.InstanceOf<UnauthorizedAccessException>());
                    }

                    Assert.Multiple(() =>
                    {
                        Assert.That(File.ReadAllText(targetPath), Is.EqualTo(sentinel));
                        Assert.That(File.Exists(temporaryPath), Is.False);
                    });
                }
                else
                {
                    Directory.CreateDirectory(targetPath);
                    string nestedSentinel = Path.Combine(targetPath, "sentinel.txt");
                    File.WriteAllText(nestedSentinel, sentinel);

                    Exception exception = Assert.Catch<Exception>(() => AtomicFileWriter.Write(
                        targetPath,
                        temporaryPath,
                        output =>
                        {
                            using var writer = new StreamWriter(output, leaveOpen: true);
                            writer.Write("replacement report");
                        }))!;
                    Assert.That(
                        exception,
                        Is.InstanceOf<IOException>().Or.InstanceOf<UnauthorizedAccessException>());

                    Assert.Multiple(() =>
                    {
                        Assert.That(Directory.Exists(targetPath), Is.True);
                        Assert.That(File.ReadAllText(nestedSentinel), Is.EqualTo(sentinel));
                        Assert.That(File.Exists(temporaryPath), Is.False);
                    });
                }
            }
            finally
            {
                if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
            }
        }

        [Test]
        public void AtomicFileWriter_ValidationFailurePreservesTargetAndCleansTemporaryFile()
        {
            string directory = Path.Combine(Path.GetTempPath(), $"atomic_validation_{Guid.NewGuid():N}");
            Directory.CreateDirectory(directory);
            string targetPath = Path.Combine(directory, "existing.xlsx");
            string temporaryPath = Path.Combine(directory, ".existing.validation.tmp.xlsx");
            const string sentinel = "existing report must survive";
            File.WriteAllText(targetPath, sentinel);

            try
            {
                InvalidDataException exception = Assert.Throws<InvalidDataException>(() =>
                    AtomicFileWriter.Write(
                        targetPath,
                        temporaryPath,
                        output => output.Write("invalid workbook"u8),
                        _ => throw new InvalidDataException("generated workbook is invalid")))!;

                Assert.Multiple(() =>
                {
                    Assert.That(exception.Message, Is.EqualTo("generated workbook is invalid"));
                    Assert.That(File.ReadAllText(targetPath), Is.EqualTo(sentinel));
                    Assert.That(File.Exists(temporaryPath), Is.False);
                });
            }
            finally
            {
                if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
            }
        }

        [Test]
        public void EditableArtifactValidation_RejectsWorkbookWithoutProductMetadata()
        {
            string path = Path.Combine(Path.GetTempPath(), $"editable_without_metadata_{Guid.NewGuid():N}.xlsx");
            Dbc source = MakeDbc(
                new[] { Node("ECU") },
                new[] { Msg(0x123, "Message", signals: new[] { Sig("Signal") }) });

            try
            {
                Assert.That(
                    new ExcelGenerator { IncludeSignalGroupColumns = true }.WriteToFile(source, path),
                    Is.EqualTo(WriteStatus.Success));

                InvalidDataException exception = Assert.Throws<InvalidDataException>(
                    () => WorkbookArtifactValidator.ValidateEditableMatrix(path))!;

                Assert.That(exception.Message, Does.Contain("元数据"));
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
            }
        }

        [Test]
        public void Excel_WriteToFile_WritesHiddenDiffReportMetadata()
        {
            var path = Path.Combine(Path.GetTempPath(), $"dbcdiff_metadata_{Guid.NewGuid():N}.xlsx");
            try
            {
                new ExcelDiffReporter().WriteToFile(SmallDiff(), path, "old.dbc", "new.dbc");

                using var input = File.OpenRead(path);
                using var workbook = new XSSFWorkbook(input);
                var metadata = workbook.GetSheet("_DBC_WORKBENCH_METADATA");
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
                    Assert.That(values["WorkbookType"], Is.EqualTo("DbcDiffReport"));
                    Assert.That(values["SchemaVersion"], Is.EqualTo("1"));
                });
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
            }
        }

        [Test]
        public void Excel_WriteToFile_AutoFitsBusinessSheetsAndWrapsBoundedLongText()
        {
            const int widthUnit = 256;
            string longText = string.Concat(Enumerable.Repeat("很长的中文说明ValueTableRange;", 30));
            Message baselineMessage = Msg(0x321, "VehicleStatusMessage", dlc: 8);
            baselineMessage.Comment = "旧值" + longText;
            Message revisedMessage = Msg(0x321, "VehicleStatusMessage", dlc: 8);
            revisedMessage.Comment = "新值" + longText;

            Signal addedSignal = Sig("AddedVehicleStatusSignal", startBit: 0, length: 8);
            addedSignal.Comment = longText;
            addedSignal.ValueTableMap = Enumerable.Range(0, 20)
                .ToDictionary(value => value, value => $"状态{value}-{longText}");
            addedSignal.Multiplexing = "m1";
            addedSignal.MultiplexRanges.Add(new SignalMultiplexRange(
                "ModeSelectorWithLongName",
                new[] { new MultiplexRange(1, 100) }));
            Message addedMessage = Msg(
                0x400,
                "AddedMessageWithLongName",
                dlc: 8,
                signals: new[] { addedSignal });

            DbcDiff diff = DbcComparer.Compare(
                MakeDbc(new[] { Node("ECU") }, new[] { baselineMessage }),
                MakeDbc(new[] { Node("ECU") }, new[] { revisedMessage, addedMessage }));
            string path = Path.Combine(Path.GetTempPath(), $"dbcdiff_width_{Guid.NewGuid():N}.xlsx");

            try
            {
                new ExcelDiffReporter(expandAdded: true).WriteToFile(
                    diff,
                    path,
                    "baseline-file-name-that-is-longer-than-default.dbc",
                    "revised-file-name-that-is-even-longer-than-default.dbc");

                using var input = File.OpenRead(path);
                using var workbook = new XSSFWorkbook(input);
                NPOI.SS.UserModel.ISheet diffSheet = workbook.GetSheet("DBC Diff");
                NPOI.SS.UserModel.ISheet summarySheet = workbook.GetSheet("汇总");
                NPOI.SS.UserModel.ISheet addedSheet = workbook.GetSheet("新增信号清单");
                int commentChangeRow = Enumerable.Range(1, diffSheet.LastRowNum)
                    .Single(row => diffSheet.GetRow(row).GetCell(4).StringCellValue == "注释");

                Assert.Multiple(() =>
                {
                    Assert.That(diffSheet.GetColumnWidth(0), Is.InRange(8 * widthUnit, 14 * widthUnit), "类别列应完整显示短中文标题");
                    Assert.That(diffSheet.GetColumnWidth(4), Is.InRange(10 * widthUnit, 28 * widthUnit), "字段列应按内容增长");
                    Assert.That(diffSheet.GetColumnWidth(5), Is.InRange(24 * widthUnit, 48 * widthUnit), "旧值列应增长但有限");
                    Assert.That(diffSheet.GetColumnWidth(6), Is.InRange(24 * widthUnit, 48 * widthUnit), "新值列应增长但有限");
                    Assert.That(diffSheet.GetColumnWidth(7), Is.InRange(8 * widthUnit, 14 * widthUnit), "破坏性列应完整显示标题");
                    Assert.That(diffSheet.GetRow(commentChangeRow).GetCell(5).CellStyle.WrapText, Is.True);
                    Assert.That(diffSheet.GetRow(commentChangeRow).GetCell(6).CellStyle.WrapText, Is.True);

                    Assert.That(summarySheet.GetColumnWidth(0), Is.InRange(10 * widthUnit, 24 * widthUnit));
                    Assert.That(summarySheet.GetColumnWidth(1), Is.InRange(24 * widthUnit, 48 * widthUnit));
                    Assert.That(summarySheet.GetRow(1).GetCell(1).CellStyle.WrapText, Is.True);

                    Assert.That(addedSheet.GetColumnWidth(6), Is.InRange(10 * widthUnit, 14 * widthUnit), "字节序标题应完整显示");
                    Assert.That(addedSheet.GetColumnWidth(15), Is.InRange(24 * widthUnit, 48 * widthUnit), "注释列应增长但有限");
                    Assert.That(addedSheet.GetColumnWidth(16), Is.InRange(24 * widthUnit, 48 * widthUnit), "值表列应增长但有限");
                    Assert.That(addedSheet.GetColumnWidth(18), Is.InRange(24 * widthUnit, 48 * widthUnit), "多路复用范围列应增长但有限");
                    Assert.That(addedSheet.GetRow(1).GetCell(15).CellStyle.WrapText, Is.True);
                    Assert.That(addedSheet.GetRow(1).GetCell(16).CellStyle.WrapText, Is.True);
                    Assert.That(addedSheet.GetRow(1).GetCell(18).CellStyle.WrapText, Is.True);
                });
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
            }
        }

        [Test]
        public void Excel_HasAddedSignalsSheetWithRows()
        {
            // 新增报文 MsgAdded 带 2 个信号 → 「新增信号清单」sheet 应有 2 条数据行
            var baseline = MakeDbc(new[] { Node("A") }, System.Array.Empty<Message>());
            var revised = MakeDbc(new[] { Node("A") }, new[]
            {
                Msg(0x321, "MsgAdded", dlc: 8, signals: new[]
                {
                    Sig("S1", startBit: 0, length: 8),
                    Sig("S2", startBit: 8, length: 8),
                }),
            });
            var diff = DbcComparer.Compare(baseline, revised);

            var path = Path.Combine(Path.GetTempPath(), $"dbcdiff_test_{Guid.NewGuid():N}.xlsx");
            try
            {
                new ExcelDiffReporter(expandAdded: true).WriteToFile(diff, path, "old.dbc", "new.dbc");

                using var fs = File.OpenRead(path);
                var wb = new XSSFWorkbook(fs);
                var sheet = wb.GetSheet("新增信号清单");
                Assert.That(sheet, Is.Not.Null, "应有「新增信号清单」sheet");
                // 第 0 行表头 + 2 行信号 → LastRowNum == 2
                Assert.That(sheet.LastRowNum, Is.EqualTo(2));
                Assert.That(sheet.GetRow(1).GetCell(3).StringCellValue, Is.EqualTo("S1")); // 信号列
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
            }
        }

        [Test]
        public void AddedSignalSnapshot_AndExcelRow_ContainCompleteDefinitionAndMessageDlc()
        {
            var baseline = MakeDbc(new[] { Node("A") }, new[] { Msg(0x321, "M", dlc: 8) });
            var signal = Sig("Mode", startBit: 0, length: 8);
            signal.ValueTableMap = new Dictionary<int, string> { [0] = "OFF", [1] = "ON" };
            signal.Multiplexing = "m1";
            signal.MultiplexRanges.Add(new SignalMultiplexRange("Mux", new[] { new MultiplexRange(1, 3) }));
            signal.Comment = "模式";
            var revisedMessage = Msg(0x321, "M", dlc: 8, signals: new[] { signal });
            revisedMessage.AdditionalTransmitters = new[] { "BACKUP" };
            revisedMessage.Comment = "报文说明";
            revisedMessage.SignalGroups.Add(new SignalGroup("Group", 1, new[] { "Mode" }));
            var revised = MakeDbc(new[] { Node("A"), Node("BACKUP") }, new[] { revisedMessage });

            var diff = DbcComparer.Compare(baseline, revised);
            var messageDiff = diff.MessageDiffs.Single(m => m.Name == "M");
            var snapshot = messageDiff.SignalDiffs.Single().Snapshot!;

            Assert.Multiple(() =>
            {
                Assert.That(messageDiff.Snapshot, Is.Not.Null);
                Assert.That(messageDiff.Snapshot!.AdditionalTransmitters, Is.EqualTo("BACKUP"));
                Assert.That(messageDiff.Snapshot.Comment, Is.EqualTo("报文说明"));
                Assert.That(messageDiff.Snapshot.SignalGroups, Is.EqualTo("Group x1[Mode]"));
                Assert.That(snapshot.ValueTable, Is.EqualTo("0=OFF; 1=ON"));
                Assert.That(snapshot.Multiplexing, Is.EqualTo("m1"));
                Assert.That(snapshot.MultiplexRanges, Is.EqualTo("Mux:1-3"));
            });

            var path = Path.Combine(Path.GetTempPath(), $"dbcdiff_test_{Guid.NewGuid():N}.xlsx");
            try
            {
                new ExcelDiffReporter(expandAdded: true).WriteToFile(diff, path, "old.dbc", "new.dbc");
                using var fs = File.OpenRead(path);
                var wb = new XSSFWorkbook(fs);
                var row = wb.GetSheet("新增信号清单").GetRow(1);
                Assert.That(row.GetCell(2).StringCellValue, Is.EqualTo("8"));
                Assert.That(row.GetCell(16).StringCellValue, Is.EqualTo("0=OFF; 1=ON"));
                Assert.That(row.GetCell(17).StringCellValue, Is.EqualTo("m1"));
                Assert.That(row.GetCell(18).StringCellValue, Is.EqualTo("Mux:1-3"));
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
            }
        }

        [Test]
        public void Excel_SummarySheet_ContainsCorruptedCommentCount()
        {
            var message = Msg(1, "M", dlc: 8);
            message.Comment = "坏�注释";
            var diff = DbcComparer.Compare(
                MakeDbc(new[] { Node("A") }, Array.Empty<Message>()),
                MakeDbc(new[] { Node("A") }, new[] { message }));
            var path = Path.Combine(Path.GetTempPath(), $"dbcdiff_test_{Guid.NewGuid():N}.xlsx");

            try
            {
                new ExcelDiffReporter().WriteToFile(diff, path, "old.dbc", "new.dbc");
                using var fs = File.OpenRead(path);
                var wb = new XSSFWorkbook(fs);
                var summary = wb.GetSheet("汇总");
                Assert.That(summary, Is.Not.Null);
                Assert.That(summary.GetRow(4).GetCell(1).NumericCellValue, Is.EqualTo(1));
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
            }
        }
    }
}
