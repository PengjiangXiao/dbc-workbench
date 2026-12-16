using System.Globalization;
using DbcWorkbench.Core.Checks;
using DbcWorkbench.Core.Multiplexing;
using EasyDbc.Models;
using EasyDbc.Parsers;

namespace DbcWorkbench.Core.Decode
{
    public sealed class EncodedSignalResult
    {
        public string Name { get; init; } = string.Empty;
        public ulong RawUnsigned { get; init; }
        public long? RawSigned { get; init; }
        public string RawText { get; init; } = string.Empty;
        public double RequestedPhysicalValue { get; init; }
        public double ActualPhysicalValue { get; init; }
        public string Unit { get; init; } = string.Empty;
        public string ValueDescription { get; init; } = string.Empty;
        public bool WasClamped { get; init; }
        public bool IsOutOfRange { get; init; }
    }

    public sealed class EncodedFrame
    {
        public uint CanId { get; init; }
        public bool IsExtended { get; init; }
        public string MessageName { get; init; } = string.Empty;
        public byte[] Data { get; init; } = Array.Empty<byte>();
        public string HexString { get; init; } = string.Empty;
        public IReadOnlyList<EncodedSignalResult> Signals { get; init; } = Array.Empty<EncodedSignalResult>();
        public IReadOnlyList<string> Warnings { get; init; } = Array.Empty<string>();
    }

    /// <summary>将物理值/枚举值按 DBC 信号定义反向打包为 CAN/CAN FD 原始字节，与 FrameDecoder 严格对称。</summary>
    public static class FrameEncoder
    {
        public static EncodedFrame Encode(
            Dbc dbc,
            uint canId,
            bool isExtended,
            IReadOnlyDictionary<string, double> physicalValues)
        {
            ArgumentNullException.ThrowIfNull(dbc);
            ArgumentNullException.ThrowIfNull(physicalValues);

            var matches = dbc.Messages
                .Where(message => message.ID == canId && message.IsExtID == isExtended)
                .ToList();
            if (matches.Count == 0)
                throw new KeyNotFoundException($"DBC 中找不到{(isExtended ? "扩展" : "标准")}报文 0x{canId:X}");
            if (matches.Count > 1)
                throw new InvalidOperationException($"DBC 中报文 0x{canId:X} 重复，无法确定组帧定义");

            return Encode(matches[0], physicalValues);
        }

        public static EncodedFrame Encode(
            Message message,
            IReadOnlyDictionary<string, double> physicalValues)
        {
            ArgumentNullException.ThrowIfNull(message);
            ArgumentNullException.ThrowIfNull(physicalValues);

            if (message.DLC is < 1 or > 64)
                throw new ArgumentOutOfRangeException(nameof(message), $"报文 {message.Name} 的 DLC={message.DLC} 无效（必须在 1..64 之间）");

            MultiplexingValidationIssue? muxIssue = MultiplexingSemantics.ValidateMessage(message).FirstOrDefault();
            if (muxIssue != null)
                throw new InvalidDataException(
                    $"报文 {message.Name} 的多路复用定义无效：{muxIssue.SignalName} {muxIssue.Detail}");

            foreach (Signal signal in message.Signals)
            {
                if (signal.Length is < 1 or > 64 || BitLayout.IsOutOfBounds(signal, message.DLC))
                    throw new InvalidDataException($"信号 {message.Name}.{signal.Name} 位布局无效，无法组帧");
                if (!double.IsFinite(signal.Factor) || signal.Factor == 0)
                    throw new InvalidDataException($"信号 {message.Name}.{signal.Name} 的 Factor 无效");
            }

            var requestedValues = new Dictionary<Signal, double>();
            var packedRaws = new Dictionary<Signal, ulong>();
            var clampedFlags = new Dictionary<Signal, bool>();
            var warnings = new List<string>();

            foreach (Signal signal in message.Signals)
            {
                double requested = physicalValues.TryGetValue(signal.Name, out double supplied)
                    ? supplied
                    : signal.InitialValue;
                if (!double.IsFinite(requested))
                    throw new ArgumentException($"信号 {signal.Name} 的输入值不是有效数字", nameof(physicalValues));

                requestedValues[signal] = requested;
                (ulong raw, bool clamped) = ConvertPhysicalToRaw(signal, requested);
                packedRaws[signal] = raw;
                clampedFlags[signal] = clamped;
            }

            var activeCache = new Dictionary<Signal, bool>();
            var data = new byte[message.DLC];
            var encodedSignals = new List<EncodedSignalResult>();

            foreach (Signal signal in message.Signals)
            {
                if (!IsActive(message, signal, packedRaws, activeCache, new HashSet<Signal>()))
                    continue;

                ulong raw = packedRaws[signal];
                WriteSignalBits(data, signal, message.DLC, raw);
            }

            foreach (Signal signal in message.Signals)
            {
                if (!activeCache[signal])
                    continue;

                ulong raw = packedRaws[signal];
                long? signed = signal.ValueType == DbcValueType.Signed
                    ? SignExtend(raw, signal.Length)
                    : null;
                double actual = Packer.RxSignalUnpack(data, signal);
                bool clamped = clampedFlags[signal];
                bool outOfRange = signal.Maximum > signal.Minimum
                    && (actual < signal.Minimum - 1e-9 || actual > signal.Maximum + 1e-9);

                if (clamped)
                    warnings.Add($"{signal.Name} 超出 {signal.Length} 位编码范围，已饱和截断");
                if (outOfRange)
                    warnings.Add($"{signal.Name} 物理值 {actual:G6} 超出定义范围 [{signal.Minimum:G6}..{signal.Maximum:G6}]");

                encodedSignals.Add(new EncodedSignalResult
                {
                    Name = signal.Name,
                    RawUnsigned = raw,
                    RawSigned = signed,
                    RawText = FormatRaw(signal, raw, signed),
                    RequestedPhysicalValue = requestedValues[signal],
                    ActualPhysicalValue = actual,
                    Unit = signal.Unit ?? string.Empty,
                    ValueDescription = FindValueDescription(signal, raw, signed),
                    WasClamped = clamped,
                    IsOutOfRange = outOfRange,
                });
            }

            string hex = string.Join(" ", data.Select(b => b.ToString("X2", CultureInfo.InvariantCulture)));
            return new EncodedFrame
            {
                CanId = message.ID,
                IsExtended = message.IsExtID,
                MessageName = message.Name,
                Data = data,
                HexString = hex,
                Signals = encodedSignals,
                Warnings = warnings,
            };
        }

        private static (ulong Raw, bool WasClamped) ConvertPhysicalToRaw(Signal signal, double physicalValue)
        {
            double scaled = (physicalValue - signal.Offset) / signal.Factor;

            switch (signal.ValueType)
            {
                case DbcValueType.IEEEFloat:
                {
                    uint bits = BitConverter.SingleToUInt32Bits((float)scaled);
                    return (bits, false);
                }
                case DbcValueType.IEEEDouble:
                {
                    ulong bits = BitConverter.DoubleToUInt64Bits(scaled);
                    return (bits, false);
                }
                case DbcValueType.Signed:
                {
                    long minRaw = signal.Length == 64 ? long.MinValue : -(1L << (signal.Length - 1));
                    long maxRaw = signal.Length == 64 ? long.MaxValue : (1L << (signal.Length - 1)) - 1L;
                    double rounded = Math.Round(scaled, MidpointRounding.AwayFromZero);
                    bool clamped = false;
                    long rawSigned;
                    if (rounded <= minRaw)
                    {
                        clamped = rounded < minRaw;
                        rawSigned = minRaw;
                    }
                    else if (rounded >= maxRaw)
                    {
                        clamped = rounded > maxRaw;
                        rawSigned = maxRaw;
                    }
                    else
                    {
                        rawSigned = (long)rounded;
                    }

                    ulong mask = signal.Length == 64 ? ulong.MaxValue : (1UL << signal.Length) - 1UL;
                    return (unchecked((ulong)rawSigned) & mask, clamped);
                }
                default:
                {
                    ulong maxRaw = signal.Length == 64 ? ulong.MaxValue : (1UL << signal.Length) - 1UL;
                    double rounded = Math.Round(scaled, MidpointRounding.AwayFromZero);
                    if (rounded <= 0)
                        return (0UL, rounded < 0);
                    if (rounded >= maxRaw)
                        return (maxRaw, rounded > maxRaw);
                    return ((ulong)rounded, false);
                }
            }
        }

        private static void WriteSignalBits(byte[] data, Signal signal, int dlc, ulong raw)
        {
            List<int> bits = BitLayout.GetOccupiedBits(signal, dlc);
            for (int rawBit = 0; rawBit < bits.Count; rawBit++)
            {
                int absBit = bits[rawBit];
                ulong bit = (raw >> rawBit) & 1UL;
                int byteIndex = absBit / 8;
                int bitInByte = absBit % 8;
                if (bit != 0)
                    data[byteIndex] |= (byte)(1 << bitInByte);
                else
                    data[byteIndex] &= (byte)~(1 << bitInByte);
            }
        }

        private static bool IsActive(
            Message message,
            Signal signal,
            IReadOnlyDictionary<Signal, ulong> rawValues,
            Dictionary<Signal, bool> cache,
            HashSet<Signal> visiting)
        {
            if (cache.TryGetValue(signal, out bool cached)) return cached;
            if (!visiting.Add(signal))
                throw new InvalidDataException($"报文 {message.Name} 的多路复用依赖形成循环");

            if (!MultiplexingSemantics.TryParse(signal.Multiplexing, out MultiplexingDescriptor descriptor))
                throw new InvalidDataException(
                    $"信号 {signal.Name} 的多路复用标记 {signal.Multiplexing} 无法解析");

            bool active;
            if (signal.MultiplexRanges.Count > 0)
            {
                active = signal.MultiplexRanges.All(rangeSet =>
                {
                    var selector = message.Signals.Single(candidate => candidate.Name == rangeSet.MultiplexorSignalName);
                    ulong selectorValue = rawValues[selector];
                    return IsActive(message, selector, rawValues, cache, visiting)
                        && rangeSet.Ranges.Any(range => selectorValue >= (ulong)range.From
                            && selectorValue <= (ulong)range.To);
                });
            }
            else
            {
                active = descriptor switch
                {
                    { IsMultiplexed: false } => true,
                    { IsMultiplexed: true, Group: int group } => IsClassicBranchActive(message, signal, group,
                        rawValues, cache, visiting),
                    _ => false,
                };
            }

            visiting.Remove(signal);
            cache[signal] = active;
            return active;
        }

        private static bool IsClassicBranchActive(
            Message message,
            Signal signal,
            int group,
            IReadOnlyDictionary<Signal, ulong> rawValues,
            Dictionary<Signal, bool> cache,
            HashSet<Signal> visiting)
        {
            var selector = message.Signals.Single(candidate =>
                MultiplexingSemantics.TryParse(candidate.Multiplexing, out MultiplexingDescriptor descriptor)
                && descriptor.IsRootMultiplexor);
            return IsActive(message, selector, rawValues, cache, visiting)
                && rawValues[selector] == (ulong)group;
        }

        private static long SignExtend(ulong raw, int length)
        {
            if (length == 64) return unchecked((long)raw);
            ulong sign = 1UL << (length - 1);
            return (long)((raw ^ sign) - sign);
        }

        private static string FormatRaw(Signal signal, ulong raw, long? signed)
        {
            return signal.ValueType switch
            {
                DbcValueType.Signed => signed!.Value.ToString(CultureInfo.InvariantCulture),
                DbcValueType.IEEEFloat or DbcValueType.IEEEDouble =>
                    $"0x{raw.ToString($"X{(signal.Length + 3) / 4}", CultureInfo.InvariantCulture)}",
                _ => raw.ToString(CultureInfo.InvariantCulture),
            };
        }

        private static string FindValueDescription(Signal signal, ulong raw, long? signed)
        {
            if (signal.ValueTableMap == null || signal.ValueTableMap.Count == 0) return string.Empty;
            long numeric = signed ?? (raw <= long.MaxValue ? (long)raw : long.MaxValue);
            if (numeric < int.MinValue || numeric > int.MaxValue) return string.Empty;
            return signal.ValueTableMap.TryGetValue((int)numeric, out string? value) ? value : string.Empty;
        }
    }
}
