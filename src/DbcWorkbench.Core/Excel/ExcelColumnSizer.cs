using NPOI.SS.UserModel;
using System.Globalization;

namespace DbcWorkbench.Core.Excel;

internal static class ExcelColumnSizer
{
    private const int WidthUnit = 256;
    private const int ExcelMaximumWidth = 255 * WidthUnit;

    public static void ApplyDiffWorkbook(IWorkbook workbook)
    {
        ArgumentNullException.ThrowIfNull(workbook);

        Apply(
            workbook,
            workbook.GetSheet("DBC Diff"),
            new[]
            {
                Rule(0, 8, 14),
                Rule(1, 10, 18),
                Rule(2, 12, 32),
                Rule(3, 12, 32),
                Rule(4, 10, 28),
                Rule(5, 24, 48, wrap: true),
                Rule(6, 24, 48, wrap: true),
                Rule(7, 8, 14),
            });

        Apply(
            workbook,
            workbook.GetSheet("汇总"),
            new[]
            {
                Rule(0, 10, 24),
                Rule(1, 12, 48, wrap: true),
            });

        Apply(
            workbook,
            workbook.GetSheet("新增信号清单"),
            new[]
            {
                Rule(0, 12, 32), Rule(1, 12, 16), Rule(2, 8, 12), Rule(3, 12, 32),
                Rule(4, 8, 14), Rule(5, 8, 14), Rule(6, 10, 14), Rule(7, 8, 14),
                Rule(8, 8, 16), Rule(9, 8, 16), Rule(10, 10, 18), Rule(11, 10, 18),
                Rule(12, 10, 18), Rule(13, 8, 18), Rule(14, 12, 32),
                Rule(15, 24, 48, wrap: true), Rule(16, 24, 48, wrap: true),
                Rule(17, 12, 32, wrap: true), Rule(18, 24, 40, wrap: true),
            });
    }

    public static void ApplyEditableWorkbookToFile(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        IWorkbook workbook;
        using (var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            workbook = WorkbookMetadata.CreateWorkbook(input, path);
        }

        Exception? primaryException = null;
        try
        {
            ISheet? matrix = workbook.GetSheet("Matrix");
            if (matrix is not null)
            {
                ApplyEditableMatrix(workbook, matrix);
            }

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
            WorkbookMetadata.ClosePreservingPrimaryException(workbook, primaryException is not null);
        }
    }

    private static void ApplyEditableMatrix(IWorkbook workbook, ISheet sheet)
    {
        IReadOnlyDictionary<string, int> columns = ReadHeaderColumns(sheet);
        var rules = new List<ColumnRule>();

        Add(rules, columns, "Message Name", 16, 32);
        Add(rules, columns, "Frame Format", 12, 18);
        Add(rules, columns, "Message ID", 12, 16);
        Add(rules, columns, "Message Send Type", 14, 22);
        Add(rules, columns, "Cycle Time", 10, 16);
        Add(rules, columns, "Data Length", 10, 16);
        Add(rules, columns, "Signal Name", 16, 32);
        Add(rules, columns, "Description", 16, 48, wrap: true);
        Add(rules, columns, "Byte Order", 10, 16);
        Add(rules, columns, "Start Bit", 10, 16);
        Add(rules, columns, "Bit Length", 10, 16);
        Add(rules, columns, "Data Type", 10, 16);
        Add(rules, columns, "Factor", 8, 16);
        Add(rules, columns, "Offset", 8, 16);
        Add(rules, columns, "Minimum Physical", 14, 20);
        Add(rules, columns, "Maximum Physical", 14, 20);
        Add(rules, columns, "Default Value", 12, 20);
        Add(rules, columns, "Unit", 8, 18);
        Add(rules, columns, "Value Table", 16, 48, wrap: true);
        Add(rules, columns, "Multiplexing", 12, 32, wrap: true);
        Add(rules, columns, "Multiplex Ranges", 16, 40, wrap: true);
        Add(rules, columns, "Signal Groups", 16, 40, wrap: true);

        var configuredColumns = rules.Select(rule => rule.ColumnIndex).ToHashSet();
        IRow? header = sheet.GetRow(sheet.FirstRowNum);
        if (header is not null)
        {
            for (int column = Math.Max(0, (int)header.FirstCellNum); column < header.LastCellNum; column++)
            {
                if (!configuredColumns.Contains(column))
                {
                    rules.Add(Rule(column, 8, 24));
                }
            }
        }

        Apply(workbook, sheet, rules);
    }

    private static void Apply(IWorkbook workbook, ISheet? sheet, IReadOnlyList<ColumnRule> rules)
    {
        if (sheet is null) return;

        var wrappedStyles = new Dictionary<short, ICellStyle>();
        foreach (ColumnRule rule in rules)
        {
            int widest = 0;
            for (int rowIndex = sheet.FirstRowNum; rowIndex <= sheet.LastRowNum; rowIndex++)
            {
                IRow? row = sheet.GetRow(rowIndex);
                ICell? cell = row?.GetCell(rule.ColumnIndex);
                if (cell is null) continue;

                widest = Math.Max(widest, MeasureDisplayWidth(CellText(cell)));
                if (rule.Wrap && cell.CellType != CellType.Blank)
                {
                    cell.CellStyle = GetWrappedStyle(workbook, cell.CellStyle, wrappedStyles);
                }
            }

            int characterWidth = Math.Clamp(widest + 2, rule.MinimumCharacters, rule.MaximumCharacters);
            sheet.SetColumnWidth(
                rule.ColumnIndex,
                Math.Min(characterWidth * WidthUnit, ExcelMaximumWidth));
        }
    }

    private static string CellText(ICell cell)
    {
        return cell.CellType switch
        {
            CellType.String => cell.StringCellValue,
            CellType.Numeric => cell.NumericCellValue.ToString(CultureInfo.InvariantCulture),
            CellType.Boolean => cell.BooleanCellValue ? "TRUE" : "FALSE",
            CellType.Formula => cell.ToString() ?? string.Empty,
            _ => cell.ToString() ?? string.Empty,
        };
    }

    private static int MeasureDisplayWidth(string value)
    {
        int currentLine = 0;
        int widestLine = 0;
        foreach (char character in value)
        {
            if (character == '\r') continue;
            if (character == '\n')
            {
                widestLine = Math.Max(widestLine, currentLine);
                currentLine = 0;
                continue;
            }

            currentLine += character switch
            {
                '\t' => 4,
                >= '\u1100' => 2,
                _ => 1,
            };
        }

        return Math.Max(widestLine, currentLine);
    }

    private static ICellStyle GetWrappedStyle(
        IWorkbook workbook,
        ICellStyle source,
        IDictionary<short, ICellStyle> cache)
    {
        if (source.WrapText) return source;
        if (cache.TryGetValue(source.Index, out ICellStyle? wrapped)) return wrapped;

        wrapped = workbook.CreateCellStyle();
        wrapped.CloneStyleFrom(source);
        wrapped.WrapText = true;
        cache[source.Index] = wrapped;
        return wrapped;
    }

    private static IReadOnlyDictionary<string, int> ReadHeaderColumns(ISheet sheet)
    {
        var columns = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        IRow? header = sheet.GetRow(sheet.FirstRowNum);
        if (header is null) return columns;

        for (int column = header.FirstCellNum; column < header.LastCellNum; column++)
        {
            string normalized = NormalizeHeader(header.GetCell(column)?.ToString());
            if (normalized.Length > 0) columns[normalized] = column;
        }
        return columns;
    }

    private static string NormalizeHeader(string? value)
        => string.Join(' ', (value ?? string.Empty)
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static void Add(
        ICollection<ColumnRule> rules,
        IReadOnlyDictionary<string, int> columns,
        string header,
        int minimumCharacters,
        int maximumCharacters,
        bool wrap = false)
    {
        if (columns.TryGetValue(header, out int column))
        {
            rules.Add(Rule(column, minimumCharacters, maximumCharacters, wrap));
        }
    }

    private static ColumnRule Rule(
        int columnIndex,
        int minimumCharacters,
        int maximumCharacters,
        bool wrap = false)
        => new(columnIndex, minimumCharacters, maximumCharacters, wrap);

    private sealed record ColumnRule(
        int ColumnIndex,
        int MinimumCharacters,
        int MaximumCharacters,
        bool Wrap);
}
