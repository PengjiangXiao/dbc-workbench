using System.Threading;
using System.Runtime.InteropServices;

namespace DbcWorkbench.App.Test;

[Apartment(ApartmentState.STA)]
[NonParallelizable]
public sealed class BrandingContractTests
{
    private delegate bool EnumResourceNameProc(IntPtr module, IntPtr type, IntPtr name, IntPtr parameter);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr LoadLibraryEx(string fileName, IntPtr file, uint flags);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool FreeLibrary(IntPtr module);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool EnumResourceNames(
        IntPtr module, IntPtr type, EnumResourceNameProc callback, IntPtr parameter);
    [Test]
    public void AppAssembly_UsesWorkbenchIdentity()
    {
        Assert.Multiple(() =>
        {
            Assert.That(typeof(App).Assembly.GetName().Name, Is.EqualTo("DBCWorkbench"));
            Assert.That(typeof(App).Namespace, Is.EqualTo("DbcWorkbench.App"));
        });
    }

    [Test]
    public void MainWindow_UsesWorkbenchTitleAndIcon()
    {
        var window = new MainWindow(() => true);
        try
        {
            Assert.Multiple(() =>
            {
                Assert.That(window.Title, Is.EqualTo("DBC Workbench"));
                Assert.That(window.Icon, Is.Not.Null);
            });
        }
        finally
        {
            window.Close();
        }
    }

    [Test]
    public void AppExecutable_ContainsWindowsIconResources()
    {
        string executable = Path.ChangeExtension(typeof(App).Assembly.Location, ".exe");
        Assert.Multiple(() =>
        {
            Assert.That(CountResources(executable, 3), Is.EqualTo(7), "RT_ICON resources");
            Assert.That(CountResources(executable, 14), Is.EqualTo(1), "RT_GROUP_ICON resources");
        });
    }

    private static int CountResources(string executable, int type)
    {
        const uint loadLibraryAsDataFile = 0x00000002;
        IntPtr module = LoadLibraryEx(executable, IntPtr.Zero, loadLibraryAsDataFile);
        if (module == IntPtr.Zero)
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());

        try
        {
            int count = 0;
            EnumResourceNameProc callback = (_, _, _, _) =>
            {
                count++;
                return true;
            };
            bool success = EnumResourceNames(module, (IntPtr)type, callback, IntPtr.Zero);
            if (!success)
                throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            return count;
        }
        finally
        {
            FreeLibrary(module);
        }
    }
}
