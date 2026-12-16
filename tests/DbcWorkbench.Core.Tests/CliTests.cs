using System.Diagnostics;
using System.Reflection;

namespace DbcWorkbench.Core.Test
{
    public class CliTests
    {
        private static readonly string Dotnet = ResolveDotnetHost();

        private static string ResolveDotnetHost()
        {
            foreach (string envVar in new[] { "DOTNET_HOST_PATH", "DBC_WORKBENCH_DOTNET" })
            {
                string? candidate = Environment.GetEnvironmentVariable(envVar);
                if (!string.IsNullOrWhiteSpace(candidate) && File.Exists(candidate))
                    return candidate;
            }

            string? dotnetRoot = Environment.GetEnvironmentVariable("DOTNET_ROOT");
            if (!string.IsNullOrWhiteSpace(dotnetRoot))
            {
                string candidate = Path.Combine(dotnetRoot, OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet");
                if (File.Exists(candidate))
                    return candidate;
            }

            string? processPath = Environment.ProcessPath;
            if (!string.IsNullOrWhiteSpace(processPath))
            {
                string fileName = Path.GetFileName(processPath);
                if (string.Equals(fileName, "dotnet.exe", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(fileName, "dotnet", StringComparison.OrdinalIgnoreCase))
                {
                    return processPath;
                }
            }

            return "dotnet";
        }
        private static readonly string RepositoryRoot = FindRepositoryRoot();
        private static readonly string BuildConfiguration = GetBuildConfiguration();
        private static readonly string CliProject = Path.Combine(
            RepositoryRoot, "src", "DbcWorkbench.Cli", "DbcWorkbench.Cli.csproj");

        [Test]
        public void Help_UsesWorkbenchProductAndCommandNames()
        {
            var result = RunCli("--help");

            Assert.Multiple(() =>
            {
                Assert.That(result.ExitCode, Is.EqualTo(0));
                Assert.That(result.Stdout, Does.Contain("DBC Workbench"));
                Assert.That(result.Stdout, Does.Contain("dbc-workbench"));
                Assert.That(result.Stdout, Does.Not.Contain("easydbc"));
            });
        }

        [Test]
        public void Check_MalformedDbc_ReturnsControlledParseFailure()
        {
            string dir = CreateTempDirectory();
            try
            {
                string dbc = Path.Combine(dir, "broken.dbc");
                File.WriteAllText(dbc, "VERSION \"\"\nBU_: ECU\nBO_ not-a-message\n");

                var result = RunCli($"check \"{dbc}\"");

                Assert.That(result.ExitCode, Is.EqualTo(1));
                Assert.That(result.Stderr, Does.Contain("DBC 解析失败"));
                Assert.That(result.Stderr, Does.Contain("第 3 行"));
                Assert.That(result.Stderr, Does.Not.Contain("syntax error").IgnoreCase);
                Assert.That(result.Stderr, Does.Not.Contain("at line").IgnoreCase);
                Assert.That(result.Stderr, Does.Not.Contain("Unhandled exception"));
            }
            finally
            {
                Directory.Delete(dir, recursive: true);
            }
        }

        [Test]
        public void Check_UnwritableReportPath_ReturnsControlledRuntimeFailure()
        {
            string dir = CreateTempDirectory();
            try
            {
                string dbc = Path.Combine(dir, "valid.dbc");
                File.WriteAllText(dbc, "VERSION \"\"\nBU_: ECU\nBO_ 1 M: 1 ECU\n SG_ S : 0|8@1+ (1,0) [0|255] \"\" ECU\n");

                var result = RunCli($"check \"{dbc}\" --md \"{dir}\"");

                Assert.That(result.ExitCode, Is.EqualTo(1));
                Assert.That(result.Stderr, Does.Contain("错误：运行失败"));
                Assert.That(result.Stderr, Does.Not.Contain("Unhandled exception"));
            }
            finally
            {
                Directory.Delete(dir, recursive: true);
            }
        }

        [Test]
        public void GenC_OutOfBoundsSignal_ReturnsControlledFailureWithoutHeader()
        {
            string dir = CreateTempDirectory();
            try
            {
                string dbc = Path.Combine(dir, "invalid.dbc");
                File.WriteAllText(dbc, "VERSION \"\"\nBU_: ECU\nBO_ 1 M: 1 ECU\n SG_ Wide : 0|16@1+ (1,0) [0|65535] \"\" ECU\n");

                var result = RunCli($"gen-c \"{dbc}\" --out \"{dir}\"");

                Assert.That(result.ExitCode, Is.EqualTo(1));
                Assert.That(result.Stderr, Does.Contain("Wide").And.Contain("DLC"));
                Assert.That(File.Exists(Path.Combine(dir, "invalid.h")), Is.False);
            }
            finally
            {
                Directory.Delete(dir, recursive: true);
            }
        }

        [Test]
        public void GenC_OverlappingSignals_ReturnsControlledFailureWithoutHeader()
        {
            string dir = CreateTempDirectory();
            try
            {
                string dbc = Path.Combine(dir, "overlap.dbc");
                File.WriteAllText(dbc,
                    "VERSION \"\"\nBU_: ECU\nBO_ 1 M: 2 ECU\n"
                    + " SG_ First : 0|8@1+ (1,0) [0|255] \"\" ECU\n"
                    + " SG_ Second : 4|8@1+ (1,0) [0|255] \"\" ECU\n");

                var result = RunCli($"gen-c \"{dbc}\" --out \"{dir}\"");

                Assert.That(result.ExitCode, Is.EqualTo(1));
                Assert.That(result.Stderr, Does.Contain("位重叠").And.Contain("First").And.Contain("Second"));
                Assert.That(File.Exists(Path.Combine(dir, "overlap.h")), Is.False);
            }
            finally
            {
                Directory.Delete(dir, recursive: true);
            }
        }

        private static (int ExitCode, string Stdout, string Stderr) RunCli(string arguments)
        {
            using var process = Process.Start(new ProcessStartInfo
            {
                FileName = Dotnet,
                Arguments = $"run --no-build --configuration {BuildConfiguration} --project \"{CliProject}\" -- {arguments}",
                WorkingDirectory = Path.GetDirectoryName(CliProject)!,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = System.Text.Encoding.UTF8,
                StandardErrorEncoding = System.Text.Encoding.UTF8,
                UseShellExecute = false,
                CreateNoWindow = true,
            })!;
            string stdout = process.StandardOutput.ReadToEnd();
            string stderr = process.StandardError.ReadToEnd();
            process.WaitForExit();
            return (process.ExitCode, stdout, stderr);
        }

        private static string CreateTempDirectory()
        {
            string path = Path.Combine(Path.GetTempPath(), $"dbc_workbench_cli_{Guid.NewGuid():N}");
            Directory.CreateDirectory(path);
            return path;
        }

        private static string FindRepositoryRoot()
        {
            DirectoryInfo? directory = new(TestContext.CurrentContext.TestDirectory);
            while (directory != null && !File.Exists(Path.Combine(directory.FullName, "DBCWorkbench.sln")))
                directory = directory.Parent;
            return directory?.FullName
                ?? throw new DirectoryNotFoundException("Cannot locate DBCWorkbench.sln from the test output directory.");
        }

        private static string GetBuildConfiguration() => typeof(CliTests).Assembly
            .GetCustomAttributes<System.Reflection.AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "BuildConfiguration").Value!;
    }
}
