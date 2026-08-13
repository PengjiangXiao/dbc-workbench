using NPOI.HSSF.UserModel;
using NPOI.SS.UserModel;
using NPOI.XSSF.UserModel;

namespace DbcWorkbench.Core.Excel;

internal enum DbcWorkbookType
{
    Unknown,
    DbcEditableMatrix,
    DbcDiffReport,
}

internal static class WorkbookMetadata
{
    internal const string SheetName = "_DBC_WORKBENCH_METADATA";
    private const string ProductName = "DBC Workbench";
    private const string SchemaVersion = "1";

    private static readonly string[] EditableMatrixHeaders =
    {
        "Message Name", "Frame Format", "Message ID", "Message Send Type", "Cycle Time",
        "Data Length", "Signal Name", "Description", "Byte Order", "Start Bit", "Bit Length",
        "Data Type", "Factor", "Offset", "Minimum Physical", "Maximum Physical", "Default Value",
        "Unit", "Value Table",
    };

    private static readonly string[] DiffHeaders =
    {
        "类别", "变更类型", "报文", "信号", "字段", "旧值", "新值", "破坏性",
    };

    public static void Write(
        IWorkbook workbook,
        DbcWorkbookType workbookType,
        string? sourceDbcEncoding = null)
    {
        ArgumentNullException.ThrowIfNull(workbook);
        if (workbookType == DbcWorkbookType.Unknown)
        {
            throw new ArgumentOutOfRangeException(nameof(workbookType));
        }

        int existingIndex = workbook.GetSheetIndex(SheetName);
        if (existingIndex >= 0)
        {
            workbook.RemoveSheetAt(existingIndex);
        }

        ISheet metadata = workbook.CreateSheet(SheetName);
        WriteEntry(metadata, 0, "Product", ProductName);
        WriteEntry(metadata, 1, "WorkbookType", workbookType.ToString());
        WriteEntry(metadata, 2, "SchemaVersion", SchemaVersion);
        if (!string.IsNullOrWhiteSpace(sourceDbcEncoding))
        {
            WriteEntry(metadata, 3, "SourceDbcEncoding", sourceDbcEncoding);
        }
        workbook.SetSheetHidden(workbook.GetSheetIndex(metadata), SheetVisibility.Hidden);
    }

    public static void WriteToFile(
        string path,
        DbcWorkbookType workbookType,
        string? sourceDbcEncoding = null)
    {
        IWorkbook workbook;
        using (var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            workbook = CreateWorkbook(input, path);
        }

        Exception? primaryException = null;
        try
        {
            Write(workbook, workbookType, sourceDbcEncoding);
            using var output = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
            workbook.Write(output);
        }
        catch (Exception exception)
        {
            primaryException = exception;
            throw;
        }
        finally
        {
            ClosePreservingPrimaryException(workbook, primaryException is not null);
        }
    }

    public static string? ReadSourceDbcEncodingFromFile(string path)
    {
        using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        IWorkbook workbook = CreateWorkbook(input, path);
        try
        {
            if (ReadDeclaredType(workbook.GetSheet(SheetName)) != DbcWorkbookType.DbcEditableMatrix)
            {
                return null;
            }
            return ReadEntries(workbook.GetSheet(SheetName))
                .TryGetValue("SourceDbcEncoding", out string? value)
                && !string.IsNullOrWhiteSpace(value)
                    ? value
                    : null;
        }
        finally
        {
            ClosePreservingPrimaryException(workbook, suppressFailure: false);
        }
    }

    public static DbcWorkbookType Inspect(IWorkbook workbook)
    {
        ArgumentNullException.ThrowIfNull(workbook);

        DbcWorkbookType declaredType = ReadDeclaredType(workbook.GetSheet(SheetName));
        int firstBusinessSheetIndex = FindFirstBusinessSheetIndex(workbook);
        if (firstBusinessSheetIndex < 0)
        {
            return DbcWorkbookType.Unknown;
        }

        ISheet firstBusinessSheet = workbook.GetSheetAt(firstBusinessSheetIndex);
        DbcWorkbookType structuralType = InspectStructure(firstBusinessSheet);
        if (structuralType == DbcWorkbookType.Unknown)
        {
            return DbcWorkbookType.Unknown;
        }

        if (declaredType == DbcWorkbookType.Unknown)
        {
            return structuralType;
        }

        return declaredType == structuralType ? declaredType : structuralType;
    }

    public static void ValidateGeneratedMetadata(IWorkbook workbook, DbcWorkbookType expectedType)
    {
        ArgumentNullException.ThrowIfNull(workbook);
        if (expectedType == DbcWorkbookType.Unknown)
        {
            throw new ArgumentOutOfRangeException(nameof(expectedType));
        }

        int metadataIndex = workbook.GetSheetIndex(SheetName);
        if (metadataIndex < 0)
        {
            throw new InvalidDataException("生成的工作簿缺少 DBC Workbench 产品元数据。");
        }
        if (!workbook.IsSheetHidden(metadataIndex) && !workbook.IsSheetVeryHidden(metadataIndex))
        {
            throw new InvalidDataException("生成的工作簿产品元数据工作表必须隐藏。");
        }

        DbcWorkbookType declaredType = ReadDeclaredType(workbook.GetSheetAt(metadataIndex));
        if (declaredType != expectedType)
        {
            throw new InvalidDataException(
                $"生成的工作簿产品元数据类型无效，期望类型：{expectedType}。");
        }
    }

    private static DbcWorkbookType ReadDeclaredType(ISheet? metadata)
    {
        if (metadata is null) return DbcWorkbookType.Unknown;

        IReadOnlyDictionary<string, string> entries = ReadEntries(metadata);
        if (!entries.TryGetValue("Product", out string? product)
            || !string.Equals(product, ProductName, StringComparison.Ordinal)
            || !entries.TryGetValue("SchemaVersion", out string? version)
            || !string.Equals(version, SchemaVersion, StringComparison.Ordinal)
            || !entries.TryGetValue("WorkbookType", out string? type)
            || !Enum.TryParse(type, ignoreCase: false, out DbcWorkbookType parsed)
            || parsed == DbcWorkbookType.Unknown)
        {
            return DbcWorkbookType.Unknown;
        }

        return parsed;
    }

    private static DbcWorkbookType InspectStructure(ISheet sheet)
    {
        if (string.Equals(sheet.SheetName, "DBC Diff", StringComparison.OrdinalIgnoreCase)
            || HasHeaders(sheet, DiffHeaders))
        {
            return DbcWorkbookType.DbcDiffReport;
        }

        if (HasHeaders(sheet, EditableMatrixHeaders)
            || IsLegacyEditableMatrixCandidate(sheet))
        {
            return DbcWorkbookType.DbcEditableMatrix;
        }

        return DbcWorkbookType.Unknown;
    }

    public static IWorkbook CreateWorkbook(Stream input, string path)
        => Path.GetExtension(path).Equals(".xls", StringComparison.OrdinalIgnoreCase)
            ? new HSSFWorkbook(input)
            : new XSSFWorkbook(input);

    public static int FindFirstBusinessSheetIndex(IWorkbook workbook)
    {
        ArgumentNullException.ThrowIfNull(workbook);
        for (int index = 0; index < workbook.NumberOfSheets; index++)
        {
            if (!string.Equals(
                    workbook.GetSheetAt(index).SheetName,
                    SheetName,
                    StringComparison.OrdinalIgnoreCase))
            {
                return index;
            }
        }
        return -1;
    }

    public static void ClosePreservingPrimaryException(IWorkbook workbook, bool suppressFailure)
    {
        try
        {
            workbook.Close();
        }
        catch when (suppressFailure)
        {
        }
    }

    private static void WriteEntry(ISheet sheet, int rowIndex, string key, string value)
    {
        IRow row = sheet.CreateRow(rowIndex);
        row.CreateCell(0).SetCellValue(key);
        row.CreateCell(1).SetCellValue(value);
    }

    private static IReadOnlyDictionary<string, string> ReadEntries(ISheet sheet)
    {
        var entries = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int rowIndex = sheet.FirstRowNum; rowIndex <= sheet.LastRowNum; rowIndex++)
        {
            IRow? row = sheet.GetRow(rowIndex);
            string key = row?.GetCell(0)?.ToString()?.Trim() ?? string.Empty;
            if (key.Length == 0) continue;
            entries[key] = row?.GetCell(1)?.ToString()?.Trim() ?? string.Empty;
        }
        return entries;
    }

    private static bool HasHeaders(ISheet sheet, IReadOnlyList<string> expected)
    {
        IRow? header = sheet.GetRow(0);
        if (header is null || header.LastCellNum < expected.Count) return false;

        for (int column = 0; column < expected.Count; column++)
        {
            string actual = Normalize(header.GetCell(column)?.ToString());
            if (!string.Equals(actual, expected[column], StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }
        return true;
    }

    private static bool IsLegacyEditableMatrixCandidate(ISheet sheet)
    {
        if (!string.Equals(sheet.SheetName, "Matrix", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        IRow? header = sheet.GetRow(0);
        if (header is null) return false;

        int matchedHeaders = 0;
        int nextExpectedIndex = 0;
        for (int column = 0; column < header.LastCellNum; column++)
        {
            string actual = Normalize(header.GetCell(column)?.ToString());
            int laterMatch = Array.FindIndex(
                EditableMatrixHeaders,
                nextExpectedIndex,
                candidate => string.Equals(candidate, actual, StringComparison.OrdinalIgnoreCase));
            if (laterMatch >= 0)
            {
                matchedHeaders++;
                nextExpectedIndex = laterMatch + 1;
            }
        }

        return matchedHeaders >= EditableMatrixHeaders.Length - 1;
    }

    private static string Normalize(string? value)
        => string.Join(' ', (value ?? string.Empty)
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
