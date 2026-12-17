using System.Diagnostics;
using DbcWorkbench.Core.CodeGen;
using EasyDbc.Models;
using static DbcWorkbench.Core.Test.DbcTestData;

namespace DbcWorkbench.Core.Test
{
    public class CGeneratorTests
    {
        [Test]
        public void Generate_ContainsKeyParts()
        {
            var dbc = MakeDbc(new[] { Node("ECU") }, new[]
            {
                Msg(0x123, "Eng_Data", dlc: 8, signals: new[] { Sig("Rpm", startBit: 0, length: 16, factor: 0.25) }),
            });
            var c = CGenerator.Generate(dbc, "t.dbc");

            Assert.That(c, Does.Contain("#define DBC_WORKBENCH_T_"));
            Assert.That(c, Does.Contain("dbc_workbench_"));
            Assert.That(c, Does.Contain("#include <stdint.h>"));
            Assert.That(c, Does.Contain("#define ENG_DATA_ID  0x123u"));
            Assert.That(c, Does.Contain("#define ENG_DATA_DLC 8"));
            Assert.That(c, Does.Contain("Eng_Data_t"));
            Assert.That(c, Does.Contain("void Eng_Data_unpack"));
            Assert.That(c, Does.Contain("void Eng_Data_pack"));
            Assert.That(c, Does.Contain("Eng_Data_Rpm_decode"));
            Assert.That(c, Does.Contain("0.25"), "含 factor");
        }

        [Test]
        public void Generate_EmitsFrameFormatForStandardAndExtendedMessages()
        {
            var dbc = MakeDbc(new[] { Node("ECU") }, new[]
            {
                Msg(0x123, "Standard", dlc: 1, isExtId: false, signals: new[] { Sig("S") }),
                Msg(0x123, "Extended", dlc: 1, isExtId: true, signals: new[] { Sig("S") }),
            });

            string header = CGenerator.Generate(dbc, "frames.dbc");

            Assert.Multiple(() =>
            {
                Assert.That(header, Does.Contain("#define STANDARD_IS_EXTENDED 0"));
                Assert.That(header, Does.Contain("#define EXTENDED_IS_EXTENDED 1"));
            });
            CompileAndRun(header, """
                int main(void) {
                    return (STANDARD_ID == EXTENDED_ID
                        && STANDARD_IS_EXTENDED == 0
                        && EXTENDED_IS_EXTENDED == 1) ? 0 : 1;
                }
                """);
        }

        [Test]
        public void Generate_SkipsSignalContainer()
        {
            var dbc = MakeDbc(new[] { Node("ECU") }, new[]
            {
                Msg(0xC0000000, "VECTOR__INDEPENDENT_SIG_MSG", dlc: 0, signals: new[] { Sig("X") }),
            });
            Assert.That(CGenerator.Generate(dbc, "t.dbc"), Does.Not.Contain("VECTOR__INDEPENDENT"));
        }

        [Test]
        public void Generate_SanitizesIllegalIdentifiers()
        {
            var dbc = MakeDbc(new[] { Node("ECU") }, new[]
            {
                Msg(1, "Msg-A", dlc: 8, signals: new[] { Sig("Sig.1") }),
            });
            var c = CGenerator.Generate(dbc, "t.dbc");
            Assert.That(c, Does.Contain("Msg_A_t"));   // 'Msg-A' → 'Msg_A'
            Assert.That(c, Does.Contain("Sig_1"));      // 'Sig.1' → 'Sig_1'
        }

        [Test]
        public void Generate_NoPhys_OmitsDecode()
        {
            var dbc = MakeDbc(new[] { Node("ECU") }, new[]
            {
                Msg(1, "M", dlc: 8, signals: new[] { Sig("S") }),
            });
            var c = CGenerator.Generate(dbc, "t.dbc", includePhysical: false);
            Assert.That(c, Does.Not.Contain("_decode"));
            Assert.That(c, Does.Contain("void M_pack"));
        }

        [Test]
        public void Generate_IeeeFloat_RoundTripsThroughGeneratedCode()
        {
            var value = Sig("Value", startBit: 0, length: 32);
            value.ValueType = DbcValueType.IEEEFloat;
            var dbc = MakeDbc(new[] { Node("ECU") }, new[] { Msg(1, "FloatMsg", dlc: 4, signals: new[] { value }) });
            var header = CGenerator.Generate(dbc, "float.dbc");

            CompileAndRun(header, """
                int main(void) {
                    uint8_t data[4];
                    FloatMsg_t input = {0};
                    FloatMsg_t output = {0};
                    input.Value = FloatMsg_Value_encode(3.025);
                    FloatMsg_pack(data, &input);
                    FloatMsg_unpack(&output, data);
                    double decoded = FloatMsg_Value_decode(output.Value);
                    return (decoded > 3.024999 && decoded < 3.025001) ? 0 : 1;
                }
                """);
        }

        [Test]
        public void Generate_MultiplexedPack_WritesOnlySelectedBranch()
        {
            var selector = Sig("Mux", startBit: 0, length: 8);
            selector.ValueType = DbcValueType.Unsigned;
            selector.Multiplexing = "M";
            var branch0 = Sig("Branch0", startBit: 8, length: 8);
            branch0.ValueType = DbcValueType.Unsigned;
            branch0.Multiplexing = "m0";
            var branch1 = Sig("Branch1", startBit: 8, length: 8);
            branch1.ValueType = DbcValueType.Unsigned;
            branch1.Multiplexing = "m1";
            var dbc = MakeDbc(new[] { Node("ECU") }, new[]
            {
                Msg(1, "MuxMsg", dlc: 2, signals: new[] { selector, branch0, branch1 }),
            });
            var header = CGenerator.Generate(dbc, "mux.dbc");

            CompileAndRun(header, """
                int main(void) {
                    uint8_t data[2];
                    MuxMsg_t input = {0};
                    input.Mux = 0;
                    input.Branch0 = 0x12;
                    input.Branch1 = 0x80;
                    MuxMsg_pack(data, &input);
                    if (data[1] != 0x12) return 1;
                    input.Mux = 1;
                    MuxMsg_pack(data, &input);
                    return data[1] == 0x80 ? 0 : 2;
                }
                """);
        }

        [Test]
        public void Generate_KeywordsAndSanitizedCollisions_CompileCleanly()
        {
            var first = Msg(1, "for", dlc: 8, signals: new[]
            {
                Sig("case", startBit: 0),
                Sig("Sig-A", startBit: 8),
                Sig("Sig_A", startBit: 16),
            });
            var second = Msg(2, "For", dlc: 1, signals: new[] { Sig("value") });
            var dbc = MakeDbc(new[] { Node("ECU") }, new[] { first, second });

            CompileAndRun(CGenerator.Generate(dbc, "keywords.dbc"), "int main(void) { return 0; }");
        }

        [Test]
        public void Generate_UsesFileSpecificIncludeGuard()
        {
            var dbc = MakeDbc(new[] { Node("ECU") }, new[] { Msg(1, "M") });
            string first = CGenerator.Generate(dbc, "first.dbc").Split('\n').Single(line => line.StartsWith("#define DBC_WORKBENCH_"));
            string second = CGenerator.Generate(dbc, "second.dbc").Split('\n').Single(line => line.StartsWith("#define DBC_WORKBENCH_"));

            Assert.That(first, Is.Not.EqualTo(second));
        }

        [Test]
        public void Generate_RejectsNestedMultiplexorInsteadOfWritingAllBranches()
        {
            var nested = Sig("NestedMux");
            nested.Multiplexing = "m0M";
            var dbc = MakeDbc(new[] { Node("ECU") }, new[] { Msg(1, "M", signals: new[] { nested }) });

            Assert.That(() => CGenerator.Generate(dbc, "nested.dbc"),
                Throws.TypeOf<NotSupportedException>().With.Message.Contains("NestedMux"));
        }

        [Test]
        public void Generate_RejectsNegativeMultiplexRange()
        {
            var selector = Sig("Mux", startBit: 0, length: 4);
            selector.Multiplexing = "M";
            var branch = Sig("Branch", startBit: 8, length: 8);
            branch.Multiplexing = "m0";
            branch.MultiplexRanges.Add(new SignalMultiplexRange(
                "Mux", new[] { new MultiplexRange(-1, 0) }));
            var dbc = MakeDbc(new[] { Node("ECU") }, new[]
            {
                Msg(0x124, "InvalidMux", dlc: 2, signals: new[] { selector, branch }),
            });

            Assert.That(() => CGenerator.Generate(dbc, "invalid.dbc"),
                Throws.TypeOf<NotSupportedException>().With.Message.Contains("非负"));
        }

        [Test]
        public void Generate_RejectsRangedSignalWithoutMultiplexedMarker()
        {
            var selector = Sig("Mux", startBit: 0, length: 4);
            selector.Multiplexing = "M";
            var unmarked = Sig("Unmarked", startBit: 8, length: 8);
            unmarked.MultiplexRanges.Add(new SignalMultiplexRange(
                "Mux", new[] { new MultiplexRange(0, 0) }));
            var dbc = MakeDbc(new[] { Node("ECU") }, new[]
            {
                Msg(0x125, "InvalidMux", dlc: 2, signals: new[] { selector, unmarked }),
            });

            Assert.That(() => CGenerator.Generate(dbc, "invalid.dbc"),
                Throws.TypeOf<NotSupportedException>().With.Message.Contains("必须使用 m"));
        }

        [Test]
        public void Generate_RejectsOutOfBoundsSignalInsteadOfTruncatingIt()
        {
            var dbc = MakeDbc(new[] { Node("ECU") }, new[]
            {
                Msg(1, "M", dlc: 1, signals: new[] { Sig("Wide", startBit: 0, length: 16) }),
            });

            Assert.That(() => CGenerator.Generate(dbc, "invalid.dbc"),
                Throws.TypeOf<NotSupportedException>().With.Message.Contains("Wide").And.Message.Contains("DLC"));
        }

        [Test]
        public void Generate_RejectsSignalsThatCanOverlapWhileActive()
        {
            var dbc = MakeDbc(new[] { Node("ECU") }, new[]
            {
                Msg(1, "M", dlc: 2, signals: new[]
                {
                    Sig("First", startBit: 0, length: 8),
                    Sig("Second", startBit: 4, length: 8),
                }),
            });

            Assert.That(() => CGenerator.Generate(dbc, "overlap.dbc"),
                Throws.TypeOf<NotSupportedException>()
                    .With.Message.Contains("位重叠").And.Message.Contains("First").And.Message.Contains("Second"));
        }

        [Test]
        public void Generate_AllowsMutuallyExclusiveMuxBranchesToShareBits()
        {
            var selector = Sig("Mux", startBit: 0, length: 4);
            selector.Multiplexing = "M";
            var first = Sig("First", startBit: 8, length: 8);
            first.Multiplexing = "m0";
            var second = Sig("Second", startBit: 8, length: 8);
            second.Multiplexing = "m1";
            var dbc = MakeDbc(new[] { Node("ECU") }, new[]
            {
                Msg(1, "M", dlc: 2, signals: new[] { selector, first, second }),
            });

            Assert.That(() => CGenerator.Generate(dbc, "mux-overlap.dbc"), Throws.Nothing);
        }

        [Test]
        public void Generate_MultiplexedUnpack_ClearsInactiveBranchFromPreviousFrame()
        {
            var selector = Sig("Mux", startBit: 0, length: 8);
            selector.ValueType = DbcValueType.Unsigned;
            selector.Multiplexing = "M";
            var branch0 = Sig("Branch0", startBit: 8, length: 8);
            branch0.ValueType = DbcValueType.Unsigned;
            branch0.Multiplexing = "m0";
            var branch1 = Sig("Branch1", startBit: 8, length: 8);
            branch1.ValueType = DbcValueType.Unsigned;
            branch1.Multiplexing = "m1";
            var dbc = MakeDbc(new[] { Node("ECU") }, new[]
            {
                Msg(1, "MuxMsg", dlc: 2, signals: new[] { selector, branch0, branch1 }),
            });

            CompileAndRun(CGenerator.Generate(dbc, "mux.dbc"), """
                int main(void) {
                    uint8_t data[2];
                    MuxMsg_t input = {0};
                    MuxMsg_t output = {0};
                    input.Mux = 0; input.Branch0 = 0x12; input.Branch1 = 0x80;
                    MuxMsg_pack(data, &input);
                    MuxMsg_unpack(&output, data);
                    if (output.Branch0 != 0x12 || output.Branch1 != 0) return 1;
                    input.Mux = 1; input.Branch1 = 0x34;
                    MuxMsg_pack(data, &input);
                    MuxMsg_unpack(&output, data);
                    return (output.Branch0 == 0 && output.Branch1 == 0x34) ? 0 : 2;
                }
                """);
        }

        [Test]
        public void Generate_IntegerEncode_MatchesPackerRoundingAndSaturation()
        {
            var value = Sig("Value", startBit: 0, length: 8);
            value.ValueType = DbcValueType.Unsigned;
            var dbc = MakeDbc(new[] { Node("ECU") }, new[] { Msg(1, "M", dlc: 1, signals: new[] { value }) });

            CompileAndRun(CGenerator.Generate(dbc, "round.dbc"), """
                int main(void) {
                    if (M_Value_encode(1.6) != 2) return 1;
                    if (M_Value_encode(2.5) != 2) return 2;
                    if (M_Value_encode(-1.0) != 0) return 3;
                    if (M_Value_encode(300.0) != 255) return 4;
                    return 0;
                }
                """);
        }

        [Test]
        public void Generate_IntegerEncode_SaturatesToActualSignalBitWidth()
        {
            var unsigned = Sig("Unsigned12", startBit: 0, length: 12);
            unsigned.ValueType = DbcValueType.Unsigned;
            var signed = Sig("Signed12", startBit: 12, length: 12);
            signed.ValueType = DbcValueType.Signed;
            var dbc = MakeDbc(new[] { Node("ECU") }, new[]
            {
                Msg(1, "M", dlc: 3, signals: new[] { unsigned, signed }),
            });

            string header = CGenerator.Generate(dbc, "bit-width.dbc");
            Assert.That(header, Does.Contain("if (isnan(raw))"), "NaN 必须在浮点转整数前显式处理");
            CompileAndRun(header, """
                int main(void) {
                    if (M_Unsigned12_encode(5000.0) != 4095) return 1;
                    if (M_Unsigned12_encode(-1.0) != 0) return 2;
                    if (M_Signed12_encode(3000.0) != 2047) return 3;
                    if (M_Signed12_encode(-3000.0) != -2048) return 4;
                    if (M_Unsigned12_encode(NAN) != 0) return 5;
                    if (M_Unsigned12_encode(INFINITY) != 4095) return 6;
                    if (M_Signed12_encode(-INFINITY) != -2048) return 7;

                    uint8_t data[3];
                    M_t input = {0};
                    M_t output = {0};
                    input.Unsigned12 = M_Unsigned12_encode(5000.0);
                    input.Signed12 = M_Signed12_encode(3000.0);
                    M_pack(data, &input);
                    M_unpack(&output, data);
                    return (output.Unsigned12 == 4095 && output.Signed12 == 2047) ? 0 : 8;
                }
                """);
        }

        [Test]
        public void Generate_WithPhysicalConversion_RejectsZeroFactor()
        {
            var dbc = MakeDbc(new[] { Node("ECU") }, new[]
            {
                Msg(1, "M", dlc: 1, signals: new[] { Sig("S", factor: 0) }),
            });

            Assert.That(() => CGenerator.Generate(dbc, "factor.dbc", includePhysical: true),
                Throws.TypeOf<NotSupportedException>().With.Message.Contains("Factor"));
            Assert.That(() => CGenerator.Generate(dbc, "factor.dbc", includePhysical: false), Throws.Nothing);
        }

        [Test]
        public void Generate_IncludeGuardRemainsUniqueAfterFilenameSanitization()
        {
            var dbc = MakeDbc(new[] { Node("ECU") }, new[] { Msg(1, "M") });
            string first = CGenerator.Generate(dbc, "A-B.dbc").Split('\n').Single(line => line.StartsWith("#define DBC_WORKBENCH_"));
            string second = CGenerator.Generate(dbc, "A_B.dbc").Split('\n').Single(line => line.StartsWith("#define DBC_WORKBENCH_"));

            Assert.That(first, Is.Not.EqualTo(second));
        }

        private static void CompileAndRun(string header, string main)
        {
            string gcc = FindGcc();
            var dir = Path.Combine(Path.GetTempPath(), $"dbc_workbench_cgen_{Guid.NewGuid():N}");
            Directory.CreateDirectory(dir);
            try
            {
                File.WriteAllText(Path.Combine(dir, "generated.h"), header, new System.Text.UTF8Encoding(false));
                File.WriteAllText(Path.Combine(dir, "main.c"), "#include \"generated.h\"\n" + main,
                    new System.Text.UTF8Encoding(false));
                string outputName = OperatingSystem.IsWindows() ? "generated.exe" : "generated";
                string mathLibFlag = OperatingSystem.IsWindows() ? string.Empty : " -lm";
                Run(gcc, $"-std=c11 -Wall -Wextra -Werror main.c -o {outputName}{mathLibFlag}", dir);
                Run(Path.Combine(dir, outputName), "", dir);
            }
            finally
            {
                Directory.Delete(dir, recursive: true);
            }
        }

        private static void Run(string fileName, string arguments, string workingDirectory)
        {
            using var process = Process.Start(new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments,
                WorkingDirectory = workingDirectory,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            })!;
            var stdout = process.StandardOutput.ReadToEnd();
            var stderr = process.StandardError.ReadToEnd();
            process.WaitForExit();
            Assert.That(process.ExitCode, Is.EqualTo(0), $"{fileName} {arguments}\n{stdout}\n{stderr}");
        }

        private static string FindGcc()
        {
            string? configured = Environment.GetEnvironmentVariable("DBC_WORKBENCH_GCC");
            if (!string.IsNullOrWhiteSpace(configured) && File.Exists(configured)) return configured;

            if (OperatingSystem.IsWindows())
            {
                const string localDefault = @"D:\Application\msys64\ucrt64\bin\gcc.exe";
                if (File.Exists(localDefault)) return localDefault;
            }

            string executableName = OperatingSystem.IsWindows() ? "gcc.exe" : "gcc";
            string? path = Environment.GetEnvironmentVariable("PATH");
            foreach (string directory in (path ?? string.Empty).Split(Path.PathSeparator))
            {
                if (string.IsNullOrWhiteSpace(directory)) continue;
                string candidate = Path.Combine(directory.Trim(), executableName);
                if (File.Exists(candidate)) return candidate;
            }

            throw new AssertionException(
                "GCC not found. Set DBC_WORKBENCH_GCC or add gcc to PATH for C code-generation tests.");
        }
    }
}
