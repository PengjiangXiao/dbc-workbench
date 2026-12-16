using DbcWorkbench.Core.Checks;
using DbcWorkbench.Core.Decode;
using DbcWorkbench.Core.Maintenance;
using EasyDbc.Models;

namespace DbcWorkbench.Core.Test
{
    public sealed class GoldenSamplesTests
    {
        private static string SamplesDirectory
        {
            get
            {
                DirectoryInfo? dir = new(TestContext.CurrentContext.TestDirectory);
                while (dir != null)
                {
                    string candidate = Path.Combine(dir.FullName, "samples");
                    if (Directory.Exists(candidate))
                        return candidate;
                    dir = dir.Parent;
                }
                throw new DirectoryNotFoundException("Cannot locate samples directory.");
            }
        }

        [TestCase("ev_powertrain_classic.dbc", 0, 0)]
        [TestCase("adas_canfd_64b.dbc", 0, 0)]
        [TestCase("j1939_heavy_truck.dbc", 0, 0)]
        [TestCase("ev_powertrain_v2.dbc", 0, 0)]
        public void CleanGoldenSamples_ParseAndPassDrcWithoutErrorsOrWarnings(
            string fileName,
            int expectedErrors,
            int expectedWarnings)
        {
            Dbc dbc = LoadSample(fileName);
            CheckReport report = DbcChecker.Check(dbc);
            string markdown = CheckReporter.RenderMarkdown(report, fileName);

            Assert.Multiple(() =>
            {
                Assert.That(report.ErrorCount, Is.EqualTo(expectedErrors), markdown);
                Assert.That(report.WarningCount, Is.EqualTo(expectedWarnings), markdown);
            });
        }

        [Test]
        public void BrokenPlaygroundSample_ProducesExpectedDrcErrors()
        {
            Dbc dbc = LoadSample("broken_drc_playground.dbc");
            CheckReport report = DbcChecker.Check(dbc);

            Assert.Multiple(() =>
            {
                Assert.That(report.ErrorCount, Is.GreaterThanOrEqualTo(2));
                Assert.That(report.Issues.Any(i => i.Category == "位重叠"), Is.True);
                Assert.That(report.Issues.Any(i => i.Category == "越界"), Is.True);
                Assert.That(report.Issues.Any(i => i.Category == "悬空节点"), Is.True);
            });
        }

        [Test]
        public void EvPowertrainV1ToV2_ProducesExpectedDiffAndBreakingChange()
        {
            Dbc v1 = LoadSample("ev_powertrain_classic.dbc");
            Dbc v2 = LoadSample("ev_powertrain_v2.dbc");

            var diff = DbcComparer.Compare(v1, v2);

            Assert.Multiple(() =>
            {
                Assert.That(diff.Summary.MessagesAdded, Is.GreaterThanOrEqualTo(1));
                Assert.That(diff.Summary.BreakingChanges, Is.GreaterThanOrEqualTo(1));
                Assert.That(diff.MessageDiffs.Any(m => m.Name == "TBOX_RemoteCtrl" && m.Kind == ChangeKind.Added), Is.True);
            });
        }

        [Test]
        public void GoldenSamples_SupportEncodeDecodeRoundTrip()
        {
            Dbc ev = LoadSample("ev_powertrain_classic.dbc");
            EncodedFrame encoded = FrameEncoder.Encode(ev, 0x100, isExtended: false, new Dictionary<string, double>
            {
                ["VehicleSpeed"] = 123.45,
                ["GearPosition"] = 3,
                ["ReadyFlag"] = 1,
                ["FaultLevel"] = 0,
                ["AccelPedal"] = 40.0,
                ["BrakePedal"] = 0.0,
            });
            DecodedFrame decoded = FrameDecoder.Decode(ev, 0x100, isExtended: false, encoded.HexString);

            Assert.Multiple(() =>
            {
                Assert.That(decoded.Signals.Single(s => s.Name == "VehicleSpeed").PhysicalValue, Is.EqualTo(123.45).Within(0.01));
                Assert.That(decoded.Signals.Single(s => s.Name == "GearPosition").ValueDescription, Is.EqualTo("D"));
                Assert.That(decoded.Signals.Single(s => s.Name == "ReadyFlag").ValueDescription, Is.EqualTo("Ready"));
            });
        }

        private static Dbc LoadSample(string fileName)
        {
            string path = Path.Combine(SamplesDirectory, fileName);
            return StrictDbcParser.ParsePath(path);
        }
    }
}
