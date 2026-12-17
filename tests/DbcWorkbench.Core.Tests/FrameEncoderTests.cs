using System.Diagnostics;
using System.Globalization;
using DbcWorkbench.Core.CodeGen;
using DbcWorkbench.Core.Decode;
using EasyDbc.Models;

namespace DbcWorkbench.Core.Test
{
    public sealed class FrameEncoderTests
    {
        [Test]
        public void EncodeAndDecode_RoundTripsMixedTypesMotorolaCanFdAndMux()
        {
            var msg = new Message
            {
                ID = 0x321,
                Name = "MixedCanFd",
                DLC = 16,
                Transmitter = "VCU",
            };
            msg.Signals.Add(new Signal
            {
                Name = "MuxSel",
                StartBit = 0,
                Length = 4,
                ByteOrder = 1,
                ValueType = DbcValueType.Unsigned,
                Factor = 1,
                Maximum = 15,
                Multiplexing = "M",
            });
            msg.Signals.Add(new Signal
            {
                Name = "SignedMoto",
                StartBit = 15,
                Length = 16,
                ByteOrder = 0,
                ValueType = DbcValueType.Signed,
                Factor = 0.1,
                Offset = 0,
                Minimum = -3200,
                Maximum = 3200,
                Multiplexing = "m0",
            });
            msg.Signals.Add(new Signal
            {
                Name = "Branch1Flag",
                StartBit = 8,
                Length = 8,
                ByteOrder = 1,
                ValueType = DbcValueType.Unsigned,
                Factor = 1,
                Maximum = 255,
                Multiplexing = "m1",
            });
            msg.Signals.Add(new Signal
            {
                Name = "FloatVal",
                StartBit = 32,
                Length = 32,
                ByteOrder = 1,
                ValueType = DbcValueType.IEEEFloat,
                Factor = 1,
                Minimum = -100,
                Maximum = 100,
            });
            msg.Signals.Add(new Signal
            {
                Name = "ScaledHigh",
                StartBit = 64,
                Length = 12,
                ByteOrder = 1,
                ValueType = DbcValueType.Unsigned,
                Factor = 0.5,
                Offset = -40,
                Minimum = -40,
                Maximum = 2000,
            });

            var dbc = new Dbc(
                new[] { new Node { Name = "VCU" } },
                new[] { msg },
                Array.Empty<EnvironmentVariable>(),
                Array.Empty<CustomProperty>());

            EncodedFrame encoded = FrameEncoder.Encode(dbc, 0x321, false, new Dictionary<string, double>
            {
                ["MuxSel"] = 0,
                ["SignedMoto"] = -125.4,
                ["Branch1Flag"] = 99, // inactive in m0
                ["FloatVal"] = 3.25,
                ["ScaledHigh"] = 120.5,
            });
            DecodedFrame decoded = FrameDecoder.Decode(dbc, 0x321, false, encoded.HexString);

            Assert.Multiple(() =>
            {
                Assert.That(encoded.Data.Length, Is.EqualTo(16));
                Assert.That(decoded.Signals.Any(s => s.Name == "Branch1Flag"), Is.False);
                Assert.That(decoded.Signals.Single(s => s.Name == "SignedMoto").PhysicalValue, Is.EqualTo(-125.4).Within(0.05));
                Assert.That(decoded.Signals.Single(s => s.Name == "FloatVal").PhysicalValue, Is.EqualTo(3.25).Within(1e-5));
                Assert.That(decoded.Signals.Single(s => s.Name == "ScaledHigh").PhysicalValue, Is.EqualTo(120.5).Within(0.1));
            });
        }

        [Test]
        public void Encode_ClampingProducesWarning()
        {
            var msg = new Message { ID = 0x100, Name = "ClampMsg", DLC = 8, Transmitter = "ECU" };
            msg.Signals.Add(new Signal
            {
                Name = "ByteSig",
                StartBit = 0,
                Length = 8,
                ByteOrder = 1,
                ValueType = DbcValueType.Unsigned,
                Factor = 1,
                Minimum = 0,
                Maximum = 200,
            });

            EncodedFrame encoded = FrameEncoder.Encode(msg, new Dictionary<string, double>
            {
                ["ByteSig"] = 500,
            });

            Assert.Multiple(() =>
            {
                Assert.That(encoded.Signals.Single().WasClamped, Is.True);
                Assert.That(encoded.Signals.Single().RawUnsigned, Is.EqualTo(255UL));
                Assert.That(encoded.Warnings, Is.Not.Empty);
            });
        }

        [Test]
        public void FrameEncoder_MatchesCGeneratorCompiledWithGccByteForByte()
        {
            string? gcc = ResolveGccPath();
            if (gcc == null)
                Assert.Ignore("GCC not found on this machine; skipping C cross-verification.");

            var msg = new Message { ID = 0x120, Name = "CrossCheck", DLC = 8, Transmitter = "ECU" };
            msg.Signals.Add(new Signal
            {
                Name = "Speed",
                StartBit = 0,
                Length = 16,
                ByteOrder = 1,
                ValueType = DbcValueType.Unsigned,
                Factor = 0.01,
                Offset = 0,
                Minimum = 0,
                Maximum = 655.35,
            });
            msg.Signals.Add(new Signal
            {
                Name = "Torque",
                StartBit = 23,
                Length = 16,
                ByteOrder = 0,
                ValueType = DbcValueType.Signed,
                Factor = 0.1,
                Offset = 0,
                Minimum = -3200,
                Maximum = 3200,
            });
            var dbc = new Dbc(
                new[] { new Node { Name = "ECU" } },
                new[] { msg },
                Array.Empty<EnvironmentVariable>(),
                Array.Empty<CustomProperty>());

            EncodedFrame csEncoded = FrameEncoder.Encode(dbc, 0x120, false, new Dictionary<string, double>
            {
                ["Speed"] = 100.25,
                ["Torque"] = -45.6,
            });

            string tempDir = Path.Combine(Path.GetTempPath(), $"dbc-c-cross-{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempDir);
            try
            {
                string headerPath = Path.Combine(tempDir, "cross.h");
                string cSourcePath = Path.Combine(tempDir, "main.c");
                string exePath = Path.Combine(tempDir, OperatingSystem.IsWindows() ? "cross.exe" : "cross");

                File.WriteAllText(headerPath, CGenerator.Generate(dbc, "cross", includePhysical: true));
                File.WriteAllText(cSourcePath, """
                    #include <stdio.h>
                    #include "cross.h"
                    int main(void) {
                        uint8_t buf[8] = {0};
                        CrossCheck_t m = {0};
                        m.Speed = CrossCheck_Speed_encode(100.25);
                        m.Torque = CrossCheck_Torque_encode(-45.6);
                        CrossCheck_pack(buf, &m);
                        for (int i = 0; i < 8; i++) {
                            printf("%02X%s", buf[i], i == 7 ? "" : " ");
                        }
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
                string gccErr = compile.StandardError.ReadToEnd();
                compile.WaitForExit();
                Assert.That(compile.ExitCode, Is.EqualTo(0), gccErr);

                using var run = Process.Start(new ProcessStartInfo
                {
                    FileName = exePath,
                    RedirectStandardOutput = true,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                })!;
                string cHex = run.StandardOutput.ReadToEnd().Trim();
                run.WaitForExit();
                Assert.That(run.ExitCode, Is.EqualTo(0));
                Assert.That(cHex, Is.EqualTo(csEncoded.HexString));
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
    }
}
