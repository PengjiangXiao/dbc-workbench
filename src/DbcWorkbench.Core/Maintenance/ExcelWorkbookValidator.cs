using System.Globalization;
using System.Text.RegularExpressions;
using NPOI.HSSF.UserModel;
using NPOI.SS.UserModel;
using NPOI.XSSF.UserModel;
using DbcWorkbench.Core.Excel;

namespace DbcWorkbench.Core.Maintenance;

internal static class ExcelWorkbookValidator
{
    private const string IndependentSignalContainerName = "VECTOR__INDEPENDENT_SIG_MSG";
    private const uint IndependentSignalContainerId = 0x40000000;
    private const uint ExtendedZeroId = 0;

    private static readonly string[] RequiredHeaders =
    {
        "Message Name", "Frame Format", "Message ID", "Message Send Type", "Cycle Time",
        "Data Length", "Signal Name", "Description", "Byte Order", "Start Bit", "Bit Length",
        "Data Type", "Factor", "Offset", "Minimum Physical", "Maximum Physical", "Default Value",
        "Unit", "Value Table",
    };

    private static readonly string[] OptionalHeaders =
    {
        "Multiplexing", "Multiplex Ranges", "Signal Groups",
    };

    public static int ValidateFirstSheet(string path)
    {
        using FileStream input = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        IWorkbook workbook;
        Exception? primaryException = null;
        try
        {
            workbook = WorkbookMetadata.CreateWorkbook(input, path);
        }
        catch (Exception exception) when (exception is not FileNotFoundException
                                          and not DirectoryNotFoundException
                                          and not UnauthorizedAccessException)
        {
            throw new InvalidDataException(
                "所选文件不是 DBC Workbench 编辑工作簿，或文件已经损坏。",
                exception);
        }
        try
        {
            DbcWorkbookType workbookType = WorkbookMetadata.Inspect(workbook);
            if (workbookType == DbcWorkbookType.DbcDiffReport)
            {
                throw new InvalidDataException(
                    "所选文件是版本对比报告，不能转换为 DBC；请选择 DBC 编辑工作簿。");
            }
            if (workbookType != DbcWorkbookType.DbcEditableMatrix)
            {
                throw new InvalidDataException(
                    "所选文件不是 DBC Workbench 编辑工作簿；请选择由 DBC Workbench 导出的编辑工作簿。");
            }

            int businessSheetIndex = WorkbookMetadata.FindFirstBusinessSheetIndex(workbook);
            ISheet sheet = businessSheetIndex >= 0
                ? workbook.GetSheetAt(businessSheetIndex)
                : throw new InvalidDataException($"工作簿 '{path}' 中没有可用工作表。");
            ValidateSheet(sheet);
            return businessSheetIndex;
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
        }
    }

    private static void ValidateSheet(ISheet sheet)
    {
        IRow header = sheet.GetRow(0)
            ?? throw Error(sheet, 1, 1, "表头", "缺少必需的表头行。");
        var columns = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (int index = 0; index < RequiredHeaders.Length; index++)
        {
            string expected = RequiredHeaders[index];
            string actual = Normalize(header.GetCell(index)?.ToString());
            if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
            {
                throw Error(sheet, 1, index + 1, expected, "必需列缺失或列顺序不正确。");
            }
            columns.Add(expected, index);
        }

        int nodeStart = RequiredHeaders.Length;
        int lastMatchedOptionalIndex = -1;
        var seenOptionalHeaders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (nodeStart < header.LastCellNum)
        {
            string actual = Normalize(header.GetCell(nodeStart)?.ToString());
            int actualIndex = Array.FindIndex(
                OptionalHeaders,
                candidate => string.Equals(candidate, actual, StringComparison.OrdinalIgnoreCase));
            if (actualIndex < 0) break;
            if (!seenOptionalHeaders.Add(actual))
            {
                throw Error(
                    sheet,
                    1,
                    nodeStart + 1,
                    actual,
                    $"可选列 '{actual}' 重复。可选列必须按此相对顺序排列：{string.Join(", ", OptionalHeaders)}。");
            }
            if (actualIndex <= lastMatchedOptionalIndex)
            {
                throw Error(
                    sheet,
                    1,
                    nodeStart + 1,
                    actual,
                    $"可选列 '{actual}' 顺序错误。可选列必须按此相对顺序排列：{string.Join(", ", OptionalHeaders)}。");
            }
            string canonicalHeader = OptionalHeaders[actualIndex];
            columns.Add(canonicalHeader, nodeStart);
            lastMatchedOptionalIndex = actualIndex;
            nodeStart++;
        }
        if (nodeStart >= header.LastCellNum)
        {
            throw Error(sheet, 1, nodeStart + 1, "节点", "至少需要一个节点列。");
        }
        for (int column = nodeStart; column < header.LastCellNum; column++)
        {
            string node = Normalize(header.GetCell(column)?.ToString());
            if (!IsIdentifier(node))
            {
                throw Error(sheet, 1, column + 1, node, "节点名称必须是有效的 DBC 标识符。");
            }
        }

        bool hasCurrentMessage = false;
        for (int rowIndex = 1; rowIndex <= sheet.LastRowNum; rowIndex++)
        {
            IRow? row = sheet.GetRow(rowIndex);
            if (row is null || IsEmpty(row, header.LastCellNum))
            {
                continue;
            }

            string messageName = Cell(row, columns["Message Name"]);
            string signalName = Cell(row, columns["Signal Name"]);
            bool isMessageRow = !string.IsNullOrWhiteSpace(messageName);
            if (isMessageRow)
            {
                if (!string.IsNullOrWhiteSpace(signalName))
                {
                    throw Error(sheet, rowIndex + 1, columns["Signal Name"] + 1, "Signal Name", "报文行不能同时定义信号。");
                }
                RequireIdentifier(sheet, rowIndex, columns, row, "Message Name");
                bool isIndependentSignalContainer = ValidateIndependentSignalContainer(
                    sheet,
                    rowIndex,
                    columns,
                    row);
                ValidateMessageIdentity(sheet, rowIndex, columns, row, isIndependentSignalContainer);
                RequireByte(
                    sheet,
                    rowIndex,
                    columns,
                    row,
                    "Data Length",
                    minimum: isIndependentSignalContainer ? (byte)0 : (byte)1);
                RequireUInt(sheet, rowIndex, columns, row, "Cycle Time", allowHex: true);
                RequireOneOf(sheet, rowIndex, columns, row, "Message Send Type", "cyclic", "cyclicIfActive", "noMsgSendType");
                ValidateNodeMarkers(sheet, rowIndex, row, header, nodeStart, "S");
                hasCurrentMessage = true;
                continue;
            }

            if (!hasCurrentMessage)
            {
                throw Error(sheet, rowIndex + 1, columns["Message Name"] + 1, "Message Name", "信号行前面没有对应的报文行。");
            }
            RequireIdentifier(sheet, rowIndex, columns, row, "Signal Name");
            RequireUShort(sheet, rowIndex, columns, row, "Start Bit", allowZero: true);
            RequireUShort(sheet, rowIndex, columns, row, "Bit Length", allowZero: false);
            RequireOneOf(sheet, rowIndex, columns, row, "Byte Order", "Intel", "Motorola");
            RequireEnum<EasyDbc.Models.DbcValueType>(sheet, rowIndex, columns, row, "Data Type");
            RequireDouble(sheet, rowIndex, columns, row, "Factor");
            RequireDouble(sheet, rowIndex, columns, row, "Offset");
            RequireOptionalDouble(sheet, rowIndex, columns, row, "Minimum Physical");
            RequireOptionalDouble(sheet, rowIndex, columns, row, "Maximum Physical");
            RequireOptionalDouble(sheet, rowIndex, columns, row, "Default Value");
            RequireOptionalValueTable(sheet, rowIndex, columns, row);
            RequireOptionalMultiplexing(sheet, rowIndex, columns, row);
            RequireOptionalMultiplexRanges(sheet, rowIndex, columns, row);
            RequireOptionalSignalGroups(sheet, rowIndex, columns, row);
            ValidateNodeMarkers(sheet, rowIndex, row, header, nodeStart, "R");
        }
    }

    private static void RequireIdentifier(ISheet sheet, int rowIndex, IReadOnlyDictionary<string, int> columns, IRow row, string name)
    {
        string value = Cell(row, columns[name]);
        if (!IsIdentifier(value))
            throw Error(sheet, rowIndex + 1, columns[name] + 1, name, "内容必须是有效的 DBC 标识符。");
    }

    private static void RequireUInt(ISheet sheet, int rowIndex, IReadOnlyDictionary<string, int> columns, IRow row, string name, bool allowHex)
    {
        string value = Cell(row, columns[name]);
        if (!TryParseUInt(value, allowHex, out _))
            throw Error(sheet, rowIndex + 1, columns[name] + 1, name, $"内容 '{value}' 必须是无符号整数。");
    }

    private static void ValidateMessageIdentity(
        ISheet sheet,
        int rowIndex,
        IReadOnlyDictionary<string, int> columns,
        IRow row,
        bool isIndependentSignalContainer)
    {
        const string idName = "Message ID";
        const string formatName = "Frame Format";
        string idText = Cell(row, columns[idName]);
        string format = Cell(row, columns[formatName]);
        bool parsed = TryParseUInt(idText, allowHex: true, out uint id);
        bool isContainerId = isIndependentSignalContainer
                             && (id == IndependentSignalContainerId || id == ExtendedZeroId);
        if (!parsed || (id > 0x1FFFFFFF && !isContainerId))
        {
            throw Error(sheet, rowIndex + 1, columns[idName] + 1, idName,
                $"内容 '{idText}' 必须是 0 到 0x1FFFFFFF 范围内的 CAN ID。");
        }

        bool isStandard = format.Equals("Normal", StringComparison.OrdinalIgnoreCase)
            || format.Equals("Standard", StringComparison.OrdinalIgnoreCase)
            || format.Equals("StandardCAN", StringComparison.OrdinalIgnoreCase)
            || format.Equals("StandardCAN_FD", StringComparison.OrdinalIgnoreCase);
        bool isExtended = format.Equals("Extended", StringComparison.OrdinalIgnoreCase)
            || format.Equals("ExtendedCAN", StringComparison.OrdinalIgnoreCase)
            || format.Equals("ExtendedCAN_FD", StringComparison.OrdinalIgnoreCase)
            || format.Equals("J1939", StringComparison.OrdinalIgnoreCase)
            || format.Equals("J1939PG", StringComparison.OrdinalIgnoreCase);
        if (!isStandard && !isExtended)
        {
            throw Error(sheet, rowIndex + 1, columns[formatName] + 1, formatName,
                $"无法识别帧格式：'{format}'。");
        }
        if (isStandard && id > 0x7FF)
        {
            throw Error(sheet, rowIndex + 1, columns[idName] + 1, idName,
                $"内容 '{idText}' 与帧格式 {format} 冲突；标准帧必须使用 11 位 CAN ID。");
        }
    }

    private static bool ValidateIndependentSignalContainer(
        ISheet sheet,
        int rowIndex,
        IReadOnlyDictionary<string, int> columns,
        IRow row)
    {
        const string nameColumn = "Message Name";
        const string idColumn = "Message ID";
        const string dlcColumn = "Data Length";
        string messageName = Cell(row, columns[nameColumn]);
        string idText = Cell(row, columns[idColumn]);
        string dlcText = Cell(row, columns[dlcColumn]);
        string frameFormat = Cell(row, columns["Frame Format"]);
        bool hasContainerName = messageName == IndependentSignalContainerName;
        bool hasParsedId = TryParseUInt(idText, allowHex: true, out uint id);
        bool hasFullContainerId = hasParsedId && id == IndependentSignalContainerId;
        bool isExtendedFormat = frameFormat.Equals("Extended", StringComparison.OrdinalIgnoreCase)
                                || frameFormat.Equals("ExtendedCAN", StringComparison.OrdinalIgnoreCase)
                                || frameFormat.Equals("ExtendedCAN_FD", StringComparison.OrdinalIgnoreCase)
                                || frameFormat.Equals("J1939", StringComparison.OrdinalIgnoreCase)
                                || frameFormat.Equals("J1939PG", StringComparison.OrdinalIgnoreCase);
        bool hasExtendedZeroId = hasContainerName
                                 && hasParsedId
                                 && id == ExtendedZeroId
                                 && isExtendedFormat;
        bool hasContainerId = hasFullContainerId || hasExtendedZeroId;
        bool hasZeroDlc = byte.TryParse(
                              dlcText,
                              NumberStyles.Integer,
                              CultureInfo.InvariantCulture,
                              out byte dlc)
                          && dlc == 0;

        if (hasContainerName && hasContainerId && hasZeroDlc)
        {
            return true;
        }

        const string tupleRequirement =
            "独立信号容器必须同时满足：Message Name 为 'VECTOR__INDEPENDENT_SIG_MSG'，" +
            "Message ID 为 0x40000000，或使用 ExtendedCAN 且 Message ID 为 0，" +
            "并且 Data Length 为 0。其他报文的 CAN ID 必须为 0 到 0x1FFFFFFF，" +
            "Data Length 必须为 1 到 255。";
        if (hasContainerName && !hasContainerId)
        {
            throw Error(sheet, rowIndex + 1, columns[idColumn] + 1, idColumn, tupleRequirement);
        }
        if (hasContainerName && !hasZeroDlc)
        {
            throw Error(sheet, rowIndex + 1, columns[dlcColumn] + 1, dlcColumn, tupleRequirement);
        }
        if (hasFullContainerId)
        {
            throw Error(sheet, rowIndex + 1, columns[idColumn] + 1, idColumn, tupleRequirement);
        }
        if (hasZeroDlc)
        {
            throw Error(sheet, rowIndex + 1, columns[dlcColumn] + 1, dlcColumn, tupleRequirement);
        }

        return false;
    }

    private static void RequireByte(ISheet sheet, int rowIndex, IReadOnlyDictionary<string, int> columns, IRow row, string name, byte minimum)
    {
        string value = Cell(row, columns[name]);
        if (!byte.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out byte parsed) || parsed < minimum)
            throw Error(sheet, rowIndex + 1, columns[name] + 1, name, $"内容 '{value}' 必须是 {minimum} 到 255 范围内的整数。");
    }

    private static bool TryParseUInt(string value, bool allowHex, out uint parsed)
    {
        if (allowHex && value.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            return uint.TryParse(value[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out parsed);
        }

        return uint.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed);
    }

    private static void RequireUShort(ISheet sheet, int rowIndex, IReadOnlyDictionary<string, int> columns, IRow row, string name, bool allowZero)
    {
        string value = Cell(row, columns[name]);
        bool valid = value.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            ? ushort.TryParse(value[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ushort hex)
                && (allowZero || hex > 0)
            : ushort.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out ushort number)
                && (allowZero || number > 0);
        if (!valid) throw Error(sheet, rowIndex + 1, columns[name] + 1, name, $"内容 '{value}' 必须是有效的无符号整数。");
    }

    private static void RequireDouble(ISheet sheet, int rowIndex, IReadOnlyDictionary<string, int> columns, IRow row, string name)
    {
        string value = Cell(row, columns[name]);
        if (!TryParseDouble(value))
            throw Error(sheet, rowIndex + 1, columns[name] + 1, name, $"内容 '{value}' 必须是数值。");
    }

    private static void RequireOptionalDouble(ISheet sheet, int rowIndex, IReadOnlyDictionary<string, int> columns, IRow row, string name)
    {
        string value = Cell(row, columns[name]);
        if (value.Length > 0 && !TryParseDouble(value))
            throw Error(sheet, rowIndex + 1, columns[name] + 1, name, $"内容 '{value}' 必须是数值或留空。");
    }

    private static void RequireOptionalValueTable(ISheet sheet, int rowIndex, IReadOnlyDictionary<string, int> columns, IRow row)
    {
        const string name = "Value Table";
        string value = Cell(row, columns[name]);
        if (value.Length == 0) return;

        string[] entries = value.Trim().Replace(",", ":").Replace("：", ":").Replace("，", ":")
            .Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.RemoveEmptyEntries);
        bool valid = entries.Length > 0 && entries.All(entry =>
        {
            string[] parts = entry.Split(new[] { ':' }, 2);
            return parts.Length == 2 &&
                   parts[0].StartsWith("0x", StringComparison.Ordinal) &&
                   int.TryParse(parts[0][2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out _);
        });
        if (!valid)
            throw Error(sheet, rowIndex + 1, columns[name] + 1, name, $"内容 '{value}' 必须每行使用一个 '0xKEY:Text' 条目，Text 可以为空。");
    }

    private static bool TryParseDouble(string value)
        => double.TryParse(value, NumberStyles.Float, CultureInfo.CurrentCulture, out _)
           || double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out _);

    private static void RequireOptionalMultiplexing(ISheet sheet, int rowIndex, IReadOnlyDictionary<string, int> columns, IRow row)
    {
        const string name = "Multiplexing";
        if (!columns.TryGetValue(name, out int column)) return;
        string original = RawCell(row, column);
        string value = original.Trim();
        if (value.Length > 0 && !Regex.IsMatch(value, @"^[Mm\d]+$"))
            throw Error(sheet, rowIndex + 1, column + 1, name, $"内容 '{original}' 只能包含 M、m 和数字。");
    }

    private static void RequireOptionalMultiplexRanges(ISheet sheet, int rowIndex, IReadOnlyDictionary<string, int> columns, IRow row)
    {
        const string name = "Multiplex Ranges";
        if (!columns.TryGetValue(name, out int column)) return;
        string original = RawCell(row, column);
        string value = original.Trim();
        if (value.Length == 0) return;

        string[] entries = value.Split(new[] { ';', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        bool valid = entries.Length > 0 && entries.All(entry =>
        {
            string[] parts = entry.Split(new[] { ':' }, 2);
            if (parts.Length != 2 || string.IsNullOrWhiteSpace(parts[0])) return false;
            string[] ranges = parts[1].Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
            return ranges.Length > 0 && ranges.All(range =>
            {
                string[] bounds = range.Trim().Split(new[] { '-' }, 2);
                return bounds.Length == 2 &&
                       int.TryParse(bounds[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out _) &&
                       int.TryParse(bounds[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out _);
            });
        });
        if (!valid)
            throw Error(sheet, rowIndex + 1, column + 1, name, $"内容 '{original}' 必须使用 'MuxSignal:from-to[,from-to]' 格式。");
    }

    private static void RequireOptionalSignalGroups(ISheet sheet, int rowIndex, IReadOnlyDictionary<string, int> columns, IRow row)
    {
        const string name = "Signal Groups";
        if (!columns.TryGetValue(name, out int column)) return;
        string original = RawCell(row, column);
        string value = original.Trim();
        if (value.Length == 0) return;

        string[] entries = value.Split(new[] { ';', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        bool valid = entries.Length > 0 && entries.All(entry =>
            Regex.IsMatch(entry.Trim(), @"^\w+(?:\(\d+\))?$"));
        if (!valid)
            throw Error(sheet, rowIndex + 1, column + 1, name, $"内容 '{original}' 必须使用 'Group' 或 'Group(repetitions)' 格式。");
    }

    private static void ValidateNodeMarkers(
        ISheet sheet,
        int rowIndex,
        IRow row,
        IRow header,
        int nodeStart,
        string acceptedMarker)
    {
        for (int column = nodeStart; column < header.LastCellNum; column++)
        {
            string value = Cell(row, column);
            if (value.Length > 0 && !string.Equals(value, acceptedMarker, StringComparison.OrdinalIgnoreCase))
            {
                string nodeName = Normalize(header.GetCell(column)?.ToString());
                throw Error(
                    sheet,
                    rowIndex + 1,
                    column + 1,
                    nodeName,
                    $"此类行的内容 '{value}' 必须是 '{acceptedMarker}' 或留空。");
            }
        }
    }

    private static void RequireEnum<T>(ISheet sheet, int rowIndex, IReadOnlyDictionary<string, int> columns, IRow row, string name) where T : struct, Enum
    {
        string value = Cell(row, columns[name]);
        if (!Enum.TryParse<T>(value, ignoreCase: false, out _))
            throw Error(sheet, rowIndex + 1, columns[name] + 1, name, $"内容 '{value}' 必须是以下选项之一：{string.Join(", ", Enum.GetNames<T>())}。");
    }

    private static void RequireOneOf(ISheet sheet, int rowIndex, IReadOnlyDictionary<string, int> columns, IRow row, string name, params string[] accepted)
    {
        string value = Cell(row, columns[name]);
        if (!accepted.Any(item => value.Contains(item, StringComparison.OrdinalIgnoreCase)))
            throw Error(sheet, rowIndex + 1, columns[name] + 1, name, $"无法识别内容：'{value}'。");
    }

    private static string Cell(IRow row, int column) => row.GetCell(column)?.ToString()?.Trim() ?? string.Empty;
    private static string RawCell(IRow row, int column) => row.GetCell(column)?.ToString() ?? string.Empty;
    private static bool IsEmpty(IRow row, int columns) => Enumerable.Range(0, columns).All(column => string.IsNullOrWhiteSpace(Cell(row, column)));
    private static bool IsIdentifier(string value) => !string.IsNullOrWhiteSpace(value) && Regex.IsMatch(value, @"^[A-Za-z_][A-Za-z0-9_]*$");
    private static string Normalize(string? value) => string.Join(' ', (value ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static InvalidDataException Error(ISheet sheet, int row, int column, string name, string detail)
        => new($"工作表 '{sheet.SheetName}'，第 {row} 行，第 {column} 列（'{name}'）：{detail}");
}
