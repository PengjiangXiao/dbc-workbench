using EasyDbc.Models;

namespace DbcWorkbench.Core.Analysis
{
    public sealed record TopologyNode(
        string Name,
        string Comment,
        int TxMessageCount,
        int RxMessageCount,
        int TxSignalCount,
        int RxSignalCount,
        double TxNominalLoadPercent,
        bool IsIsolated);

    public sealed record TopologyLink(
        string SourceNode,
        string TargetNode,
        IReadOnlyList<string> MessageNames,
        int SignalCount,
        double NominalLoadPercent);

    public sealed class NetworkTopology
    {
        public IReadOnlyList<TopologyNode> Nodes { get; init; } = Array.Empty<TopologyNode>();
        public IReadOnlyList<TopologyLink> Links { get; init; } = Array.Empty<TopologyLink>();
    }

    /// <summary>从 DBC 报文发送/接收关系构建 ECU 通信拓扑图。</summary>
    public static class NetworkTopologyBuilder
    {
        public static NetworkTopology Build(Dbc dbc, BusLoadReport? loadReport = null)
        {
            ArgumentNullException.ThrowIfNull(dbc);
            loadReport ??= BusLoadAnalyzer.Analyze(dbc);

            var loadByMsg = loadReport.Messages.ToDictionary(m => (m.CanId, m.IsExtended));
            var nodeLoadMap = loadReport.Nodes.ToDictionary(n => n.NodeName, StringComparer.Ordinal);
            var declaredNodes = dbc.Nodes
                .Select(n => n.Name)
                .Where(n => !string.IsNullOrWhiteSpace(n))
                .ToHashSet(StringComparer.Ordinal);

            var linkAccumulators = new Dictionary<(string Src, string Dst), LinkAccumulator>();

            foreach (Message message in dbc.Messages)
            {
                if (message.DLC == 0 || string.Equals(message.Name, "VECTOR__INDEPENDENT_SIG_MSG", StringComparison.Ordinal))
                    continue;

                var transmitters = new List<string>();
                if (!string.IsNullOrWhiteSpace(message.Transmitter)
                    && !string.Equals(message.Transmitter, "Vector__XXX", StringComparison.Ordinal)
                    && declaredNodes.Contains(message.Transmitter))
                {
                    transmitters.Add(message.Transmitter);
                }
                if (message.AdditionalTransmitters != null)
                {
                    foreach (string extraTx in message.AdditionalTransmitters)
                    {
                        if (!string.IsNullOrWhiteSpace(extraTx)
                            && !string.Equals(extraTx, "Vector__XXX", StringComparison.Ordinal)
                            && declaredNodes.Contains(extraTx)
                            && !transmitters.Contains(extraTx, StringComparer.Ordinal))
                        {
                            transmitters.Add(extraTx);
                        }
                    }
                }

                if (transmitters.Count == 0) continue;

                double msgLoad = loadByMsg.TryGetValue((message.ID, message.IsExtID), out MessageBusLoadRow? loadRow)
                    ? loadRow.NominalLoadPercent
                    : 0;

                var signalCountByReceiver = new Dictionary<string, int>(StringComparer.Ordinal);
                foreach (Signal signal in message.Signals)
                {
                    if (signal.Receiver == null) continue;
                    foreach (string receiver in signal.Receiver.Distinct(StringComparer.Ordinal))
                    {
                        if (string.IsNullOrWhiteSpace(receiver)
                            || string.Equals(receiver, "Vector__XXX", StringComparison.Ordinal)
                            || !declaredNodes.Contains(receiver))
                            continue;

                        signalCountByReceiver[receiver] = signalCountByReceiver.GetValueOrDefault(receiver) + 1;
                    }
                }

                foreach (string src in transmitters)
                {
                    foreach ((string dst, int sigCount) in signalCountByReceiver)
                    {
                        if (string.Equals(src, dst, StringComparison.Ordinal))
                            continue;

                        var key = (src, dst);
                        if (!linkAccumulators.TryGetValue(key, out LinkAccumulator? acc))
                        {
                            acc = new LinkAccumulator();
                            linkAccumulators[key] = acc;
                        }
                        acc.Messages.Add(message.Name);
                        acc.SignalCount += sigCount;
                        if (string.Equals(src, message.Transmitter, StringComparison.Ordinal))
                            acc.NominalLoadPercent += msgLoad;
                    }
                }
            }

            var links = linkAccumulators
                .Select(pair => new TopologyLink(
                    pair.Key.Src,
                    pair.Key.Dst,
                    pair.Value.Messages.Distinct(StringComparer.Ordinal).OrderBy(m => m, StringComparer.Ordinal).ToList(),
                    pair.Value.SignalCount,
                    pair.Value.NominalLoadPercent))
                .OrderByDescending(l => l.SignalCount)
                .ThenBy(l => l.SourceNode, StringComparer.Ordinal)
                .ThenBy(l => l.TargetNode, StringComparer.Ordinal)
                .ToList();

            var connectedNodes = links
                .SelectMany(l => new[] { l.SourceNode, l.TargetNode })
                .ToHashSet(StringComparer.Ordinal);

            var nodes = dbc.Nodes
                .Where(n => !string.IsNullOrWhiteSpace(n.Name))
                .GroupBy(n => n.Name, StringComparer.Ordinal)
                .Select(group =>
                {
                    Node node = group.First();
                    nodeLoadMap.TryGetValue(node.Name, out NodeBusLoadRow? stats);
                    return new TopologyNode(
                        node.Name,
                        node.Comment ?? string.Empty,
                        stats?.TxMessageCount ?? 0,
                        stats?.RxMessageCount ?? 0,
                        stats?.TxSignalCount ?? 0,
                        stats?.RxSignalCount ?? 0,
                        stats?.TxNominalLoadPercent ?? 0,
                        !connectedNodes.Contains(node.Name) && (stats?.TxMessageCount ?? 0) == 0 && (stats?.RxMessageCount ?? 0) == 0);
                })
                .OrderByDescending(n => n.TxMessageCount + n.RxMessageCount)
                .ThenBy(n => n.Name, StringComparer.Ordinal)
                .ToList();

            return new NetworkTopology
            {
                Nodes = nodes,
                Links = links,
            };
        }

        private sealed class LinkAccumulator
        {
            public List<string> Messages { get; } = new();
            public int SignalCount { get; set; }
            public double NominalLoadPercent { get; set; }
        }
    }
}
