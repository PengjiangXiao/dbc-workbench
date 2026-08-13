using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using DbcWorkbench.Core;
using NPOI.XSSF.UserModel;

namespace DbcWorkbench.App.Test;

[NonParallelizable]
public sealed class DiffExcelExportTests
{
    [Test]
    [Apartment(ApartmentState.STA)]
    public async Task ExportDiffExcelAsync_UsesSourceNamesCapturedWithDiff()
    {
        string path = Path.Combine(
            TestContext.CurrentContext.WorkDirectory,
            $"{Guid.NewGuid():N}_dbc-diff.xlsx");
        var errors = new List<string>();
        var window = new MainWindow(() => true, null, errors.Add);

        try
        {
            CaptureDiffResult(window, new DbcDiff
            {
                NodeDiffs = { new NodeDiff { Kind = ChangeKind.Added, Name = "ECU" } },
                Summary = new DiffSummary { NodesAdded = 1 },
            }, @"D:\input\baseline.dbc", @"D:\input\revised.dbc");
            Find<TextBox>(window, "DiffBaselinePathTextBox").Text = @"D:\other\changed-baseline.dbc";
            Find<TextBox>(window, "DiffRevisedPathTextBox").Text = @"D:\other\changed-revised.dbc";

            await InvokeExport(window, path);

            Assert.That(errors, Is.Empty);
            Assert.That(File.Exists(path), Is.True);
            using var stream = File.OpenRead(path);
            using var workbook = new XSSFWorkbook(stream);
            var summary = workbook.GetSheet("汇总");
            Assert.Multiple(() =>
            {
                Assert.That(summary.GetRow(1).GetCell(1).StringCellValue, Is.EqualTo("baseline.dbc"));
                Assert.That(summary.GetRow(2).GetCell(1).StringCellValue, Is.EqualTo("revised.dbc"));
            });
        }
        finally
        {
            window.Close();
            if (File.Exists(path)) File.Delete(path);
        }
    }

    private static void CaptureDiffResult(
        MainWindow window,
        DbcDiff diff,
        string baselinePath,
        string revisedPath)
    {
        MethodInfo method = typeof(MainWindow).GetMethod(
            "CaptureDiffResult",
            BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new AssertionException("MainWindow 缺少绑定差异结果与源文件名的 CaptureDiffResult");
        method.Invoke(window, new object[] { diff, baselinePath, revisedPath });
    }

    private static async Task InvokeExport(MainWindow window, string path)
    {
        MethodInfo method = typeof(MainWindow).GetMethod(
            "ExportDiffExcelAsync",
            BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new AssertionException("MainWindow 缺少可回归测试的 Diff Excel 导出路径");
        Task task = (Task)(method.Invoke(window, new object[] { path })
            ?? throw new AssertionException("ExportDiffExcelAsync did not return Task"));
        await task;
    }

    private static T Find<T>(FrameworkElement root, string name) where T : FrameworkElement =>
        root.FindName(name) as T ?? throw new AssertionException($"找不到控件 {name}");
}
