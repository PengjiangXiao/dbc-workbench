using DbcWorkbench.Core.Checks;
using DbcWorkbench.Core.Editing;
using EasyDbc.Models;

namespace DbcWorkbench.Core.Analysis
{
    public enum BusProtocolMode
    {
        ClassicCan,
        CanFd,
    }

    public sealed record BusLoadOptions
    {
        public BusProtocolMode Protocol { get; init; } = BusProtocolMode.ClassicCan;
        public int NominalBitrateBps { get; init; } = 500_000;
        public int DataBitrateBps { get; init; } = 2_000_000;
        public int? FallbackCycleTimeMs { get; init; }
    }

    public sealed record MessageBusLoadRow(
        string MessageName,
        uint CanId,
        bool IsExtended,
        bool IsCanFd,
        ushort Dlc,
        string Transmitter,
        int? CycleTimeMs,
        bool IsAssumedCycle,
        double FrequencyHz,
        double NominalDurationUs,
        double WorstCaseDurationUs,
        double NominalLoadPercent,
        double WorstCaseLoadPercent,
        double BitUtilizationPercent);

    public sealed record NodeBusLoadRow(
        string NodeName,
        int TxMessageCount,
        int RxMessageCount,
        int TxSignalCount,
        int RxSignalCount,
        double TxNominalLoadPercent,
        double TxWorstCaseLoadPercent,
        double ShareOfTotalLoadPercent);

    public sealed class BusLoadReport
    {
        public BusLoadOptions Options { get; init; } = new();
        public int TotalMessageCount { get; init; }
        public int PeriodicMessageCount { get; init; }
        public int AperiodicMessageCount { get; init; }
        public double NominalLoadPercent { get; init; }
        public double WorstCaseLoadPercent { get; init; }
        public double AverageBitUtilizationPercent { get; init; }
        public string HealthLabel { get; init; } = "充裕";
        public IReadOnlyList<MessageBusLoadRow> Messages { get; init; } = Array.Empty<MessageBusLoadRow>();
        public IReadOnlyList<NodeBusLoadRow> Nodes { get; init; } = Array.Empty<NodeBusLoadRow>();
    }

    /// <summary>基于 ISO 11898-1 帧位长模型计算经典 CAN 与 CAN FD 总线负载率及单节点占比。</summary>
    public static class BusLoadAnalyzer
    {
        public static BusLoadReport Analyze(Dbc dbc, BusLoadOptions? options = null)
        {
            ArgumentNullException.ThrowIfNull(dbc);
            options ??= new BusLoadOptions();
            if (options.NominalBitrateBps <= 0)
                throw new ArgumentOutOfRangeException(nameof(options), "标称波特率必须大于 0");
            if (options.Protocol == BusProtocolMode.CanFd && options.DataBitrateBps <= 0)
                throw new ArgumentOutOfRangeException(nameof(options), "CAN FD 数据段波特率必须大于 0");
            if (options.FallbackCycleTimeMs.HasValue && options.FallbackCycleTimeMs.Value <= 0)
                throw new ArgumentOutOfRangeException(nameof(options), "假设周期必须大于 0 ms");

            var realMessages = dbc.Messages
                .Where(m => m.DLC > 0 && !string.Equals(m.Name, "VECTOR__INDEPENDENT_SIG_MSG", StringComparison.Ordinal))
                .ToList();

            var messageRows = new List<MessageBusLoadRow>(realMessages.Count);
            double totalNominalLoad = 0;
            double totalWorstLoad = 0;
            int periodicCount = 0;
            int aperiodicCount = 0;

            foreach (Message message in realMessages)
            {
                bool hasExplicitCycle = DbcPropertyHelper.TryGetCycleTimeMs(message, out int explicitCycle)
                    && explicitCycle > 0;
                int? effectiveCycle = hasExplicitCycle
                    ? explicitCycle
                    : options.FallbackCycleTimeMs;
                bool isAssumed = !hasExplicitCycle && effectiveCycle.HasValue;

                if (effectiveCycle.HasValue) periodicCount++;
                else aperiodicCount++;

                bool isCanFd = IsCanFdMessage(message, options.Protocol);
                (double nominalUs, double worstUs) = ComputeFrameDurationsUs(
                    message.DLC,
                    message.IsExtID,
                    isCanFd,
                    options.NominalBitrateBps,
                    options.DataBitrateBps);

                double freqHz = effectiveCycle.HasValue ? 1000.0 / effectiveCycle.Value : 0;
                double nominalLoad = (nominalUs / 1_000_000.0) * freqHz * 100.0;
                double worstLoad = (worstUs / 1_000_000.0) * freqHz * 100.0;
                double bitUtil = BitLayoutMatrix.Build(message).UtilizationPercent;

                totalNominalLoad += nominalLoad;
                totalWorstLoad += worstLoad;

                messageRows.Add(new MessageBusLoadRow(
                    message.Name,
                    message.ID,
                    message.IsExtID,
                    isCanFd,
                    message.DLC,
                    string.IsNullOrWhiteSpace(message.Transmitter) ? "Vector__XXX" : message.Transmitter,
                    effectiveCycle,
                    isAssumed,
                    freqHz,
                    nominalUs,
                    worstUs,
                    nominalLoad,
                    worstLoad,
                    bitUtil));
            }

            var nodeNames = dbc.Nodes
                .Select(n => n.Name)
                .Where(n => !string.IsNullOrWhiteSpace(n))
                .Distinct(StringComparer.Ordinal)
                .ToList();

            var loadByMessageKey = messageRows.ToDictionary(r => (r.CanId, r.IsExtended));
            var nodeRows = new List<NodeBusLoadRow>(nodeNames.Count);
            foreach (string nodeName in nodeNames)
            {
                int txMsgCount = 0;
                int rxMsgCount = 0;
                int txSigCount = 0;
                int rxSigCount = 0;
                double txNominal = 0;
                double txWorst = 0;

                foreach (Message message in realMessages)
                {
                    bool isTx = string.Equals(message.Transmitter, nodeName, StringComparison.Ordinal)
                        || (message.AdditionalTransmitters?.Contains(nodeName, StringComparer.Ordinal) ?? false);
                    if (isTx)
                    {
                        txMsgCount++;
                        txSigCount += message.Signals.Count;
                        if (string.Equals(message.Transmitter, nodeName, StringComparison.Ordinal)
                            && loadByMessageKey.TryGetValue((message.ID, message.IsExtID), out MessageBusLoadRow? row))
                        {
                            txNominal += row.NominalLoadPercent;
                            txWorst += row.WorstCaseLoadPercent;
                        }
                    }

                    int rxSignalsInMsg = message.Signals.Count(s =>
                        s.Receiver?.Contains(nodeName, StringComparer.Ordinal) ?? false);
                    if (rxSignalsInMsg > 0)
                    {
                        rxMsgCount++;
                        rxSigCount += rxSignalsInMsg;
                    }
                }

                double share = totalNominalLoad > 0 ? (txNominal / totalNominalLoad) * 100.0 : 0;
                nodeRows.Add(new NodeBusLoadRow(
                    nodeName,
                    txMsgCount,
                    rxMsgCount,
                    txSigCount,
                    rxSigCount,
                    txNominal,
                    txWorst,
                    share));
            }

            double avgUtil = messageRows.Count > 0
                ? messageRows.Average(r => r.BitUtilizationPercent)
                : 0;

            return new BusLoadReport
            {
                Options = options,
                TotalMessageCount = messageRows.Count,
                PeriodicMessageCount = periodicCount,
                AperiodicMessageCount = aperiodicCount,
                NominalLoadPercent = totalNominalLoad,
                WorstCaseLoadPercent = totalWorstLoad,
                AverageBitUtilizationPercent = avgUtil,
                HealthLabel = ClassifyHealth(totalWorstLoad),
                Messages = messageRows
                    .OrderByDescending(r => r.WorstCaseLoadPercent)
                    .ThenBy(r => r.CanId)
                    .ToList(),
                Nodes = nodeRows
                    .OrderByDescending(n => n.TxNominalLoadPercent)
                    .ThenBy(n => n.NodeName, StringComparer.Ordinal)
                    .ToList(),
            };
        }

        private static bool IsCanFdMessage(Message message, BusProtocolMode protocol)
        {
            if (protocol != BusProtocolMode.CanFd) return false;
            if (message.DLC > 8) return true;
            return DbcPropertyHelper.TryGetFrameFormat(message, out string format)
                && format.Contains("FD", StringComparison.OrdinalIgnoreCase);
        }

        private static (double NominalUs, double WorstUs) ComputeFrameDurationsUs(
            int dlc,
            bool isExtended,
            bool isCanFd,
            int nominalBitrate,
            int dataBitrate)
        {
            if (!isCanFd)
            {
                int baseBits = (isExtended ? 67 : 47) + 8 * dlc;
                int worstStuff = (isExtended ? 54 : 34 + 8 * dlc);
                if (isExtended) worstStuff = (54 + 8 * dlc) / 4;
                else worstStuff = (34 + 8 * dlc) / 4;

                double nominalUs = baseBits * 1_000_000.0 / nominalBitrate;
                double worstUs = (baseBits + worstStuff) * 1_000_000.0 / nominalBitrate;
                return (nominalUs, worstUs);
            }

            int arbBits = isExtended ? 50 : 30;
            int arbStuff = isExtended ? 10 : 5;
            int crcBits = dlc <= 16 ? 27 : 31;
            int dataBits = 6 + 8 * dlc + crcBits;
            int dataStuff = (5 + 8 * dlc) / 4 + (dlc <= 16 ? 5 : 6);

            double fdNominalUs = arbBits * 1_000_000.0 / nominalBitrate
                + dataBits * 1_000_000.0 / dataBitrate;
            double fdWorstUs = (arbBits + arbStuff) * 1_000_000.0 / nominalBitrate
                + (dataBits + dataStuff) * 1_000_000.0 / dataBitrate;
            return (fdNominalUs, fdWorstUs);
        }

        private static string ClassifyHealth(double worstLoadPercent) => worstLoadPercent switch
        {
            <= 30.0 => "充裕",
            <= 50.0 => "良好",
            <= 70.0 => "偏高",
            _ => "过载风险",
        };
    }
}
