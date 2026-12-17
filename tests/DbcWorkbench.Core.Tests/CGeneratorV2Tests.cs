using System.Diagnostics;
using DbcWorkbench.Core.CodeGen;
using DbcWorkbench.Core.Maintenance;
using EasyDbc.Models;

namespace DbcWorkbench.Core.Test
{
    public sealed class CGeneratorV2Tests
    {
        [Test]
        public void Generate_WithNodePruningEnumsInitAndE2E_CompilesStrictlyAndRunsOnGcc()
        {
            string repoRoot = FindRepoRoot();
            Dbc ev = StrictDbcParser.ParsePath(Path.Combine(repoRoot, "samples", "ev_powertrain_classic.dbc"));

            string header = CGenerator.Generate(ev, "ev_powertrain_classic.dbc", new CGeneratorOptions
            {
                IncludePhysical = true,
                TargetNode = "MCU",
                IncludeValueTableEnums = true,
                IncludeInitHelpers = true,
                IncludeE2EHooks = true,
            });

            Assert.Multiple(() =>
            {
                Assert.That(header, Does.Contain("/* ===== VCU_Status"));
                Assert.That(header, Does.Contain("/* ===== VCU_TorqueCmd"));
                Assert.That(header, Does.Contain("/* ===== MCU_MotorState"));
                Assert.That(header, Does.Not.Contain("OBC_ChargerStatus"));
                Assert.That(header, Does.Not.Contain("IC_DisplayInfo"));
                Assert.That(header, Does.Contain("VCU_Status_unpack("));
                Assert.That(header, Does.Not.Contain("VCU_Status_pack("));
                Assert.That(header, Does.Contain("MCU_MotorState_pack("));
                Assert.That(header, Does.Contain("#define VCU_STATUS_GEARPOSITION_D 3u"));
                Assert.That(header, Does.Contain("MCU_MotorState_init("));
                Assert.That(header, Does.Contain("VCU_TorqueCmd_unpack_e2e("));
            });

            string? gcc = ResolveGccPath();
            if (gcc == null)
                Assert.Ignore("GCC not found; skipping strict C11 compilation.");

            string tempDir = Path.Combine(Path.GetTempPath(), $"dbc-cgen-v2-{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempDir);
            try
            {
                string headerPath = Path.Combine(tempDir, "mcu.h");
                string cSourcePath = Path.Combine(tempDir, "main.c");
                string exePath = Path.Combine(tempDir, OperatingSystem.IsWindows() ? "mcu.exe" : "mcu");
                File.WriteAllText(headerPath, header);
                File.WriteAllText(cSourcePath, """
                    #include <assert.h>
                    #include "mcu.h"

                    static uint8_t xor_crc(const uint8_t* data, size_t len, uint32_t can_id) {
                        (void)can_id;
                        uint8_t c = 0;
                        for (size_t i = 0; i + 1 < len; i++) c ^= data[i];
                        return c;
                    }

                    int main(void) {
                        MCU_MotorState_t tx;
                        MCU_MotorState_init(&tx);
                        assert(tx.InverterTemp == 40u);
                        assert(tx.MotorTemp == 40u);

                        uint8_t buf[8] = {0};
                        MCU_MotorState_pack(buf, &tx);

                        VCU_TorqueCmd_t cmd = {0};
                        cmd.DriveMode = VCU_TORQUECMD_DRIVEMODE_SPORT;
                        assert(cmd.DriveMode == 2u);
                        (void)xor_crc;
                        return 0;
                    }
                    """);

                using var compile = Process.Start(new ProcessStartInfo
                {
                    FileName = gcc,
                    Arguments = $"-std=c11 -Wall -Wextra -Werror \"{cSourcePath}\" -o \"{exePath}\"{(OperatingSystem.IsWindows() ? string.Empty : " -lm")}",
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                })!;
                string err = compile.StandardError.ReadToEnd();
                compile.WaitForExit();
                Assert.That(compile.ExitCode, Is.EqualTo(0), err);

                using var run = Process.Start(new ProcessStartInfo
                {
                    FileName = exePath,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                })!;
                run.WaitForExit();
                Assert.That(run.ExitCode, Is.EqualTo(0));
            }
            finally
            {
                if (Directory.Exists(tempDir))
                    Directory.Delete(tempDir, recursive: true);
            }
        }

        private static string? ResolveGccPath()
        {
            string? env = Environment.GetEnvironmentVariable("DBC_WORKBENCH_GCC");
            if (!string.IsNullOrWhiteSpace(env) && File.Exists(env)) return env;
            if (OperatingSystem.IsWindows())
            {
                const string defaultMsys = @"D:\Application\msys64\ucrt64\bin\gcc.exe";
                if (File.Exists(defaultMsys)) return defaultMsys;
            }

            string executableName = OperatingSystem.IsWindows() ? "gcc.exe" : "gcc";
            string? path = Environment.GetEnvironmentVariable("PATH");
            foreach (string directory in (path ?? string.Empty).Split(Path.PathSeparator))
            {
                if (string.IsNullOrWhiteSpace(directory)) continue;
                string candidate = Path.Combine(directory.Trim(), executableName);
                if (File.Exists(candidate)) return candidate;
            }

            return null;
        }

        private static string FindRepoRoot()
        {
            DirectoryInfo? dir = new(TestContext.CurrentContext.TestDirectory);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "DBCWorkbench.sln")))
                dir = dir.Parent;
            return dir?.FullName ?? throw new DirectoryNotFoundException("Cannot locate repo root.");
        }
    }
}
