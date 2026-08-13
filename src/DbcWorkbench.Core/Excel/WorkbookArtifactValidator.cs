using NPOI.SS.UserModel;
using DbcWorkbench.Core.Maintenance;
using EasyDbc.Models;
using EasyDbc.Parsers;

namespace DbcWorkbench.Core.Excel;

internal static class WorkbookArtifactValidator
{
    public static void ValidateEditableMatrix(string path)
    {
        ValidateWorkbook(
            path,
            DbcWorkbookType.DbcEditableMatrix,
            new[] { "Matrix" });

        int sheetIndex = ExcelWorkbookValidator.ValidateFirstSheet(path);
        var parser = new ExcelParser { ParseSignalGroupColumns = true };
        ExcelParserState state = parser.ParseSheetIndexFromPath(path, sheetIndex, out Dbc dbc);
        if (state != ExcelParserState.Success || dbc is null)
        {
            throw new InvalidDataException(
                $"生成的 Excel 编辑工作簿无法重新解析，解析状态：{state}。");
        }
    }

    public static void ValidateDiffReport(string path, bool requireAddedSignalsSheet)
    {
        string[] requiredSheets = requireAddedSignalsSheet
            ? new[] { "DBC Diff", "汇总", "新增信号清单" }
            : new[] { "DBC Diff", "汇总" };
        ValidateWorkbook(path, DbcWorkbookType.DbcDiffReport, requiredSheets);
    }

    private static void ValidateWorkbook(
        string path,
        DbcWorkbookType expectedType,
        IReadOnlyCollection<string> requiredSheets)
    {
        IWorkbook workbook;
        using (var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            workbook = WorkbookMetadata.CreateWorkbook(input, path);
        }

        Exception? primaryException = null;
        try
        {
            WorkbookMetadata.ValidateGeneratedMetadata(workbook, expectedType);
            if (WorkbookMetadata.Inspect(workbook) != expectedType)
            {
                throw new InvalidDataException($"生成的工作簿类型无效，期望类型：{expectedType}。");
            }

            foreach (string sheetName in requiredSheets)
            {
                RequireSheet(workbook, sheetName);
            }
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

    private static void RequireSheet(IWorkbook workbook, string sheetName)
    {
        ISheet? sheet = workbook.GetSheet(sheetName);
        if (sheet is null || sheet.GetRow(0) is null)
        {
            throw new InvalidDataException($"生成的工作簿缺少有效工作表 '{sheetName}'。");
        }
    }
}
