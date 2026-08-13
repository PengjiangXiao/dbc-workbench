using NPOI.SS.UserModel;
using NPOI.XSSF.UserModel;
using DbcWorkbench.Core.Excel;
using DbcWorkbench.Core.IO;

namespace DbcWorkbench.Core.Reporters
{
    /// <summary>
    /// 把对比结果写成彩色 Excel(.xlsx)：一行一条变更。
    /// 增=绿底、删=红底、改=黄底、疑似重命名=蓝底；破坏性变更用红字标记。
    /// NPOI 用法参照核心库 Generators/ExcelGenerator.cs。
    /// </summary>
    public class ExcelDiffReporter : IDiffReporter
    {
        private readonly bool _expandAdded;

        /// <param name="expandAdded">是否额外输出「新增信号清单」矩阵 sheet（供下游开发）。默认 true。</param>
        public ExcelDiffReporter(bool expandAdded = true)
        {
            _expandAdded = expandAdded;
        }

        public void WriteToFile(DbcDiff diff, string outputPath, string baselineName, string revisedName)
        {
            ArgumentNullException.ThrowIfNull(diff);
            ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);

            string targetPath = Path.GetFullPath(outputPath);
            string? directory = Path.GetDirectoryName(targetPath);
            if (directory is null)
            {
                throw new ArgumentException("The target path must include a directory.", nameof(outputPath));
            }

            string temporaryPath = Path.Combine(
                directory,
                $".{Path.GetFileNameWithoutExtension(targetPath)}.{Guid.NewGuid():N}.tmp{Path.GetExtension(targetPath)}");
            var workbook = new XSSFWorkbook();
            Exception? primaryException = null;
            try
            {

                // 预建样式（NPOI 样式对象需复用，不能每格新建）
                var headerStyle = BuildStyle(workbook, IndexedColors.Grey25Percent.Index, bold: true, breaking: false);
                var addedStyle = BuildStyle(workbook, IndexedColors.LightGreen.Index, bold: false, breaking: false);
                var removedStyle = BuildStyle(workbook, IndexedColors.Rose.Index, bold: false, breaking: false);
                var modifiedStyle = BuildStyle(workbook, IndexedColors.LightYellow.Index, bold: false, breaking: false);
                var renamedStyle = BuildStyle(workbook, IndexedColors.PaleBlue.Index, bold: false, breaking: false);
                // 破坏性：在对应底色上叠红字
                var addedBreak = BuildStyle(workbook, IndexedColors.LightGreen.Index, bold: true, breaking: true);
                var removedBreak = BuildStyle(workbook, IndexedColors.Rose.Index, bold: true, breaking: true);
                var modifiedBreak = BuildStyle(workbook, IndexedColors.LightYellow.Index, bold: true, breaking: true);
                var renamedBreak = BuildStyle(workbook, IndexedColors.PaleBlue.Index, bold: true, breaking: true);

                var sheet = workbook.CreateSheet("DBC Diff");

                BuildSummarySheet(workbook, diff, baselineName, revisedName, headerStyle);

                // 表头
                string[] headers = { "类别", "变更类型", "报文", "信号", "字段", "旧值", "新值", "破坏性" };
                var headerRow = sheet.CreateRow(0);
                for (int i = 0; i < headers.Length; i++)
                {
                    var cell = headerRow.CreateCell(i);
                    cell.SetCellValue(headers[i]);
                    cell.CellStyle = headerStyle;
                }

                int rowIdx = 1;

                // 节点
                foreach (var n in diff.NodeDiffs)
                {
                    var style = PickStyle(n.Kind, breaking: false,
                        addedStyle, removedStyle, modifiedStyle, renamedStyle,
                        addedBreak, removedBreak, modifiedBreak, renamedBreak);
                    WriteRow(sheet, rowIdx++, style, "节点", KindText(n.Kind), "", n.Name, "", "", "", "");
                }

                // 报文 + 信号
                foreach (var m in diff.MessageDiffs)
                {
                    var idText = m.Kind switch
                    {
                        ChangeKind.Added => $"0x{m.RevId:X}",
                        ChangeKind.Removed => $"0x{m.BaseId:X}",
                        ChangeKind.Renamed => $"0x{m.BaseId:X}→0x{m.RevId:X}",
                        _ => $"0x{m.RevId:X}",
                    };

                    // 报文自身一行（增删/重命名，或仅报文级字段变更时）
                    if (m.Kind == ChangeKind.Added || m.Kind == ChangeKind.Removed
                        || m.Kind == ChangeKind.Renamed || m.FieldChanges.Count > 0)
                    {
                        if (m.FieldChanges.Count == 0)
                        {
                            var style = PickStyle(m.Kind, m.IsBreaking,
                                addedStyle, removedStyle, modifiedStyle, renamedStyle,
                                addedBreak, removedBreak, modifiedBreak, renamedBreak);
                            WriteRow(sheet, rowIdx++, style, "报文", KindText(m.Kind),
                                $"{m.Name} ({idText})", "", "", "", "", m.IsBreaking ? "是" : "");
                        }
                        else
                        {
                            // 每个报文级字段变更一行
                            foreach (var c in m.FieldChanges)
                            {
                                var style = PickStyle(m.Kind, c.Breaking,
                                    addedStyle, removedStyle, modifiedStyle, renamedStyle,
                                    addedBreak, removedBreak, modifiedBreak, renamedBreak);
                                WriteRow(sheet, rowIdx++, style, "报文", KindText(m.Kind),
                                    $"{m.Name} ({idText})", "", c.Field, c.OldValue, c.NewValue, c.Breaking ? "是" : "");
                            }
                        }
                    }

                    // 信号
                    foreach (var sig in m.SignalDiffs)
                    {
                        if (sig.Kind == ChangeKind.Added || sig.Kind == ChangeKind.Removed)
                        {
                            var style = PickStyle(sig.Kind, sig.IsBreaking,
                                addedStyle, removedStyle, modifiedStyle, renamedStyle,
                                addedBreak, removedBreak, modifiedBreak, renamedBreak);
                            WriteRow(sheet, rowIdx++, style, "信号", KindText(sig.Kind),
                                m.Name, sig.SignalName, "", "", "", sig.IsBreaking ? "是" : "");
                        }
                        else
                        {
                            foreach (var c in sig.FieldChanges)
                            {
                                var style = PickStyle(ChangeKind.Modified, c.Breaking,
                                    addedStyle, removedStyle, modifiedStyle, renamedStyle,
                                    addedBreak, removedBreak, modifiedBreak, renamedBreak);
                                WriteRow(sheet, rowIdx++, style, "信号", "变更",
                                    m.Name, sig.SignalName, c.Field, c.OldValue, c.NewValue, c.Breaking ? "是" : "");
                            }
                        }
                    }
                }

                // 第二张 sheet：新增信号清单（标准矩阵，供中间件/应用层直接拿来开发）
                if (_expandAdded)
                    BuildAddedSignalsSheet(workbook, diff, headerStyle, addedStyle);

                ExcelColumnSizer.ApplyDiffWorkbook(workbook);

                WorkbookMetadata.Write(workbook, DbcWorkbookType.DbcDiffReport);

                AtomicFileWriter.Write(
                    targetPath,
                    temporaryPath,
                    output => workbook.Write(output, leaveOpen: true),
                    path => WorkbookArtifactValidator.ValidateDiffReport(path, _expandAdded));
            }
            catch (Exception exception)
            {
                primaryException = exception;
                throw;
            }
            finally
            {
                WorkbookMetadata.ClosePreservingPrimaryException(
                    workbook,
                    primaryException is not null);
                TryDeleteTemporaryFile(temporaryPath, primaryException is not null);
            }
        }

        private static void TryDeleteTemporaryFile(string path, bool suppressFailure)
        {
            try
            {
                if (File.Exists(path)) File.Delete(path);
            }
            catch when (suppressFailure)
            {
            }
        }

        /// <summary>
        /// 汇总所有「新增」信号（新增报文里的全部信号 + 已有报文里新增的信号），
        /// 输出成一张标准 DBC 矩阵表：报文/ID/DLC/信号/起始位/位长/字节序/类型/Factor/Offset/最小/最大/初值/单位/接收/注释。
        /// </summary>
        private static void BuildAddedSignalsSheet(IWorkbook wb, DbcDiff diff, ICellStyle headerStyle, ICellStyle rowStyle)
        {
            var sheet = wb.CreateSheet("新增信号清单");
            string[] cols =
            {
                "报文", "报文ID", "DLC", "信号", "起始位", "位长", "字节序", "类型",
                "Factor", "Offset", "最小值", "最大值", "初始值", "单位", "接收节点", "注释",
                "值表", "多路复用", "多路复用范围",
            };
            var head = sheet.CreateRow(0);
            for (int i = 0; i < cols.Length; i++)
            {
                var c = head.CreateCell(i);
                c.SetCellValue(cols[i]);
                c.CellStyle = headerStyle;
            }

            int r = 1;
            foreach (var m in diff.MessageDiffs)
            {
                // 新增报文：展开其全部信号
                if (m.Kind == ChangeKind.Added && m.Snapshot != null)
                {
                    foreach (var s in m.Snapshot.Signals)
                        WriteSignalRow(sheet, r++, rowStyle, m.Name, DiffFormat.Hex(m.Snapshot.Id), m.Snapshot.Dlc.ToString(), s);
                }

                // 已有报文里新增的信号
                foreach (var sig in m.SignalDiffs)
                {
                    if (sig.Kind == ChangeKind.Added && sig.Snapshot != null)
                    {
                        var idText = m.RevId.HasValue ? DiffFormat.Hex(m.RevId.Value) : "";
                        WriteSignalRow(sheet, r++, rowStyle, m.Name, idText, m.Snapshot?.Dlc.ToString() ?? "", sig.Snapshot);
                    }
                }
            }

        }

        private static void WriteSignalRow(ISheet sheet, int rowIdx, ICellStyle style,
            string msgName, string msgId, string dlc, SignalSnapshot s)
        {
            WriteRow(sheet, rowIdx, style,
                msgName, msgId, dlc, s.Name,
                s.StartBit.ToString(), s.Length.ToString(), DiffFormat.ByteOrder(s.ByteOrder), DiffFormat.ValueType(s.ValueType),
                DiffFormat.Num(s.Factor), DiffFormat.Num(s.Offset), DiffFormat.Num(s.Minimum), DiffFormat.Num(s.Maximum),
                DiffFormat.Num(s.InitialValue), s.Unit, s.Receiver, s.Comment,
                s.ValueTable, s.Multiplexing, s.MultiplexRanges);
        }

        private static void BuildSummarySheet(IWorkbook wb, DbcDiff diff, string baselineName,
            string revisedName, ICellStyle headerStyle)
        {
            var sheet = wb.CreateSheet("汇总");
            WriteRow(sheet, 0, headerStyle, "项目", "数值");
            WriteRow(sheet, 1, headerStyle, "旧版", baselineName);
            WriteRow(sheet, 2, headerStyle, "新版", revisedName);
            WriteRow(sheet, 3, headerStyle, "破坏性变更", diff.Summary.BreakingChanges.ToString());

            var row = sheet.CreateRow(4);
            row.CreateCell(0).SetCellValue("注释编码损坏");
            row.CreateCell(1).SetCellValue(diff.Summary.CorruptedComments);
        }

        private static void WriteRow(ISheet sheet, int rowIdx, ICellStyle style, params string[] values)
        {
            var row = sheet.CreateRow(rowIdx);
            for (int i = 0; i < values.Length; i++)
            {
                var cell = row.CreateCell(i);
                cell.SetCellValue(values[i]);
                cell.CellStyle = style;
            }
        }

        private static ICellStyle BuildStyle(IWorkbook wb, short bgColor, bool bold, bool breaking)
        {
            var style = wb.CreateCellStyle();
            style.FillForegroundColor = bgColor;
            style.FillPattern = FillPattern.SolidForeground;
            style.BorderBottom = BorderStyle.Thin;
            style.BorderTop = BorderStyle.Thin;
            style.BorderLeft = BorderStyle.Thin;
            style.BorderRight = BorderStyle.Thin;

            var font = wb.CreateFont();
            font.IsBold = bold;
            if (breaking)
                font.Color = IndexedColors.Red.Index;
            style.SetFont(font);
            return style;
        }

        private static ICellStyle PickStyle(ChangeKind kind, bool breaking,
            ICellStyle added, ICellStyle removed, ICellStyle modified, ICellStyle renamed,
            ICellStyle addedBreak, ICellStyle removedBreak, ICellStyle modifiedBreak, ICellStyle renamedBreak)
        {
            return kind switch
            {
                ChangeKind.Added => breaking ? addedBreak : added,
                ChangeKind.Removed => breaking ? removedBreak : removed,
                ChangeKind.Renamed => breaking ? renamedBreak : renamed,
                _ => breaking ? modifiedBreak : modified,
            };
        }

        private static string KindText(ChangeKind kind) => kind switch
        {
            ChangeKind.Added => "新增",
            ChangeKind.Removed => "删除",
            ChangeKind.Modified => "变更",
            ChangeKind.Renamed => "疑似重命名/改ID",
            _ => "",
        };
    }
}
