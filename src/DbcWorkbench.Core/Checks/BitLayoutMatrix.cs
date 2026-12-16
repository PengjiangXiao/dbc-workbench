using DbcWorkbench.Core.Multiplexing;
using EasyDbc.Models;

namespace DbcWorkbench.Core.Checks
{
    public sealed record BitLayoutCellOccupant(
        string SignalName,
        int ColorIndex,
        int BitOrderInSignal,
        int SignalLength,
        bool IsStartBit,
        bool IsMsb,
        bool IsLsb,
        bool IsIntel,
        string Multiplexing);

    public sealed record BitLayoutCell(
        int ByteIndex,
        int BitInByte,
        int AbsoluteBitIndex,
        IReadOnlyList<BitLayoutCellOccupant> Occupants,
        bool IsConflict);

    public sealed record BitLayoutByteRow(
        int ByteIndex,
        IReadOnlyList<BitLayoutCell> Cells);

    public sealed record BitLayoutSignalLegend(
        string SignalName,
        int ColorIndex,
        ushort StartBit,
        ushort Length,
        bool IsIntel,
        string Multiplexing,
        bool IsOutOfBounds);

    public sealed class BitLayoutMatrix
    {
        public string MessageName { get; init; } = string.Empty;
        public uint CanId { get; init; }
        public bool IsExtended { get; init; }
        public int Dlc { get; init; }
        public int TotalBits { get; init; }
        public int UsedBits { get; init; }
        public int ConflictBitCount { get; init; }
        public double UtilizationPercent { get; init; }
        public IReadOnlyList<int> AvailableMuxBranches { get; init; } = Array.Empty<int>();
        public int? SelectedMuxBranch { get; init; }
        public IReadOnlyList<BitLayoutByteRow> Rows { get; init; } = Array.Empty<BitLayoutByteRow>();
        public IReadOnlyList<BitLayoutSignalLegend> Legend { get; init; } = Array.Empty<BitLayoutSignalLegend>();

        public static BitLayoutMatrix Build(Message message, int? muxBranchFilter = null)
        {
            ArgumentNullException.ThrowIfNull(message);

            int dlc = Math.Clamp((int)message.DLC, 1, 64);
            int totalBits = dlc * 8;

            var branches = message.Signals
                .Select(signal => MultiplexingSemantics.TryParse(signal.Multiplexing, out MultiplexingDescriptor d) ? d : default)
                .Where(d => d.IsMultiplexed && d.Group.HasValue)
                .Select(d => d.Group!.Value)
                .Distinct()
                .OrderBy(branch => branch)
                .ToArray();

            var signalColorMap = new Dictionary<string, int>(StringComparer.Ordinal);
            var parsedMux = new Dictionary<string, MultiplexingDescriptor>(StringComparer.Ordinal);
            var legend = new List<BitLayoutSignalLegend>(message.Signals.Count);

            for (int index = 0; index < message.Signals.Count; index++)
            {
                Signal signal = message.Signals[index];
                signalColorMap[signal.Name] = index % 12;
                MultiplexingSemantics.TryParse(signal.Multiplexing, out MultiplexingDescriptor descriptor);
                parsedMux[signal.Name] = descriptor;

                if (!ShouldIncludeSignal(descriptor, muxBranchFilter))
                    continue;

                bool oob = signal.Length < 1 || signal.Length > 64 || BitLayout.IsOutOfBounds(signal, dlc);
                legend.Add(new BitLayoutSignalLegend(
                    signal.Name,
                    index % 12,
                    signal.StartBit,
                    signal.Length,
                    signal.ByteOrder != 0,
                    signal.Multiplexing ?? string.Empty,
                    oob));
            }

            var cellOccupants = new List<BitLayoutCellOccupant>[totalBits];
            for (int i = 0; i < totalBits; i++)
                cellOccupants[i] = new List<BitLayoutCellOccupant>();

            foreach (Signal signal in message.Signals)
            {
                MultiplexingDescriptor descriptor = parsedMux[signal.Name];
                if (!ShouldIncludeSignal(descriptor, muxBranchFilter))
                    continue;
                if (signal.Length < 1 || signal.Length > 64)
                    continue;

                List<int> bits = BitLayout.GetOccupiedBits(signal, dlc);
                int colorIndex = signalColorMap[signal.Name];
                bool isIntel = signal.ByteOrder != 0;

                for (int bitOrder = 0; bitOrder < bits.Count; bitOrder++)
                {
                    int absBit = bits[bitOrder];
                    if (absBit < 0 || absBit >= totalBits)
                        continue;

                    cellOccupants[absBit].Add(new BitLayoutCellOccupant(
                        signal.Name,
                        colorIndex,
                        bitOrder,
                        signal.Length,
                        absBit == signal.StartBit,
                        bitOrder == bits.Count - 1,
                        bitOrder == 0,
                        isIntel,
                        signal.Multiplexing ?? string.Empty));
                }
            }

            var rows = new List<BitLayoutByteRow>(dlc);
            int usedBits = 0;
            int conflictBits = 0;

            for (int byteIndex = 0; byteIndex < dlc; byteIndex++)
            {
                var cells = new List<BitLayoutCell>(8);
                for (int bitInByte = 7; bitInByte >= 0; bitInByte--)
                {
                    int absBit = byteIndex * 8 + bitInByte;
                    List<BitLayoutCellOccupant> occupants = cellOccupants[absBit];
                    if (occupants.Count > 0) usedBits++;

                    bool isConflict = HasRealConflict(occupants, parsedMux);
                    if (isConflict) conflictBits++;

                    cells.Add(new BitLayoutCell(
                        byteIndex,
                        bitInByte,
                        absBit,
                        occupants,
                        isConflict));
                }
                rows.Add(new BitLayoutByteRow(byteIndex, cells));
            }

            double utilization = totalBits > 0 ? Math.Round(usedBits * 100.0 / totalBits, 1) : 0;

            return new BitLayoutMatrix
            {
                MessageName = message.Name,
                CanId = message.ID,
                IsExtended = message.IsExtID,
                Dlc = dlc,
                TotalBits = totalBits,
                UsedBits = usedBits,
                ConflictBitCount = conflictBits,
                UtilizationPercent = utilization,
                AvailableMuxBranches = branches,
                SelectedMuxBranch = muxBranchFilter,
                Rows = rows,
                Legend = legend,
            };
        }

        private static bool ShouldIncludeSignal(MultiplexingDescriptor descriptor, int? muxBranchFilter)
        {
            if (!muxBranchFilter.HasValue)
                return true;
            if (!descriptor.IsMultiplexed)
                return true;
            return descriptor.Group == muxBranchFilter.Value;
        }

        private static bool HasRealConflict(
            IReadOnlyList<BitLayoutCellOccupant> occupants,
            IReadOnlyDictionary<string, MultiplexingDescriptor> muxMap)
        {
            if (occupants.Count <= 1) return false;
            for (int i = 0; i < occupants.Count; i++)
            {
                for (int j = i + 1; j < occupants.Count; j++)
                {
                    if (!AreMutuallyExclusive(
                        muxMap[occupants[i].SignalName],
                        muxMap[occupants[j].SignalName]))
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        private static bool AreMutuallyExclusive(MultiplexingDescriptor a, MultiplexingDescriptor b)
            => a.IsMultiplexed && b.IsMultiplexed && a.Group.HasValue && b.Group.HasValue && a.Group != b.Group;
    }
}
