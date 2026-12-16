using System.Globalization;
using System.Text.RegularExpressions;
using DbcWorkbench.Core.Editing;
using EasyDbc.Models;
using NPOI.SS.UserModel;
using NPOI.SS.Util;

namespace DbcWorkbench.Core.Excel;

/// <summary>
/// 按自定义 OEM Excel 列映射模板导入非标准通信矩阵工作簿并构建 DBC 模型。
/// </summary>
public static class OemExcelImporter
{
    public static Dbc Import(string path, OemExcelMappingTemplate template)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(template);

        using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        IWorkbook workbook = WorkbookMetadata.CreateWorkbook(stream, path);
        try
        {
            ISheet sheet = ResolveSheet(workbook, template.SheetName);
            int headerRowIdx = Math.Max(0, template.HeaderRowIndex);
            IRow headerRow = sheet.GetRow(headerRowIdx)
                ?? throw new InvalidDataException($"工作表 '{sheet.SheetName}' 第 {headerRowIdx + 1} 行表头为空。");

            Dictionary<string, int> columnMap = ResolveColumnIndices(headerRow, template.Columns);
            RequireColumn(columnMap, "MessageName", "报文名称");
            RequireColumn(columnMap, "MessageId", "报文 ID");
            RequireColumn(columnMap, "SignalName", "信号名称");
            RequireColumn(columnMap, "StartBit", "起始位");
            RequireColumn(columnMap, "BitLength", "位长");

            List<(int Col, string NodeName)> nodeMatrixColumns =
                string.Equals(template.TransmitterMode, "NodeMatrix", StringComparison.OrdinalIgnoreCase)
                    ? ResolveNodeMatrixColumns(headerRow, columnMap, template.NodeMatrixStartColumn)
                    : new List<(int Col, string NodeName)>();

            var mergedRegions = Enumerable.Range(0, sheet.NumMergedRegions)
                .Select(sheet.GetMergedRegion)
                .ToList();

            var nodeNames = new HashSet<string>(StringComparer.Ordinal);
            foreach ((_, string n) in nodeMatrixColumns)
                nodeNames.Add(n);

            var parsedMessages = new List<(DbcMessageDefinition Def, List<DbcSignalDefinition> Signals)>();
            DbcMessageDefinition? currentMsg = null;
            List<DbcSignalDefinition>? currentSignals = null;
            var msgMap = new Dictionary<(uint Id, bool IsExt), (DbcMessageDefinition Def, List<DbcSignalDefinition> Signals)>();

            for (int r = headerRowIdx + 1; r <= sheet.LastRowNum; r++)
            {
                IRow? row = sheet.GetRow(r);
                if (row == null) continue;

                string rawMsgName = ReadCellText(sheet, row, r, columnMap, "MessageName", mergedRegions);
                string rawMsgId = ReadCellText(sheet, row, r, columnMap, "MessageId", mergedRegions);
                string rawSigName = ReadCellText(sheet, row, r, columnMap, "SignalName", mergedRegions);

                if (string.IsNullOrWhiteSpace(rawMsgName)
                    && string.IsNullOrWhiteSpace(rawMsgId)
                    && string.IsNullOrWhiteSpace(rawSigName))
                {
                    continue;
                }

                bool hasExplicitMessage = !string.IsNullOrWhiteSpace(rawMsgName) && !string.IsNullOrWhiteSpace(rawMsgId);
                if (hasExplicitMessage)
                {
                    if (!TryParseCanId(rawMsgId, out uint canId))
                        throw new InvalidDataException($"第 {r + 1} 行报文 ID '{rawMsgId}' 格式无效。");

                    string msgName = SanitizeIdentifier(rawMsgName, $"Msg_{canId:X}");
                    string frameFormat = ReadCellText(sheet, row, r, columnMap, "FrameFormat", mergedRegions);
                    bool isExtended = canId > 0x7FF
                        || frameFormat.Contains("Ext", StringComparison.OrdinalIgnoreCase)
                        || frameFormat.Contains("J1939", StringComparison.OrdinalIgnoreCase)
                        || frameFormat.Contains("29", StringComparison.OrdinalIgnoreCase);

                    string dlcText = ReadCellText(sheet, row, r, columnMap, "DataLength", mergedRegions);
                    ushort dlc = ushort.TryParse(dlcText, NumberStyles.Integer, CultureInfo.InvariantCulture, out ushort parsedDlc) && parsedDlc is >= 1 and <= 64
                        ? parsedDlc
                        : (ushort)8;

                    string cycleText = ReadCellText(sheet, row, r, columnMap, "CycleTime", mergedRegions);
                    int? cycleMs = int.TryParse(cycleText, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedCycle) && parsedCycle >= 0
                        ? Math.Min(parsedCycle, 65535)
                        : null;

                    string transmitter = ResolveTransmitter(sheet, row, r, columnMap, nodeMatrixColumns, mergedRegions);
                    if (!string.IsNullOrWhiteSpace(transmitter) && transmitter != "Vector__XXX")
                        nodeNames.Add(transmitter);

                    var key = (canId, isExtended);
                    if (!msgMap.TryGetValue(key, out var entry))
                    {
                        var def = new DbcMessageDefinition
                        {
                            Id = canId,
                            IsExtended = isExtended,
                            Name = msgName,
                            Dlc = dlc,
                            Transmitter = string.IsNullOrWhiteSpace(transmitter) ? "Vector__XXX" : transmitter,
                            Comment = string.Empty,
                            CycleTimeMs = cycleMs,
                            FrameFormat = NormalizeFrameFormat(frameFormat),
                        };
                        entry = (def, new List<DbcSignalDefinition>());
                        msgMap[key] = entry;
                        parsedMessages.Add(entry);
                    }
                    currentMsg = entry.Def;
                    currentSignals = entry.Signals;
                }

                if (string.IsNullOrWhiteSpace(rawSigName))
                    continue;

                if (currentMsg == null || currentSignals == null)
                    throw new InvalidDataException($"第 {r + 1} 行信号 '{rawSigName}' 前面没有所属报文定义。");

                string sigName = SanitizeIdentifier(rawSigName, $"Sig_{r + 1}");
                string startBitText = ReadCellText(sheet, row, r, columnMap, "StartBit", mergedRegions);
                string bitLenText = ReadCellText(sheet, row, r, columnMap, "BitLength", mergedRegions);
                if (!ushort.TryParse(startBitText, NumberStyles.Integer, CultureInfo.InvariantCulture, out ushort startBit))
                    throw new InvalidDataException($"第 {r + 1} 行信号 '{sigName}' 起始位 '{startBitText}' 无效。");
                if (!ushort.TryParse(bitLenText, NumberStyles.Integer, CultureInfo.InvariantCulture, out ushort bitLength) || bitLength is < 1 or > 64)
                    throw new InvalidDataException($"第 {r + 1} 行信号 '{sigName}' 位长 '{bitLenText}' 无效（需 1..64）。");

                byte byteOrder = ParseByteOrder(ReadCellText(sheet, row, r, columnMap, "ByteOrder", mergedRegions));
                DbcValueType valueType = ParseValueType(ReadCellText(sheet, row, r, columnMap, "DataType", mergedRegions));
                double factor = ParseDoubleOrDefault(ReadCellText(sheet, row, r, columnMap, "Factor", mergedRegions), 1.0);
                if (factor == 0) factor = 1.0;
                double offset = ParseDoubleOrDefault(ReadCellText(sheet, row, r, columnMap, "Offset", mergedRegions), 0.0);
                double min = ParseDoubleOrDefault(ReadCellText(sheet, row, r, columnMap, "Minimum", mergedRegions), 0.0);
                double max = ParseDoubleOrDefault(ReadCellText(sheet, row, r, columnMap, "Maximum", mergedRegions), Math.Max(min, (Math.Pow(2, Math.Min((int)bitLength, 52)) - 1) * Math.Abs(factor) + offset));
                if (max < min) max = min;

                string initText = ReadCellText(sheet, row, r, columnMap, "InitialValue", mergedRegions);
                double? startRaw = double.TryParse(initText, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsedInit) ? parsedInit : null;

                string unit = ReadCellText(sheet, row, r, columnMap, "Unit", mergedRegions);
                string desc = ReadCellText(sheet, row, r, columnMap, "Description", mergedRegions);
                string mux = ReadCellText(sheet, row, r, columnMap, "Multiplexing", mergedRegions);
                Dictionary<int, string> valTable = ParseValueTable(ReadCellText(sheet, row, r, columnMap, "ValueTable", mergedRegions));
                IReadOnlyList<string> receivers = ResolveReceivers(sheet, row, r, columnMap, nodeMatrixColumns, mergedRegions);
                foreach (string rx in receivers)
                    if (rx != "Vector__XXX") nodeNames.Add(rx);

                if (currentSignals.All(s => !string.Equals(s.Name, sigName, StringComparison.Ordinal)))
                {
                    currentSignals.Add(new DbcSignalDefinition
                    {
                        Name = sigName,
                        StartBit = startBit,
                        Length = bitLength,
                        ByteOrder = byteOrder,
                        ValueType = valueType,
                        Factor = factor,
                        Offset = offset,
                        Minimum = min,
                        Maximum = max,
                        Unit = unit,
                        Receivers = receivers,
                        ValueTable = valTable,
                        Comment = desc,
                        Multiplexing = mux,
                        StartValueRaw = startRaw,
                    });
                }
            }

            if (parsedMessages.Count == 0)
                throw new InvalidDataException("未在工作表中解析到任何有效报文，请检查映射模板与表头行设置。");

            if (nodeNames.Count == 0)
                nodeNames.Add("ECU");

            Dbc dbc = DbcDocumentEditor.CreateNew(nodeNames.First());
            foreach (string node in nodeNames.Skip(1))
                dbc = DbcDocumentEditor.AddNode(dbc, node);

            foreach ((DbcMessageDefinition msgDef, List<DbcSignalDefinition> signals) in parsedMessages)
            {
                dbc = DbcDocumentEditor.AddMessage(dbc, msgDef);
                foreach (DbcSignalDefinition sig in signals)
                    dbc = DbcDocumentEditor.AddSignal(dbc, msgDef.Id, msgDef.IsExtended, sig);
            }

            return dbc;
        }
        finally
        {
            WorkbookMetadata.ClosePreservingPrimaryException(workbook, false);
        }
    }

    private static ISheet ResolveSheet(IWorkbook workbook, string? sheetName)
    {
        if (!string.IsNullOrWhiteSpace(sheetName))
            return workbook.GetSheet(sheetName)
                ?? throw new InvalidDataException($"工作簿中找不到指定工作表 '{sheetName}'。");

        int idx = WorkbookMetadata.FindFirstBusinessSheetIndex(workbook);
        return idx >= 0
            ? workbook.GetSheetAt(idx)
            : throw new InvalidDataException("工作簿中没有可用工作表。");
    }

    private static Dictionary<string, int> ResolveColumnIndices(IRow headerRow, IReadOnlyDictionary<string, string> mappings)
    {
        var headers = new List<(int Index, string Normalized)>();
        for (int c = 0; c < headerRow.LastCellNum; c++)
        {
            string raw = headerRow.GetCell(c)?.ToString() ?? string.Empty;
            string norm = NormalizeHeader(raw);
            if (!string.IsNullOrEmpty(norm))
                headers.Add((c, norm));
        }

        var result = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in mappings)
        {
            if (string.IsNullOrWhiteSpace(pair.Value)) continue;
            string[] aliases = pair.Value.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            int matched = -1;
            foreach (string alias in aliases)
            {
                if (TryParseColumnLetter(alias, out int colLetterIdx))
                {
                    matched = colLetterIdx;
                    break;
                }

                string normAlias = NormalizeHeader(alias);
                var hit = headers.FirstOrDefault(h => string.Equals(h.Normalized, normAlias, StringComparison.OrdinalIgnoreCase));
                if (hit.Normalized != null)
                {
                    matched = hit.Index;
                    break;
                }
            }
            if (matched >= 0)
                result[pair.Key] = matched;
        }
        return result;
    }

    private static List<(int Col, string NodeName)> ResolveNodeMatrixColumns(
        IRow headerRow,
        IReadOnlyDictionary<string, int> mappedColumns,
        string? startColumnHint)
    {
        int startCol = -1;
        if (!string.IsNullOrWhiteSpace(startColumnHint))
        {
            if (TryParseColumnLetter(startColumnHint, out int parsed))
                startCol = parsed;
            else
            {
                string normHint = NormalizeHeader(startColumnHint);
                for (int c = 0; c < headerRow.LastCellNum; c++)
                {
                    if (string.Equals(NormalizeHeader(headerRow.GetCell(c)?.ToString()), normHint, StringComparison.OrdinalIgnoreCase))
                    {
                        startCol = c;
                        break;
                    }
                }
            }
        }
        if (startCol < 0)
            startCol = mappedColumns.Count > 0 ? mappedColumns.Values.Max() + 1 : 0;

        var usedCols = mappedColumns.Values.ToHashSet();
        var nodes = new List<(int Col, string NodeName)>();
        for (int c = startCol; c < headerRow.LastCellNum; c++)
        {
            if (usedCols.Contains(c)) continue;
            string raw = headerRow.GetCell(c)?.ToString()?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(raw)) continue;
            nodes.Add((c, SanitizeIdentifier(raw, $"Node_{c + 1}")));
        }
        return nodes;
    }

    private static void RequireColumn(IReadOnlyDictionary<string, int> map, string key, string label)
    {
        if (!map.ContainsKey(key))
            throw new InvalidDataException($"未能匹配到必需列 '{label}'（映射键 {key}），请调整模板或表头名称。");
    }

    private static string ReadCellText(
        ISheet sheet,
        IRow row,
        int rowIndex,
        IReadOnlyDictionary<string, int> map,
        string key,
        List<CellRangeAddress> mergedRegions)
    {
        if (!map.TryGetValue(key, out int col)) return string.Empty;
        string direct = row.GetCell(col)?.ToString()?.Trim() ?? string.Empty;
        if (!string.IsNullOrEmpty(direct)) return direct;

        foreach (CellRangeAddress region in mergedRegions)
        {
            if (rowIndex >= region.FirstRow && rowIndex <= region.LastRow
                && col >= region.FirstColumn && col <= region.LastColumn)
            {
                return sheet.GetRow(region.FirstRow)?.GetCell(region.FirstColumn)?.ToString()?.Trim() ?? string.Empty;
            }
        }
        return string.Empty;
    }

    private static string ResolveTransmitter(
        ISheet sheet,
        IRow row,
        int rowIndex,
        IReadOnlyDictionary<string, int> map,
        List<(int Col, string NodeName)> nodeMatrix,
        List<CellRangeAddress> mergedRegions)
    {
        string explicitTx = ReadCellText(sheet, row, rowIndex, map, "Transmitter", mergedRegions);
        if (!string.IsNullOrWhiteSpace(explicitTx))
            return SanitizeIdentifier(explicitTx.Split(new[] { ',', ';', '/' }, StringSplitOptions.RemoveEmptyEntries)[0], "ECU");

        foreach ((int col, string nodeName) in nodeMatrix)
        {
            string mark = row.GetCell(col)?.ToString()?.Trim() ?? string.Empty;
            if (mark.Equals("S", StringComparison.OrdinalIgnoreCase)
                || mark.Equals("Tx", StringComparison.OrdinalIgnoreCase))
            {
                return nodeName;
            }
        }
        return string.Empty;
    }

    private static IReadOnlyList<string> ResolveReceivers(
        ISheet sheet,
        IRow row,
        int rowIndex,
        IReadOnlyDictionary<string, int> map,
        List<(int Col, string NodeName)> nodeMatrix,
        List<CellRangeAddress> mergedRegions)
    {
        var receivers = new List<string>();
        string explicitRx = ReadCellText(sheet, row, rowIndex, map, "Receiver", mergedRegions);
        if (!string.IsNullOrWhiteSpace(explicitRx))
        {
            foreach (string part in explicitRx.Split(new[] { ',', ';', '/', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string id = SanitizeIdentifier(part, string.Empty);
                if (!string.IsNullOrEmpty(id) && !receivers.Contains(id, StringComparer.Ordinal))
                    receivers.Add(id);
            }
        }

        foreach ((int col, string nodeName) in nodeMatrix)
        {
            string mark = row.GetCell(col)?.ToString()?.Trim() ?? string.Empty;
            if (mark.Equals("R", StringComparison.OrdinalIgnoreCase)
                || mark.Equals("Rx", StringComparison.OrdinalIgnoreCase))
            {
                if (!receivers.Contains(nodeName, StringComparer.Ordinal))
                    receivers.Add(nodeName);
            }
        }
        return receivers;
    }

    private static bool TryParseCanId(string text, out uint id)
    {
        id = 0;
        string s = text.Trim();
        if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            return uint.TryParse(s[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out id);
        if (s.EndsWith("h", StringComparison.OrdinalIgnoreCase))
            return uint.TryParse(s[..^1], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out id);
        if (uint.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out id))
            return true;
        return uint.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out id);
    }

    private static byte ParseByteOrder(string text)
    {
        string s = text.Trim();
        if (s.Contains("Moto", StringComparison.OrdinalIgnoreCase)
            || s.Contains("Big", StringComparison.OrdinalIgnoreCase)
            || s == "0")
            return 0;
        return 1;
    }

    private static DbcValueType ParseValueType(string text)
    {
        string s = text.Trim();
        if (s.Contains("Double", StringComparison.OrdinalIgnoreCase))
            return DbcValueType.IEEEDouble;
        if (s.Contains("Float", StringComparison.OrdinalIgnoreCase) || s.Contains("单精度", StringComparison.Ordinal))
            return DbcValueType.IEEEFloat;
        if (s.Equals("Signed", StringComparison.OrdinalIgnoreCase)
            || s.Contains("有符号", StringComparison.Ordinal)
            || s == "-")
            return DbcValueType.Signed;
        return DbcValueType.Unsigned;
    }

    private static double ParseDoubleOrDefault(string text, double fallback)
    {
        if (string.IsNullOrWhiteSpace(text)) return fallback;
        return double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double val)
            ? val
            : fallback;
    }

    private static Dictionary<int, string> ParseValueTable(string text)
    {
        var map = new Dictionary<int, string>();
        if (string.IsNullOrWhiteSpace(text)) return map;

        string[] lines = text.Split(new[] { "\r\n", "\n", "\r", ";" }, StringSplitOptions.RemoveEmptyEntries);
        foreach (string rawLine in lines)
        {
            string line = rawLine.Trim();
            int sep = line.IndexOfAny(new[] { ':', '=', '：' });
            if (sep <= 0) continue;

            string keyPart = line[..sep].Trim();
            string descPart = line[(sep + 1)..].Trim().Trim('"');
            bool parsed = keyPart.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
                ? int.TryParse(keyPart[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int hexKey) && Assign(map, hexKey, descPart)
                : int.TryParse(keyPart, NumberStyles.Integer, CultureInfo.InvariantCulture, out int decKey) && Assign(map, decKey, descPart);
        }
        return map;

        static bool Assign(Dictionary<int, string> dict, int k, string v)
        {
            dict[k] = v;
            return true;
        }
    }

    private static string? NormalizeFrameFormat(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        if (raw.Contains("ExtendedCAN_FD", StringComparison.OrdinalIgnoreCase)) return "ExtendedCAN_FD";
        if (raw.Contains("StandardCAN_FD", StringComparison.OrdinalIgnoreCase)) return "StandardCAN_FD";
        if (raw.Contains("J1939", StringComparison.OrdinalIgnoreCase)) return "J1939PG";
        if (raw.Contains("Ext", StringComparison.OrdinalIgnoreCase)) return "ExtendedCAN";
        if (raw.Contains("Std", StringComparison.OrdinalIgnoreCase) || raw.Contains("Standard", StringComparison.OrdinalIgnoreCase)) return "StandardCAN";
        return null;
    }

    private static string NormalizeHeader(string? value) =>
        string.Join(' ', (value ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static bool TryParseColumnLetter(string text, out int colIndex)
    {
        colIndex = -1;
        string s = text.Trim();
        if (s.Length is < 1 or > 2 || !s.All(c => c is >= 'A' and <= 'Z' or >= 'a' and <= 'z'))
            return false;

        int sum = 0;
        foreach (char ch in s.ToUpperInvariant())
            sum = sum * 26 + (ch - 'A' + 1);
        colIndex = sum - 1;
        return colIndex >= 0;
    }

    private static string SanitizeIdentifier(string raw, string fallback)
    {
        string cleaned = Regex.Replace(raw.Trim(), @"[^A-Za-z0-9_]", "_");
        if (string.IsNullOrEmpty(cleaned))
            return fallback;
        if (char.IsDigit(cleaned[0]))
            cleaned = "_" + cleaned;
        return cleaned;
    }
}
