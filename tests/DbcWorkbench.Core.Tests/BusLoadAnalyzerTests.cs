using DbcWorkbench.Core.Analysis;
using DbcWorkbench.Core.Maintenance;
using EasyDbc.Models;

namespace DbcWorkbench.Core.Test
{
    public sealed class BusLoadAnalyzerTests
    {
        [Test]
        public void Analyze_ClassicAndFd_ComputesValidLoadsAndNodeBreakdown()
        {
            string samplePath = Path.Combine(FindRepoRoot(), "samples", "ev_powertrain_classic.dbc");
            Dbc ev = StrictDbcParser.ParsePath(samplePath);

            BusLoadReport classic500k = BusLoadAnalyzer.Analyze(ev, new BusLoadOptions
            {
                Protocol = BusProtocolMode.ClassicCan,
                NominalBitrateBps = 500_000,
            });
            BusLoadReport classic250k = BusLoadAnalyzer.Analyze(ev, new BusLoadOptions
            {
                Protocol = BusProtocolMode.ClassicCan,
                NominalBitrateBps = 250_000,
            });

            Assert.Multiple(() =>
            {
                Assert.That(classic500k.TotalMessageCount, Is.EqualTo(6));
                Assert.That(classic500k.PeriodicMessageCount, Is.EqualTo(6));
                Assert.That(classic500k.NominalLoadPercent, Is.GreaterThan(0).And.LessThan(20));
                Assert.That(classic500k.WorstCaseLoadPercent, Is.GreaterThan(classic500k.NominalLoadPercent));
                Assert.That(classic250k.NominalLoadPercent, Is.EqualTo(classic500k.NominalLoadPercent * 2).Within(0.01));
                Assert.That(classic500k.Nodes.Single(n => n.NodeName == "VCU").TxMessageCount, Is.EqualTo(2));
            });

            string fdPath = Path.Combine(FindRepoRoot(), "samples", "adas_canfd_64b.dbc");
            Dbc fd = StrictDbcParser.ParsePath(fdPath);
            BusLoadReport fdReport = BusLoadAnalyzer.Analyze(fd, new BusLoadOptions
            {
                Protocol = BusProtocolMode.CanFd,
                NominalBitrateBps = 500_000,
                DataBitrateBps = 2_000_000,
            });

            Assert.Multiple(() =>
            {
                Assert.That(fdReport.Messages.All(m => m.IsCanFd), Is.True);
                Assert.That(fdReport.NominalLoadPercent, Is.GreaterThan(0));
            });
        }

        [Test]
        public void NetworkTopologyBuilder_AndReporter_BuildLinksAndMarkdown()
        {
            string samplePath = Path.Combine(FindRepoRoot(), "samples", "ev_powertrain_classic.dbc");
            Dbc ev = StrictDbcParser.ParsePath(samplePath);
            BusLoadReport load = BusLoadAnalyzer.Analyze(ev);
            NetworkTopology topology = NetworkTopologyBuilder.Build(ev, load);

            Assert.Multiple(() =>
            {
                Assert.That(topology.Nodes.Count, Is.EqualTo(5));
                Assert.That(topology.Nodes.All(n => !n.IsIsolated), Is.True);
                Assert.That(topology.Links.Any(l => l.SourceNode == "VCU" && l.TargetNode == "MCU"), Is.True);
                Assert.That(topology.Links.Any(l => l.SourceNode == "BMS" && l.TargetNode == "VCU"), Is.True);
            });

            string md = BusAnalysisReporter.RenderMarkdown(load, topology, "ev_powertrain_classic.dbc");
            Assert.That(md, Does.Contain("标称总负载率").And.Contain("ECU 通信连线"));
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
