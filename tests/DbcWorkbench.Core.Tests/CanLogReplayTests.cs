using DbcWorkbench.Core.Maintenance;
using DbcWorkbench.Core.Replay;
using EasyDbc.Models;

namespace DbcWorkbench.Core.Test
{
    public sealed class CanLogReplayTests
    {
        [TestCase("ev_drive_cycle.asc", "ASC")]
        [TestCase("ev_drive_cycle.csv", "CSV")]
        public void SampleDriveLogs_DecodeExpectedVehicleAndBatterySignals(string logFile, string expectedFormat)
        {
            string repoRoot = FindRepoRoot();
            Dbc ev = StrictDbcParser.ParsePath(Path.Combine(repoRoot, "samples", "ev_powertrain_classic.dbc"));
            CanLogParseResult parsed = CanLogParser.ParseFile(Path.Combine(repoRoot, "samples", logFile));
            CanLogReplaySession session = CanLogDecoder.Decode(ev, parsed);

            var speed = session.Series.Single(s => s.Key == "VCU_Status.VehicleSpeed");
            var torque = session.Series.Single(s => s.Key == "VCU_TorqueCmd.TargetTorque");
            var soc = session.Series.Single(s => s.Key == "BMS_PackStatus.PackSOC");

            Assert.Multiple(() =>
            {
                Assert.That(session.SourceFormat, Is.EqualTo(expectedFormat));
                Assert.That(session.TotalFrames, Is.EqualTo(153));
                Assert.That(session.MatchedFrames, Is.EqualTo(153));
                Assert.That(session.UnmatchedFrames, Is.EqualTo(0));
                Assert.That(session.DurationSeconds, Is.EqualTo(10.0).Within(0.05));
                Assert.That(speed.MaxValue, Is.EqualTo(108.0).Within(0.1));
                Assert.That(torque.MinValue, Is.LessThan(-50.0));
                Assert.That(torque.MaxValue, Is.GreaterThan(150.0));
                Assert.That(soc.MinValue, Is.EqualTo(84.5).Within(0.1));
            });

            string csvOut = CanLogDecoder.ExportSeriesToCsv(new[] { speed, torque });
            Assert.That(csvOut, Does.Contain("VCU_Status.VehicleSpeed").And.Contain("km/h"));
        }

        [Test]
        public void AscParser_HandlesExtendedAndCanFdLines()
        {
            const string asc = """
                date Tue Dec 16 14:00:00.000 pm 2026
                base hex  timestamps absolute
                0.010000 1  0CF00400x       Rx   d 8 11 22 33 44 55 66 77 88
                0.020000 CANFD 1 Rx 130 1 0 a 16 00 01 02 03 04 05 06 07 08 09 0A 0B 0C 0D 0E 0F
                """;
            CanLogParseResult parsed = CanLogParser.ParseText(asc, "sample.asc");

            Assert.Multiple(() =>
            {
                Assert.That(parsed.Frames.Count, Is.EqualTo(2));
                Assert.That(parsed.Frames[0].CanId, Is.EqualTo(0x0CF00400u));
                Assert.That(parsed.Frames[0].IsExtended, Is.True);
                Assert.That(parsed.Frames[1].CanId, Is.EqualTo(0x130u));
                Assert.That(parsed.Frames[1].Data.Length, Is.EqualTo(16));
            });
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
