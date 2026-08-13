using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace DbcWorkbench.App.Test;

public sealed class WindowStartupTests
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr handle, out Rect rect);

    private delegate bool EnumWindowProc(IntPtr handle, IntPtr parameter);

    [DllImport("user32.dll")]
    private static extern bool EnumChildWindows(IntPtr parent, EnumWindowProc callback, IntPtr parameter);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr handle, StringBuilder text, int maximum);

    [Test]
    public void Executable_StartsTheMainWorkspaceInsteadOfAnErrorDialog()
    {
        string executable = Path.ChangeExtension(typeof(App).Assembly.Location, ".exe");
        var startInfo = new ProcessStartInfo(executable) { UseShellExecute = false };
        startInfo.Environment.Remove("windir");
        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("无法启动 GUI 测试进程");

        try
        {
            IntPtr handle = WaitForMainWindow(process, TimeSpan.FromSeconds(8));
            Assert.That(GetWindowRect(handle, out Rect rect), Is.True);
            if (rect.Right - rect.Left < 1040 || rect.Bottom - rect.Top < 700)
                Assert.Fail($"GUI 显示了异常对话框：{string.Join(" | ", ReadChildTexts(handle))}");
            Assert.Multiple(() =>
            {
                Assert.That(rect.Right - rect.Left, Is.GreaterThanOrEqualTo(1040));
                Assert.That(rect.Bottom - rect.Top, Is.GreaterThanOrEqualTo(700));
            });
        }
        finally
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
        }
    }

    private static IReadOnlyList<string> ReadChildTexts(IntPtr parent)
    {
        var result = new List<string>();
        EnumChildWindows(parent, (handle, _) =>
        {
            var buffer = new StringBuilder(4096);
            if (GetWindowText(handle, buffer, buffer.Capacity) > 0)
                result.Add(buffer.ToString());
            return true;
        }, IntPtr.Zero);
        return result;
    }

    private static IntPtr WaitForMainWindow(Process process, TimeSpan timeout)
    {
        var stopwatch = Stopwatch.StartNew();
        while (stopwatch.Elapsed < timeout)
        {
            process.Refresh();
            if (process.HasExited)
                Assert.Fail($"GUI 进程在显示主窗口前退出，退出码 {process.ExitCode}");
            if (process.MainWindowHandle != IntPtr.Zero)
                return process.MainWindowHandle;
            Thread.Sleep(100);
        }

        Assert.Fail("GUI 进程在 8 秒内没有显示窗口");
        return IntPtr.Zero;
    }
}
