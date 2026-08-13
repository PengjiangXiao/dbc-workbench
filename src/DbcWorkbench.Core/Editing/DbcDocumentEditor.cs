using DbcWorkbench.Core.Checks;
using DbcWorkbench.Core.Multiplexing;
using EasyDbc.Models;

namespace DbcWorkbench.Core.Editing
{
    public sealed record DbcMessageDefinition
    {
        public uint Id { get; init; }
        public bool IsExtended { get; init; }
        public string Name { get; init; } = string.Empty;
        public ushort Dlc { get; init; } = 8;
        public string Transmitter { get; init; } = "ECU";
        public IReadOnlyList<string> AdditionalTransmitters { get; init; } = Array.Empty<string>();
        public string Comment { get; init; } = string.Empty;
    }

    public sealed record DbcSignalDefinition
    {
        public string Name { get; init; } = string.Empty;
        public ushort StartBit { get; init; }
        public ushort Length { get; init; } = 8;
        public byte ByteOrder { get; init; } = 1;
        public DbcValueType ValueType { get; init; } = DbcValueType.Unsigned;
        public double Factor { get; init; } = 1;
        public double Offset { get; init; }
        public double Minimum { get; init; }
        public double Maximum { get; init; } = 255;
        public string Unit { get; init; } = string.Empty;
        public IReadOnlyList<string> Receivers { get; init; } = Array.Empty<string>();
        public IReadOnlyDictionary<int, string> ValueTable { get; init; } = new Dictionary<int, string>();
        public string Comment { get; init; } = string.Empty;
        public string Multiplexing { get; init; } = string.Empty;
        public IReadOnlyList<SignalMultiplexRange> MultiplexRanges { get; init; } = Array.Empty<SignalMultiplexRange>();
    }

    /// <summary>Creates revised DBC documents without mutating the source aggregate.</summary>
    public static class DbcDocumentEditor
    {
        public static Dbc CreateNew(string defaultNodeName = "ECU")
        {
            ValidateIdentifier(defaultNodeName, "节点名称");
            return new Dbc(
                new[] { new Node { Name = defaultNodeName, Comment = string.Empty } },
                Array.Empty<Message>(),
                Array.Empty<EnvironmentVariable>(),
                Array.Empty<CustomProperty>());
        }

        public static Dbc AddMessage(Dbc document, DbcMessageDefinition definition)
        {
            ArgumentNullException.ThrowIfNull(document);
            ArgumentNullException.ThrowIfNull(definition);
            ValidateIdentifier(definition.Name, "报文名称");
            ValidateMessageId(definition.Id, definition.IsExtended);
            if (definition.Dlc is < 1 or > 64)
                throw new ArgumentOutOfRangeException(nameof(definition.Dlc), "DLC 必须在 1..64 之间");

            var nodes = document.Nodes.ToList();
            var nodeNames = nodes.Select(node => node.Name).ToHashSet(StringComparer.Ordinal);
            if (!nodeNames.Contains(definition.Transmitter) && definition.Transmitter != "Vector__XXX")
                throw new ArgumentException($"发送节点 {definition.Transmitter} 未在当前 DBC 中声明", nameof(definition));
            foreach (string transmitter in definition.AdditionalTransmitters)
                if (!nodeNames.Contains(transmitter) && transmitter != "Vector__XXX")
                    throw new ArgumentException($"附加发送节点 {transmitter} 未在当前 DBC 中声明", nameof(definition));

            var messages = document.Messages.ToList();
            if (messages.Any(message => message.ID == definition.Id
                && message.IsExtID == definition.IsExtended))
                throw new ArgumentException(
                    $"{(definition.IsExtended ? "扩展" : "标准")}报文 ID 0x{definition.Id:X} 重复",
                    nameof(definition));
            if (messages.Any(message => string.Equals(message.Name, definition.Name, StringComparison.Ordinal)))
                throw new ArgumentException($"报文名称 {definition.Name} 重复", nameof(definition));

            messages.Add(new Message
            {
                ID = definition.Id,
                IsExtID = definition.IsExtended,
                Name = definition.Name,
                DLC = definition.Dlc,
                Transmitter = definition.Transmitter,
                AdditionalTransmitters = definition.AdditionalTransmitters.ToArray(),
                Comment = definition.Comment,
            });
            return NewDocument(document, nodes, messages);
        }

        public static Dbc AddSignal(Dbc document, uint messageId, bool isExtended,
            DbcSignalDefinition definition)
        {
            ArgumentNullException.ThrowIfNull(document);
            ArgumentNullException.ThrowIfNull(definition);

            var sourceMessages = document.Messages.ToList();
            var sourceMessage = sourceMessages.SingleOrDefault(message =>
                message.ID == messageId && message.IsExtID == isExtended)
                ?? throw new KeyNotFoundException($"找不到报文 {(isExtended ? "扩展" : "标准")} 0x{messageId:X}");

            ValidateSignal(document, sourceMessage, definition);
            if (sourceMessage.Signals.Any(signal => string.Equals(signal.Name, definition.Name, StringComparison.Ordinal)))
                throw new ArgumentException($"信号名称 {definition.Name} 重复", nameof(definition));

            var revisedMessage = CloneMessage(sourceMessage);
            var signal = CreateSignal(definition, ResolveReceivers(document, definition.Receivers));
            signal.Parent = revisedMessage;
            revisedMessage.Signals.Add(signal);

            var revisedMessages = sourceMessages
                .Select(message => ReferenceEquals(message, sourceMessage) ? revisedMessage : message)
                .ToList();
            return NewDocument(document, document.Nodes.ToList(), revisedMessages);
        }

        private static void ValidateMessageId(uint id, bool isExtended)
        {
            uint maximum = isExtended ? 0x1FFFFFFFu : 0x7FFu;
            if (id > maximum)
                throw new ArgumentOutOfRangeException(nameof(id),
                    $"{(isExtended ? "扩展" : "标准")} CAN ID 必须在 0x0..0x{maximum:X} 之间");
        }

        private static void ValidateSignal(Dbc document, Message message, DbcSignalDefinition definition)
        {
            ValidateIdentifier(definition.Name, "信号名称");
            if (definition.Length is < 1 or > 64)
                throw new ArgumentOutOfRangeException(nameof(definition.Length), "信号位长必须在 1..64 之间");
            if (definition.ByteOrder is not 0 and not 1)
                throw new ArgumentOutOfRangeException(nameof(definition.ByteOrder), "字节序只能是 0(Motorola) 或 1(Intel)");
            if (!double.IsFinite(definition.Factor) || definition.Factor == 0)
                throw new ArgumentException("Factor 必须是非零有限数", nameof(definition));
            if (!double.IsFinite(definition.Offset)
                || !double.IsFinite(definition.Minimum)
                || !double.IsFinite(definition.Maximum))
                throw new ArgumentException("Offset/Minimum/Maximum 必须是有限数", nameof(definition));
            if (definition.Maximum < definition.Minimum)
                throw new ArgumentException("Maximum 不能小于 Minimum", nameof(definition));
            if (definition.ValueType == DbcValueType.IEEEFloat && definition.Length != 32)
                throw new ArgumentException("IEEEFloat 信号位长必须是 32", nameof(definition));
            if (definition.ValueType == DbcValueType.IEEEDouble && definition.Length != 64)
                throw new ArgumentException("IEEEDouble 信号位长必须是 64", nameof(definition));

            var layoutProbe = new Signal
            {
                StartBit = definition.StartBit,
                Length = definition.Length,
                ByteOrder = definition.ByteOrder,
            };
            if (BitLayout.IsOutOfBounds(layoutProbe, message.DLC))
                throw new ArgumentException($"信号 {definition.Name} 越界，超出报文 DLC={message.DLC}", nameof(definition));

            var nodeNames = document.Nodes.Select(node => node.Name).ToHashSet(StringComparer.Ordinal);
            foreach (string receiver in ResolveReceivers(document, definition.Receivers))
                if (!nodeNames.Contains(receiver) && receiver != "Vector__XXX")
                    throw new ArgumentException($"接收节点 {receiver} 未在当前 DBC 中声明", nameof(definition));

            ValidateMultiplexing(message, definition);
        }

        private static void ValidateMultiplexing(Message message, DbcSignalDefinition definition)
        {
            string mux = definition.Multiplexing ?? string.Empty;
            if (!MultiplexingSemantics.TryParse(mux, out MultiplexingDescriptor descriptor))
                throw new ArgumentException(
                    "多路复用标记只能为空、M、m<非负整数> 或 m<非负整数>M",
                    nameof(definition));
            if (definition.MultiplexRanges.Count > 0 && !descriptor.IsMultiplexed)
                throw new ArgumentException(
                    "带 MultiplexRanges 的信号必须使用 mN 或 mNM 标记",
                    nameof(definition));
            if (descriptor.IsRootMultiplexor && message.Signals.Any(signal =>
                MultiplexingSemantics.TryParse(signal.Multiplexing, out MultiplexingDescriptor existing)
                && existing.IsRootMultiplexor))
                throw new ArgumentException("一个报文只能有一个经典多路复用选择器 M", nameof(definition));
            if (descriptor.IsMultiplexed && definition.MultiplexRanges.Count == 0
                && !message.Signals.Any(signal =>
                    MultiplexingSemantics.TryParse(signal.Multiplexing, out MultiplexingDescriptor existing)
                    && existing.IsRootMultiplexor))
                throw new ArgumentException("添加多路复用分支前必须先添加选择器 M", nameof(definition));

            foreach (var rangeSet in definition.MultiplexRanges)
            {
                var selectors = message.Signals
                    .Where(signal => signal.Name == rangeSet.MultiplexorSignalName)
                    .ToList();
                if (selectors.Count == 0)
                    throw new ArgumentException($"多路复用选择器 {rangeSet.MultiplexorSignalName} 不存在", nameof(definition));
                if (selectors.Count != 1)
                    throw new ArgumentException($"多路复用选择器 {rangeSet.MultiplexorSignalName} 不唯一", nameof(definition));
                if (!MultiplexingSemantics.TryParse(selectors[0].Multiplexing, out MultiplexingDescriptor selector)
                    || !selector.IsMultiplexor)
                    throw new ArgumentException(
                        $"信号 {rangeSet.MultiplexorSignalName} 不是选择器",
                        nameof(definition));
                if (rangeSet.Ranges.Count == 0 || rangeSet.Ranges.Any(range => range.From > range.To))
                    throw new ArgumentException("多路复用范围无效：起点不能大于终点", nameof(definition));
                if (rangeSet.Ranges.Any(range => range.From < 0 || range.To < 0))
                    throw new ArgumentException("多路复用范围必须是非负整数", nameof(definition));
            }
        }

        private static Message CloneMessage(Message source)
        {
            var clone = new Message
            {
                ID = source.ID,
                IsExtID = source.IsExtID,
                Name = source.Name,
                DLC = source.DLC,
                Transmitter = source.Transmitter,
                AdditionalTransmitters = source.AdditionalTransmitters?.ToArray() ?? Array.Empty<string>(),
                Comment = source.Comment,
                SignalGroups = source.SignalGroups.Select(group =>
                    new SignalGroup(group.Name, group.Repetitions, group.SignalNames)).ToList(),
                CustomProperties = new Dictionary<string, CustomProperty>(source.CustomProperties),
            };
            foreach (var sourceSignal in source.Signals)
            {
                var signal = CloneSignal(sourceSignal);
                signal.Parent = clone;
                clone.Signals.Add(signal);
            }
            return clone;
        }

        private static Signal CreateSignal(DbcSignalDefinition definition, IReadOnlyList<string> receivers)
        {
            return new Signal
            {
                Name = definition.Name,
                StartBit = definition.StartBit,
                Length = definition.Length,
                ByteOrder = definition.ByteOrder,
                ValueType = definition.ValueType,
                Factor = definition.Factor,
                Offset = definition.Offset,
                Minimum = definition.Minimum,
                Maximum = definition.Maximum,
                Unit = definition.Unit,
                Receiver = receivers.ToArray(),
                ValueTableMap = new Dictionary<int, string>(definition.ValueTable),
                Comment = definition.Comment,
                Multiplexing = definition.Multiplexing,
                MultiplexRanges = definition.MultiplexRanges.Select(range => new SignalMultiplexRange(
                    range.MultiplexorSignalName, range.Ranges)).ToList(),
            };
        }

        private static Signal CloneSignal(Signal source)
        {
            var clone = new Signal
            {
                Name = source.Name,
                StartBit = source.StartBit,
                Length = source.Length,
                ByteOrder = source.ByteOrder,
                ValueType = source.ValueType,
                Factor = source.Factor,
                IsInteger = source.IsInteger,
                Offset = source.Offset,
                Minimum = source.Minimum,
                Maximum = source.Maximum,
                Unit = source.Unit,
                Receiver = source.Receiver?.ToArray() ?? Array.Empty<string>(),
                ValueTableMap = source.ValueTableMap == null
                    ? new Dictionary<int, string>()
                    : new Dictionary<int, string>(source.ValueTableMap),
                Comment = source.Comment,
                Multiplexing = source.Multiplexing,
                MultiplexRanges = source.MultiplexRanges.Select(range => new SignalMultiplexRange(
                    range.MultiplexorSignalName, range.Ranges)).ToList(),
            };
            foreach (var property in source.CustomProperties)
                clone.CustomProperties.Add(property.Key, property.Value);
            return clone;
        }

        private static IReadOnlyList<string> ResolveReceivers(Dbc document, IReadOnlyList<string> receivers)
        {
            if (receivers.Count > 0) return receivers;
            string? firstNode = document.Nodes.Select(node => node.Name).FirstOrDefault();
            return new[] { firstNode ?? "Vector__XXX" };
        }

        private static Dbc NewDocument(Dbc source, List<Node> nodes, List<Message> messages) =>
            new(nodes, messages, source.EnvironmentVariables.ToList(), source.GlobalProperties.ToList());

        private static void ValidateIdentifier(string? value, string label)
        {
            if (string.IsNullOrEmpty(value)
                || !(value[0] == '_' || value[0] is >= 'A' and <= 'Z' || value[0] is >= 'a' and <= 'z')
                || value.Skip(1).Any(character => character != '_'
                    && character is not (>= 'A' and <= 'Z')
                    && character is not (>= 'a' and <= 'z')
                    && character is not (>= '0' and <= '9')))
                throw new ArgumentException($"{label}必须是合法 DBC 标识符（ASCII 字母/数字/下划线，不能以数字开头）", label);
        }
    }
}
