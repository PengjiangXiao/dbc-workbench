using System.Globalization;
using DbcWorkbench.Core.Checks;
using DbcWorkbench.Core.Multiplexing;
using EasyDbc.Models;
using EasyDbc.Parsers;

namespace DbcWorkbench.Core.Decode
{
    public sealed class DecodedFrame
    {
        public uint CanId { get; init; }
        public bool IsExtended { get; init; }
        public string MessageName { get; init; } = string.Empty;
        public byte[] Data { get; init; } = Array.Empty<byte>();
        public IReadOnlyList<DecodedSignal> Signals { get; init; } = Array.Empty<DecodedSignal>();
    }

    public sealed class DecodedSignal
    {
        public string Name { get; init; } = string.Empty;
        public ulong RawUnsigned { get; init; }
        public long? RawSigned { get; init; }
        public string RawText { get; init; } = string.Empty;
        public double PhysicalValue { get; init; }
        public string Unit { get; init; } = string.Empty;
        public string ValueDescription { get; init; } = string.Empty;
    }

    public static class FrameDecoder
    {
        private static readonly char[] HexSeparators = { ' ', '\t', '\r', '\n', ',', '-', ':' };

        public static DecodedFrame Decode(Dbc dbc, uint canId, bool isExtended, string hexData)
        {
            ArgumentNullException.ThrowIfNull(dbc);
            ValidateCanId(canId, isExtended);
            byte[] data = ParseHexData(hexData);

            var matches = dbc.Messages
                .Where(message => message.ID == canId && message.IsExtID == isExtended)
                .ToList();
            if (matches.Count == 0)
                throw new KeyNotFoundException($"DBC 中找不到{(isExtended ? "扩展" : "标准")}报文 0x{canId:X}");
            if (matches.Count > 1)
                throw new InvalidOperationException($"DBC 中报文 0x{canId:X} 重复，无法确定解码定义");

            Message message = matches[0];
            if (data.Length != message.DLC)
                throw new ArgumentException($"报文 {message.Name} 要求 DLC={message.DLC}，实际输入 {data.Length} 字节", nameof(hexData));

            MultiplexingValidationIssue? muxIssue = MultiplexingSemantics.ValidateMessage(message).FirstOrDefault();
            if (muxIssue != null)
                throw new InvalidDataException(
                    $"报文 {message.Name} 的多路复用定义无效：{muxIssue.SignalName} {muxIssue.Detail}");

            var rawValues = new Dictionary<Signal, ulong>();
            foreach (var signal in message.Signals)
            {
                if (signal.Length is < 1 or > 64 || BitLayout.IsOutOfBounds(signal, message.DLC))
                    throw new InvalidDataException($"信号 {message.Name}.{signal.Name} 位布局无效，无法解码");
                rawValues[signal] = ExtractRaw(data, signal, message.DLC);
            }

            var activeCache = new Dictionary<Signal, bool>();
            var decodedSignals = new List<DecodedSignal>();
            foreach (var signal in message.Signals)
            {
                if (!IsActive(message, signal, rawValues, activeCache, new HashSet<Signal>()))
                    continue;

                ulong raw = rawValues[signal];
                long? signed = signal.ValueType == DbcValueType.Signed
                    ? SignExtend(raw, signal.Length)
                    : null;
                decodedSignals.Add(new DecodedSignal
                {
                    Name = signal.Name,
                    RawUnsigned = raw,
                    RawSigned = signed,
                    RawText = FormatRaw(signal, raw, signed),
                    PhysicalValue = Packer.RxSignalUnpack(data, signal),
                    Unit = signal.Unit ?? string.Empty,
                    ValueDescription = FindValueDescription(signal, raw, signed),
                });
            }

            return new DecodedFrame
            {
                CanId = canId,
                IsExtended = isExtended,
                MessageName = message.Name,
                Data = data,
                Signals = decodedSignals,
            };
        }

        public static uint ParseCanId(string text, bool isExtended)
        {
            if (string.IsNullOrWhiteSpace(text))
                throw new ArgumentException("CAN ID 不能为空", nameof(text));
            string digits = text.Trim();
            if (digits.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                digits = digits[2..];
            if (digits.Length == 0
                || !uint.TryParse(digits, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint id))
                throw new ArgumentException($"CAN ID '{text}' 不是有效十六进制数", nameof(text));
            ValidateCanId(id, isExtended);
            return id;
        }

        public static byte[] ParseHexData(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
                throw new ArgumentException("十六进制数据不能为空", nameof(text));

            string trimmed = text.Trim();
            bool separated = trimmed.IndexOfAny(HexSeparators) >= 0;
            if (separated)
            {
                string[] tokens = trimmed.Split(HexSeparators, StringSplitOptions.RemoveEmptyEntries);
                if (tokens.Length == 0)
                    throw new ArgumentException("十六进制数据不能为空", nameof(text));
                var result = new byte[tokens.Length];
                for (int index = 0; index < tokens.Length; index++)
                {
                    string token = tokens[index];
                    if (token.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) token = token[2..];
                    if (token.Length is < 1 or > 2
                        || !byte.TryParse(token, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out result[index]))
                        throw new ArgumentException($"第 {index + 1} 个字节 '{tokens[index]}' 不是有效十六进制字节", nameof(text));
                }
                return result;
            }

            string compact = trimmed.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
                ? trimmed[2..]
                : trimmed;
            if (compact.Length == 0 || compact.Length % 2 != 0)
                throw new ArgumentException("连续十六进制数据必须包含偶数个数字", nameof(text));
            var bytes = new byte[compact.Length / 2];
            for (int index = 0; index < bytes.Length; index++)
            {
                string token = compact.Substring(index * 2, 2);
                if (!byte.TryParse(token, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out bytes[index]))
                    throw new ArgumentException($"位置 {index * 2 + 1} 的 '{token}' 不是有效十六进制字节", nameof(text));
            }
            return bytes;
        }

        private static ulong ExtractRaw(byte[] data, Signal signal, int dlc)
        {
            ulong raw = 0;
            var bits = BitLayout.GetOccupiedBits(signal, dlc);
            for (int rawBit = 0; rawBit < bits.Count; rawBit++)
            {
                int absoluteBit = bits[rawBit];
                ulong value = (ulong)((data[absoluteBit / 8] >> (absoluteBit % 8)) & 1);
                raw |= value << rawBit;
            }
            return raw;
        }

        private static bool IsActive(Message message, Signal signal, IReadOnlyDictionary<Signal, ulong> rawValues,
            Dictionary<Signal, bool> cache, HashSet<Signal> visiting)
        {
            if (cache.TryGetValue(signal, out bool cached)) return cached;
            if (!visiting.Add(signal))
                throw new InvalidDataException($"报文 {message.Name} 的多路复用依赖形成循环");

            if (!MultiplexingSemantics.TryParse(signal.Multiplexing, out MultiplexingDescriptor descriptor))
                throw new InvalidDataException(
                    $"信号 {signal.Name} 的多路复用标记 {signal.Multiplexing} 无法解析；分组必须是非负整数");

            bool active;
            if (signal.MultiplexRanges.Count > 0)
            {
                active = signal.MultiplexRanges.All(rangeSet =>
                {
                    if (rangeSet.Ranges.Count == 0
                        || rangeSet.Ranges.Any(range => range.From > range.To))
                        throw new InvalidDataException($"信号 {signal.Name} 的多路复用范围为空或起点大于终点");
                    if (rangeSet.Ranges.Any(range => range.From < 0 || range.To < 0))
                        throw new InvalidDataException($"信号 {signal.Name} 的多路复用范围必须是非负整数");
                    var selectors = message.Signals
                        .Where(candidate => candidate.Name == rangeSet.MultiplexorSignalName)
                        .ToList();
                    if (selectors.Count != 1)
                        throw new InvalidDataException($"信号 {signal.Name} 引用了不存在或重复的选择器 {rangeSet.MultiplexorSignalName}");
                    Signal selector = selectors[0];
                    if (!MultiplexingSemantics.TryParse(
                            selector.Multiplexing, out MultiplexingDescriptor selectorDescriptor)
                        || !selectorDescriptor.IsMultiplexor)
                        throw new InvalidDataException(
                            $"信号 {signal.Name} 引用的 {rangeSet.MultiplexorSignalName} 不是选择器");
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
                    _ => throw new InvalidDataException(
                        $"信号 {signal.Name} 的多路复用标记 {signal.Multiplexing} 无法解析"),
                };
            }

            visiting.Remove(signal);
            cache[signal] = active;
            return active;
        }

        private static bool IsClassicBranchActive(Message message, Signal signal, int group,
            IReadOnlyDictionary<Signal, ulong> rawValues, Dictionary<Signal, bool> cache, HashSet<Signal> visiting)
        {
            var selectors = message.Signals
                .Where(candidate => MultiplexingSemantics.TryParse(
                    candidate.Multiplexing, out MultiplexingDescriptor descriptor)
                    && descriptor.IsRootMultiplexor)
                .ToList();
            if (selectors.Count != 1)
                throw new InvalidDataException($"经典多路复用信号 {signal.Name} 需要且只能有一个 M 选择器");
            Signal selector = selectors[0];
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

        private static void ValidateCanId(uint canId, bool isExtended)
        {
            uint maximum = isExtended ? 0x1FFFFFFFu : 0x7FFu;
            if (canId > maximum)
                throw new ArgumentOutOfRangeException(nameof(canId),
                    $"{(isExtended ? "扩展" : "标准")} CAN ID 必须在 0x0..0x{maximum:X} 之间");
        }
    }
}
