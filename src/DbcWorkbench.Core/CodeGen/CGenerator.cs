using System.Globalization;
using System.Text;
using DbcWorkbench.Core.Checks;
using DbcWorkbench.Core.Editing;
using DbcWorkbench.Core.Multiplexing;
using EasyDbc.Models;

namespace DbcWorkbench.Core.CodeGen
{
    public sealed record CGeneratorOptions
    {
        public bool IncludePhysical { get; init; } = true;
        public string? TargetNode { get; init; }
        public bool IncludeValueTableEnums { get; init; }
        public bool IncludeInitHelpers { get; init; }
        public bool IncludeE2EHooks { get; init; }
    }

    /// <summary>
    /// DBC -> C code generator. Each message gets a raw-value struct plus pack/unpack helpers.
    /// Physical conversion helpers preserve IEEE float/double bit patterns through memcpy.
    /// </summary>
    public static class CGenerator
    {
        private static readonly HashSet<string> CKeywords = new(StringComparer.Ordinal)
        {
            "auto", "break", "case", "char", "const", "continue", "default", "do", "double",
            "else", "enum", "extern", "float", "for", "goto", "if", "inline", "int", "long",
            "register", "restrict", "return", "short", "signed", "sizeof", "static", "struct",
            "switch", "typedef", "union", "unsigned", "void", "volatile", "while",
            "_Alignas", "_Alignof", "_Atomic", "_Bool", "_Complex", "_Generic", "_Imaginary",
            "_Noreturn", "_Static_assert", "_Thread_local",
        };

        public static string Generate(Dbc dbc, string dbcName, bool includePhysical = true) =>
            Generate(dbc, dbcName, new CGeneratorOptions { IncludePhysical = includePhysical });

        public static string Generate(Dbc dbc, string dbcName, CGeneratorOptions options)
        {
            ArgumentNullException.ThrowIfNull(dbc);
            ArgumentNullException.ThrowIfNull(options);

            bool includePhysical = options.IncludePhysical;
            string? targetNode = string.IsNullOrWhiteSpace(options.TargetNode) ? null : options.TargetNode.Trim();
            if (targetNode != null && !dbc.Nodes.Any(n => string.Equals(n.Name, targetNode, StringComparison.Ordinal)))
                throw new ArgumentException($"节点 {targetNode} 未在当前 DBC 中声明", nameof(options));

            CheckIssue? drcError = DbcChecker.Check(dbc).Issues
                .FirstOrDefault(issue => issue.Severity == IssueSeverity.Error);
            if (drcError != null)
            {
                string location = string.Join(".", new[] { drcError.MessageName, drcError.SignalName }
                    .Where(part => !string.IsNullOrEmpty(part)));
                throw new NotSupportedException(
                    $"DBC 存在 {drcError.Category} Error{(location.Length == 0 ? string.Empty : $"（{location}）")}：{drcError.Detail}");
            }
            ValidateSignals(dbc, includePhysical);

            var messages = BuildSymbols(dbc, targetNode);
            string guard = BuildIncludeGuard(dbcName, targetNode);
            string roundHelper = "dbc_workbench_" + StableHash(Path.GetFileName(dbcName)).ToString("x8", CultureInfo.InvariantCulture)
                + "_round_to_even";
            var includedSourceMessages = messages.Select(m => m.Source).ToList();
            bool needsIntegerPhysical = includePhysical && includedSourceMessages.SelectMany(m => m.Signals)
                .Any(s => s.ValueType is DbcValueType.Signed or DbcValueType.Unsigned);
            bool needsFloatMemcpy = includePhysical && includedSourceMessages.SelectMany(m => m.Signals)
                .Any(s => s.ValueType is DbcValueType.IEEEFloat or DbcValueType.IEEEDouble);
            bool anyE2E = options.IncludeE2EHooks && messages.Any(m => DetectE2E(m.Source).HasAny);

            var sb = new StringBuilder();
            sb.AppendLine(targetNode == null
                ? $"/* 自动生成，请勿手改。来源 DBC：{dbcName} */"
                : $"/* 自动生成，请勿手改。来源 DBC：{dbcName}（目标 ECU：{targetNode}） */");
            sb.AppendLine($"#ifndef {guard}");
            sb.AppendLine($"#define {guard}");
            sb.AppendLine();
            sb.AppendLine("#include <stdint.h>");
            if (anyE2E)
            {
                sb.AppendLine("#include <stdbool.h>");
                sb.AppendLine("#include <stddef.h>");
            }
            if (needsIntegerPhysical)
                sb.AppendLine("#include <math.h>");
            if (needsFloatMemcpy)
                sb.AppendLine("#include <string.h>");
            sb.AppendLine();

            if (anyE2E)
            {
                sb.AppendLine("typedef uint8_t (*dbc_e2e_crc_fn_t)(const uint8_t* data, size_t len, uint32_t can_id);");
                sb.AppendLine();
            }

            if (needsIntegerPhysical)
            {
                sb.AppendLine($"static inline double {roundHelper}(double value) {{");
                sb.AppendLine("    double lower = floor(value);");
                sb.AppendLine("    double fraction = value - lower;");
                sb.AppendLine("    if (fraction < 0.5) return lower;");
                sb.AppendLine("    if (fraction > 0.5) return lower + 1.0;");
                sb.AppendLine("    return fmod(lower, 2.0) == 0.0 ? lower : lower + 1.0;");
                sb.AppendLine("}");
                sb.AppendLine();
            }

            foreach (var message in messages)
                GenerateMessage(sb, message, options, roundHelper);

            sb.AppendLine($"#endif /* {guard} */");
            return sb.ToString();
        }

        private static void GenerateMessage(StringBuilder sb, MessageSymbols symbols, CGeneratorOptions options,
            string roundHelper)
        {
            Message message = symbols.Source;
            string msg = symbols.Identifier;
            string macro = msg.ToUpperInvariant();
            var orderedSignals = OrderSignalsForMultiplexing(message);

            string directionSuffix = options.TargetNode == null
                ? string.Empty
                : $", Direction: {(symbols.EmitPack && symbols.EmitUnpack ? "TX/RX" : symbols.EmitPack ? "TX" : "RX")}";
            sb.AppendLine($"/* ===== {message.Name} (ID {DiffFormat.Hex(message.ID)}, DLC {message.DLC}{directionSuffix}) ===== */");
            sb.AppendLine($"#define {macro}_ID  {DiffFormat.Hex(message.ID)}u");
            sb.AppendLine($"#define {macro}_IS_EXTENDED {(message.IsExtID ? 1 : 0)}");
            sb.AppendLine($"#define {macro}_DLC {message.DLC}");
            sb.AppendLine();

            if (options.IncludeValueTableEnums)
                GenerateValueTableMacros(sb, macro, message, symbols);

            sb.AppendLine("typedef struct {");
            foreach (var signal in message.Signals)
                sb.AppendLine($"    {RawType(signal)} {symbols.SignalIdentifiers[signal]};");
            sb.AppendLine($"}} {msg}_t;");
            sb.AppendLine();

            if (options.IncludeInitHelpers)
                GenerateInitHelper(sb, msg, message, symbols);

            if (symbols.EmitUnpack)
            {
                sb.AppendLine($"static inline void {msg}_unpack({msg}_t* out, const uint8_t* data) {{");
                sb.AppendLine("    (void)out;");
                sb.AppendLine("    (void)data;");
                sb.AppendLine($"    *out = ({msg}_t){{0}};");
                foreach (var signal in orderedSignals)
                {
                    string? condition = BuildMuxCondition(message, symbols, signal, "out->");
                    GenerateConditional(sb, condition, () => GenerateUnpackSignal(sb, message, symbols, signal, condition == null ? 4 : 8));
                }
                sb.AppendLine("}");
                sb.AppendLine();
            }

            if (symbols.EmitPack)
            {
                sb.AppendLine($"static inline void {msg}_pack(uint8_t* data, const {msg}_t* in) {{");
                sb.AppendLine("    (void)in;");
                sb.AppendLine($"    for (int _i = 0; _i < {message.DLC}; _i++) data[_i] = 0;");
                foreach (var signal in orderedSignals)
                {
                    string? condition = BuildMuxCondition(message, symbols, signal, "in->");
                    GenerateConditional(sb, condition, () => GeneratePackSignal(sb, message, symbols, signal, condition == null ? 4 : 8));
                }
                sb.AppendLine("}");
                sb.AppendLine();
            }

            if (options.IncludeE2EHooks)
            {
                E2ESignalPair e2e = DetectE2E(message);
                if (e2e.HasAny)
                    GenerateE2EHelpers(sb, msg, macro, message, symbols, e2e);
            }

            if (options.IncludePhysical)
            {
                foreach (var signal in message.Signals)
                    GeneratePhysical(sb, msg, symbols.SignalIdentifiers[signal], signal, roundHelper);
            }
            sb.AppendLine();
        }

        private static void GenerateValueTableMacros(
            StringBuilder sb,
            string msgMacro,
            Message message,
            MessageSymbols symbols)
        {
            bool wroteAny = false;
            foreach (Signal signal in message.Signals)
            {
                if (signal.ValueTableMap == null || signal.ValueTableMap.Count == 0) continue;
                string sigMacro = symbols.SignalIdentifiers[signal].ToUpperInvariant();
                var enumNames = new NameAllocator(StringComparer.OrdinalIgnoreCase);

                foreach (var kvp in signal.ValueTableMap.OrderBy(p => p.Key))
                {
                    string enumToken = enumNames.Allocate(kvp.Value).ToUpperInvariant();
                    string literal = kvp.Key < 0
                        ? $"({kvp.Key.ToString(CultureInfo.InvariantCulture)})"
                        : $"{kvp.Key.ToString(CultureInfo.InvariantCulture)}u";
                    sb.AppendLine($"#define {msgMacro}_{sigMacro}_{enumToken} {literal}");
                    wroteAny = true;
                }
            }
            if (wroteAny) sb.AppendLine();
        }

        private static void GenerateInitHelper(
            StringBuilder sb,
            string msg,
            Message message,
            MessageSymbols symbols)
        {
            sb.AppendLine($"static inline void {msg}_init({msg}_t* msg) {{");
            sb.AppendLine($"    *msg = ({msg}_t){{0}};");
            foreach (Signal signal in message.Signals)
            {
                if (!DbcPropertyHelper.TryGetStartValueRaw(signal, out double rawStart) || rawStart == 0)
                    continue;
                string field = symbols.SignalIdentifiers[signal];
                string rawType = RawType(signal);
                string valueLiteral = signal.ValueType switch
                {
                    DbcValueType.IEEEFloat => $"({rawType})0x{BitConverter.SingleToUInt32Bits((float)rawStart):X8}u",
                    DbcValueType.IEEEDouble => $"({rawType})0x{BitConverter.DoubleToUInt64Bits(rawStart):X16}ull",
                    DbcValueType.Signed => $"({rawType}){Math.Round(rawStart, MidpointRounding.AwayFromZero).ToString(CultureInfo.InvariantCulture)}",
                    _ => $"({rawType}){Math.Max(0, Math.Round(rawStart, MidpointRounding.AwayFromZero)).ToString(CultureInfo.InvariantCulture)}u",
                };
                sb.AppendLine($"    msg->{field} = {valueLiteral};");
            }
            sb.AppendLine("}");
            sb.AppendLine();
        }

        private static void GenerateE2EHelpers(
            StringBuilder sb,
            string msg,
            string macro,
            Message message,
            MessageSymbols symbols,
            E2ESignalPair e2e)
        {
            if (e2e.CounterSignal != null)
            {
                ulong mask = e2e.CounterSignal.Length == 64 ? ulong.MaxValue : (1UL << e2e.CounterSignal.Length) - 1UL;
                sb.AppendLine($"#define {macro}_E2E_COUNTER_MASK 0x{mask:X}u");
            }

            if (symbols.EmitPack)
            {
                sb.AppendLine($"static inline void {msg}_pack_e2e(uint8_t* data, {msg}_t* in, dbc_e2e_crc_fn_t crc_fn) {{");
                sb.AppendLine($"    {msg}_pack(data, in);");
                if (e2e.CrcSignal != null)
                {
                    string crcField = symbols.SignalIdentifiers[e2e.CrcSignal];
                    string crcType = RawType(e2e.CrcSignal);
                    sb.AppendLine("    if (crc_fn != NULL) {");
                    sb.AppendLine($"        in->{crcField} = ({crcType})crc_fn(data, {macro}_DLC, {macro}_ID);");
                    sb.AppendLine($"        {msg}_pack(data, in);");
                    sb.AppendLine("    }");
                }
                else
                {
                    sb.AppendLine("    (void)crc_fn;");
                }
                sb.AppendLine("}");
                sb.AppendLine();
            }

            if (symbols.EmitUnpack)
            {
                sb.AppendLine($"static inline bool {msg}_unpack_e2e({msg}_t* out, const uint8_t* data, dbc_e2e_crc_fn_t crc_fn) {{");
                sb.AppendLine($"    {msg}_unpack(out, data);");
                if (e2e.CrcSignal != null)
                {
                    string crcField = symbols.SignalIdentifiers[e2e.CrcSignal];
                    string crcType = RawType(e2e.CrcSignal);
                    sb.AppendLine("    if (crc_fn != NULL) {");
                    sb.AppendLine($"        return out->{crcField} == ({crcType})crc_fn(data, {macro}_DLC, {macro}_ID);");
                    sb.AppendLine("    }");
                }
                else
                {
                    sb.AppendLine("    (void)crc_fn;");
                }
                sb.AppendLine("    return true;");
                sb.AppendLine("}");
                sb.AppendLine();
            }
        }

        private static E2ESignalPair DetectE2E(Message message)
        {
            Signal? crc = message.Signals.FirstOrDefault(s =>
                s.Name.Contains("crc", StringComparison.OrdinalIgnoreCase)
                || s.Name.Contains("checksum", StringComparison.OrdinalIgnoreCase));
            Signal? counter = message.Signals.FirstOrDefault(s =>
                s.Name.Contains("alive", StringComparison.OrdinalIgnoreCase)
                || s.Name.Contains("counter", StringComparison.OrdinalIgnoreCase)
                || s.Name.Contains("rolling", StringComparison.OrdinalIgnoreCase));
            return new E2ESignalPair(crc, counter);
        }

        private static void GenerateConditional(StringBuilder sb, string? condition, Action body)
        {
            if (condition == null)
            {
                body();
                return;
            }

            sb.AppendLine($"    if ({condition}) {{");
            body();
            sb.AppendLine("    }");
        }

        private static void GenerateUnpackSignal(StringBuilder sb, Message message, MessageSymbols symbols,
            Signal signal, int indent)
        {
            string pad = new(' ', indent);
            string field = symbols.SignalIdentifiers[signal];
            var bits = BitLayout.GetOccupiedBits(signal, message.DLC);
            string unsignedType = UnsignedType(signal.Length);

            sb.AppendLine($"{pad}{{ /* {signal.Name} */");
            sb.AppendLine($"{pad}    {unsignedType} _raw = 0;");
            for (int bitIndex = 0; bitIndex < bits.Count; bitIndex++)
            {
                int absoluteBit = bits[bitIndex];
                if (absoluteBit < 0 || absoluteBit / 8 >= message.DLC) continue;
                int byteIndex = absoluteBit / 8;
                int bitInByte = absoluteBit % 8;
                sb.AppendLine($"{pad}    _raw |= ({unsignedType})((data[{byteIndex}] >> {bitInByte}) & 0x1u) << {bitIndex};");
            }
            if (signal.ValueType == DbcValueType.Signed && signal.Length < BitWidth(signal.Length))
            {
                sb.AppendLine($"{pad}    if (_raw & ((({unsignedType})1) << {signal.Length - 1}))");
                sb.AppendLine($"{pad}        _raw |= (({unsignedType})~(({unsignedType})0)) << {signal.Length};");
            }
            sb.AppendLine($"{pad}    out->{field} = ({RawType(signal)})_raw;");
            sb.AppendLine($"{pad}}}");
        }

        private static void GeneratePackSignal(StringBuilder sb, Message message, MessageSymbols symbols,
            Signal signal, int indent)
        {
            string pad = new(' ', indent);
            string field = symbols.SignalIdentifiers[signal];
            var bits = BitLayout.GetOccupiedBits(signal, message.DLC);
            string unsignedType = UnsignedType(signal.Length);

            sb.AppendLine($"{pad}{{ /* {signal.Name} */");
            sb.AppendLine($"{pad}    {unsignedType} _raw = ({unsignedType})in->{field};");
            for (int bitIndex = 0; bitIndex < bits.Count; bitIndex++)
            {
                int absoluteBit = bits[bitIndex];
                if (absoluteBit < 0 || absoluteBit / 8 >= message.DLC) continue;
                int byteIndex = absoluteBit / 8;
                int bitInByte = absoluteBit % 8;
                sb.AppendLine($"{pad}    data[{byteIndex}] |= (uint8_t)(((_raw >> {bitIndex}) & 0x1u) << {bitInByte});");
            }
            sb.AppendLine($"{pad}}}");
        }

        private static void GeneratePhysical(StringBuilder sb, string msg, string sig, Signal signal,
            string roundHelper)
        {
            string factor = Num(signal.Factor);
            string offset = Num(signal.Offset);
            string rawType = RawType(signal);

            if (signal.ValueType == DbcValueType.IEEEFloat)
            {
                sb.AppendLine($"static inline double {msg}_{sig}_decode({rawType} raw) {{ float value; memcpy(&value, &raw, sizeof(value)); return (double)value * {factor} + {offset}; }}");
                sb.AppendLine($"static inline {rawType} {msg}_{sig}_encode(double phys) {{ float value = (float)((phys - {offset}) / {factor}); {rawType} raw; memcpy(&raw, &value, sizeof(raw)); return raw; }}");
                return;
            }

            if (signal.ValueType == DbcValueType.IEEEDouble)
            {
                sb.AppendLine($"static inline double {msg}_{sig}_decode({rawType} raw) {{ double value; memcpy(&value, &raw, sizeof(value)); return value * {factor} + {offset}; }}");
                sb.AppendLine($"static inline {rawType} {msg}_{sig}_encode(double phys) {{ double value = (phys - {offset}) / {factor}; {rawType} raw; memcpy(&raw, &value, sizeof(raw)); return raw; }}");
                return;
            }

            (string min, string max) = IntegerRawLimits(signal);
            sb.AppendLine($"static inline double {msg}_{sig}_decode({rawType} raw) {{ return (double)raw * {factor} + {offset}; }}");
            sb.AppendLine($"static inline {rawType} {msg}_{sig}_encode(double phys) {{");
            sb.AppendLine($"    double raw = {roundHelper}((phys - {offset}) / {factor});");
            sb.AppendLine($"    if (isnan(raw)) return ({rawType})0;");
            sb.AppendLine($"    if (raw <= (double){min}) return ({rawType}){min};");
            sb.AppendLine($"    if (raw >= (double){max}) return ({rawType}){max};");
            sb.AppendLine($"    return ({rawType})raw;");
            sb.AppendLine("}");
        }

        private static (string Min, string Max) IntegerRawLimits(Signal signal)
        {
            if (signal.ValueType == DbcValueType.Signed)
            {
                if (signal.Length == 64) return ("INT64_MIN", "INT64_MAX");
                long magnitude = 1L << (signal.Length - 1);
                return ((-magnitude).ToString(CultureInfo.InvariantCulture),
                    (magnitude - 1).ToString(CultureInfo.InvariantCulture));
            }

            if (signal.Length == 64) return ("0", "UINT64_MAX");
            ulong maximum = (1UL << signal.Length) - 1;
            return ("0", maximum.ToString(CultureInfo.InvariantCulture) + "u");
        }

        private static List<Signal> OrderSignalsForMultiplexing(Message message)
        {
            return message.Signals
                .OrderBy(signal => string.Equals(signal.Multiplexing, "M", StringComparison.Ordinal) ? 0
                    : IsMultiplexed(signal) ? 2 : 1)
                .ToList();
        }

        private static string? BuildMuxCondition(Message message, MessageSymbols symbols, Signal signal, string access)
        {
            if (!IsMultiplexed(signal)) return null;

            if (signal.MultiplexRanges.Count > 0)
            {
                var groups = new List<string>();
                foreach (var rangeSet in signal.MultiplexRanges)
                {
                    var selector = message.Signals.Single(s =>
                        string.Equals(s.Name, rangeSet.MultiplexorSignalName, StringComparison.Ordinal));
                    string field = symbols.SignalIdentifiers[selector];
                    string ranges = string.Join(" || ", rangeSet.Ranges.Select(range => range.From == range.To
                        ? $"{access}{field} == {range.From}"
                        : $"({access}{field} >= {range.From} && {access}{field} <= {range.To})"));
                    groups.Add($"({ranges})");
                }
                return string.Join(" && ", groups);
            }

            var classicSelectors = message.Signals
                .Where(s => string.Equals(s.Multiplexing, "M", StringComparison.Ordinal))
                .ToList();
            Signal classicSelector = classicSelectors.Single();
            int group = int.Parse(signal.Multiplexing[1..], CultureInfo.InvariantCulture);
            return $"{access}{symbols.SignalIdentifiers[classicSelector]} == {group}";
        }

        private static bool IsMultiplexed(Signal signal) =>
            MultiplexingSemantics.TryParse(signal.Multiplexing, out MultiplexingDescriptor descriptor)
            && descriptor.IsMultiplexed;

        private static void ValidateSignals(Dbc dbc, bool includePhysical)
        {
            foreach (var message in dbc.Messages)
            {
                if (message.DLC == 0 || message.Name == "VECTOR__INDEPENDENT_SIG_MSG") continue;

                MultiplexingValidationIssue? muxIssue = MultiplexingSemantics.ValidateMessage(message).FirstOrDefault();
                if (muxIssue != null)
                    throw new NotSupportedException(
                        $"报文 {message.Name} 的多路复用定义无效：{muxIssue.SignalName} {muxIssue.Detail}");

                var selectors = message.Signals
                    .Where(s => string.Equals(s.Multiplexing, "M", StringComparison.Ordinal))
                    .ToDictionary(s => s.Name, StringComparer.Ordinal);

                foreach (var signal in message.Signals)
                {
                    if (signal.Length is < 1 or > 64)
                        throw new NotSupportedException($"信号 {message.Name}.{signal.Name} 的位长 {signal.Length} 不受 C 生成器支持");
                    if (BitLayout.IsOutOfBounds(signal, message.DLC))
                        throw new NotSupportedException($"信号 {message.Name}.{signal.Name} 超出报文 DLC={message.DLC}，已拒绝生成截断代码");
                    if (signal.ValueType == DbcValueType.IEEEFloat && signal.Length != 32)
                        throw new NotSupportedException($"IEEEFloat 信号 {message.Name}.{signal.Name} 必须为 32 位");
                    if (signal.ValueType == DbcValueType.IEEEDouble && signal.Length != 64)
                        throw new NotSupportedException($"IEEEDouble 信号 {message.Name}.{signal.Name} 必须为 64 位");
                    if (includePhysical && (!double.IsFinite(signal.Factor) || signal.Factor == 0))
                        throw new NotSupportedException($"信号 {message.Name}.{signal.Name} 的 Factor 必须是非零有限数");
                    if (includePhysical && !double.IsFinite(signal.Offset))
                        throw new NotSupportedException($"信号 {message.Name}.{signal.Name} 的 Offset 必须是有限数");

                    string mux = signal.Multiplexing ?? string.Empty;
                    if (!MultiplexingSemantics.TryParse(mux, out MultiplexingDescriptor descriptor))
                        throw new NotSupportedException(
                            $"信号 {message.Name}.{signal.Name} 的多路复用标记 {mux} 无法生成");
                    if (descriptor.IsMultiplexed && descriptor.IsMultiplexor)
                        throw new NotSupportedException($"嵌套多路复用信号 {message.Name}.{signal.Name}（{mux}）暂不支持");
                    if (!descriptor.IsMultiplexed) continue;

                    if (signal.MultiplexRanges.Count == 0)
                    {
                        if (selectors.Count != 1)
                            throw new NotSupportedException($"经典多路复用信号 {message.Name}.{signal.Name} 需要且只能有一个 M 选择器");
                        continue;
                    }

                    foreach (var rangeSet in signal.MultiplexRanges)
                    {
                        if (!selectors.ContainsKey(rangeSet.MultiplexorSignalName))
                            throw new NotSupportedException($"信号 {message.Name}.{signal.Name} 引用了不存在的多路复用选择器 {rangeSet.MultiplexorSignalName}");
                        if (rangeSet.Ranges.Count == 0 || rangeSet.Ranges.Any(r => r.From > r.To))
                            throw new NotSupportedException($"信号 {message.Name}.{signal.Name} 的多路复用范围无效");
                        if (rangeSet.Ranges.Any(r => r.From < 0 || r.To < 0))
                            throw new NotSupportedException(
                                $"信号 {message.Name}.{signal.Name} 的多路复用范围必须是非负整数");
                    }
                }
            }
        }

        private static List<MessageSymbols> BuildSymbols(Dbc dbc, string? targetNode)
        {
            var messageNames = new NameAllocator(StringComparer.OrdinalIgnoreCase);
            var result = new List<MessageSymbols>();
            foreach (var message in dbc.Messages)
            {
                if (message.DLC == 0 || message.Name == "VECTOR__INDEPENDENT_SIG_MSG") continue;

                bool emitPack = true;
                bool emitUnpack = true;
                if (targetNode != null)
                {
                    emitPack = string.Equals(message.Transmitter, targetNode, StringComparison.Ordinal)
                        || (message.AdditionalTransmitters?.Contains(targetNode, StringComparer.Ordinal) ?? false);
                    emitUnpack = message.Signals.Any(s =>
                        s.Receiver?.Contains(targetNode, StringComparer.Ordinal) ?? false);
                    if (!emitPack && !emitUnpack) continue;
                }

                var signalNames = new NameAllocator(StringComparer.Ordinal);
                var fields = new Dictionary<Signal, string>();
                foreach (var signal in message.Signals)
                    fields.Add(signal, signalNames.Allocate(signal.Name));
                result.Add(new MessageSymbols(message, messageNames.Allocate(message.Name), fields, emitPack, emitUnpack));
            }
            return result;
        }

        private static string BuildIncludeGuard(string dbcName, string? targetNode)
        {
            string stem = Path.GetFileNameWithoutExtension(dbcName ?? string.Empty);
            string identifier = Sanitize(stem).ToUpperInvariant();
            if (identifier == "UNNAMED") identifier = "GEN";
            string nodePart = targetNode == null ? string.Empty : "_" + Sanitize(targetNode).ToUpperInvariant();
            string hashKey = targetNode == null
                ? Path.GetFileName(dbcName ?? string.Empty)
                : $"{Path.GetFileName(dbcName ?? string.Empty)}:{targetNode}";
            return $"DBC_WORKBENCH_{identifier}{nodePart}_{StableHash(hashKey):X8}_H";
        }

        private static uint StableHash(string? value)
        {
            uint hash = 2166136261;
            foreach (byte item in Encoding.UTF8.GetBytes(value ?? string.Empty))
            {
                hash ^= item;
                hash *= 16777619;
            }
            return hash;
        }

        private static int BitWidth(int length) => length <= 8 ? 8 : length <= 16 ? 16 : length <= 32 ? 32 : 64;
        private static string UnsignedType(int length) => $"uint{BitWidth(length)}_t";

        private static string RawType(Signal signal)
        {
            int width = BitWidth(signal.Length);
            return signal.ValueType == DbcValueType.Signed ? $"int{width}_t" : $"uint{width}_t";
        }

        private static string Sanitize(string? name)
        {
            if (string.IsNullOrEmpty(name)) return "unnamed";
            var sb = new StringBuilder(name.Length);
            foreach (char character in name)
                sb.Append(((character is >= 'A' and <= 'Z') || (character is >= 'a' and <= 'z')
                    || (character is >= '0' and <= '9') || character == '_') ? character : '_');

            string result = sb.ToString();
            if (result.Length == 0) result = "unnamed";
            if (char.IsDigit(result[0])) result = "dbc_" + result;
            if (result.StartsWith("__", StringComparison.Ordinal)
                || (result.Length > 1 && result[0] == '_' && char.IsUpper(result[1])))
                result = "dbc" + result;
            if (CKeywords.Contains(result)) result += "_value";
            return result;
        }

        private static string Num(double value)
        {
            string text = value.ToString("R", CultureInfo.InvariantCulture);
            return text.Contains('.') || text.Contains('E') || text.Contains('e') ? text : text + ".0";
        }

        private sealed record MessageSymbols(
            Message Source,
            string Identifier,
            Dictionary<Signal, string> SignalIdentifiers,
            bool EmitPack,
            bool EmitUnpack);

        private sealed record E2ESignalPair(Signal? CrcSignal, Signal? CounterSignal)
        {
            public bool HasAny => CrcSignal != null || CounterSignal != null;
        }

        private sealed class NameAllocator
        {
            private readonly HashSet<string> _used;

            public NameAllocator(StringComparer comparer)
            {
                _used = new HashSet<string>(comparer);
            }

            public string Allocate(string? source)
            {
                string root = Sanitize(source);
                string candidate = root;
                int suffix = 2;
                while (!_used.Add(candidate))
                    candidate = $"{root}_{suffix++}";
                return candidate;
            }
        }
    }
}
