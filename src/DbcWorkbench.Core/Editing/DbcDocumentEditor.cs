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
        public int? CycleTimeMs { get; init; }
        public string? FrameFormat { get; init; }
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
        public double? StartValueRaw { get; init; }
    }

    public sealed record DbcSignalGroupDefinition(
        string Name,
        int Repetitions,
        IReadOnlyList<string> SignalNames);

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

        public static Dbc AddNode(Dbc document, string name, string comment = "")
        {
            ArgumentNullException.ThrowIfNull(document);
            ValidateIdentifier(name, "节点名称");
            if (document.Nodes.Any(node => string.Equals(node.Name, name, StringComparison.Ordinal)))
                throw new ArgumentException($"节点名称 {name} 已存在", nameof(name));

            var nodes = CloneNodes(document.Nodes);
            var messages = CloneMessages(document.Messages);

            var newNode = new Node
            {
                Name = name,
                Comment = comment ?? string.Empty,
            };
            InheritNodeDefaults(nodes, newNode);
            nodes.Add(newNode);
            return NewDocument(document, nodes, messages);
        }

        public static Dbc UpdateNode(Dbc document, string existingName, string newName, string comment = "")
        {
            ArgumentNullException.ThrowIfNull(document);
            if (string.IsNullOrWhiteSpace(existingName))
                throw new ArgumentException("请选择要修改的节点", nameof(existingName));
            ValidateIdentifier(newName, "节点名称");

            var nodes = CloneNodes(document.Nodes);
            var target = nodes.SingleOrDefault(node => string.Equals(node.Name, existingName, StringComparison.Ordinal))
                ?? throw new KeyNotFoundException($"找不到节点 {existingName}");

            if (!string.Equals(existingName, newName, StringComparison.Ordinal)
                && nodes.Any(node => string.Equals(node.Name, newName, StringComparison.Ordinal)))
                throw new ArgumentException($"节点名称 {newName} 已存在", nameof(newName));

            var messages = CloneMessages(document.Messages);
            target.Name = newName;
            target.Comment = comment ?? string.Empty;

            if (!string.Equals(existingName, newName, StringComparison.Ordinal))
            {
                foreach (Message message in messages)
                {
                    if (string.Equals(message.Transmitter, existingName, StringComparison.Ordinal))
                        message.Transmitter = newName;

                    if (message.AdditionalTransmitters is { Length: > 0 })
                    {
                        message.AdditionalTransmitters = message.AdditionalTransmitters
                            .Select(tx => string.Equals(tx, existingName, StringComparison.Ordinal) ? newName : tx)
                            .ToArray();
                    }

                    foreach (Signal signal in message.Signals)
                    {
                        if (signal.Receiver is { Length: > 0 })
                        {
                            signal.Receiver = signal.Receiver
                                .Select(rx => string.Equals(rx, existingName, StringComparison.Ordinal) ? newName : rx)
                                .ToArray();
                        }
                    }
                }
            }

            return NewDocument(document, nodes, messages);
        }

        public static Dbc DeleteNode(Dbc document, string name)
        {
            ArgumentNullException.ThrowIfNull(document);
            if (string.IsNullOrWhiteSpace(name))
                throw new ArgumentException("请选择要删除的节点", nameof(name));

            var nodes = CloneNodes(document.Nodes);
            var target = nodes.SingleOrDefault(node => string.Equals(node.Name, name, StringComparison.Ordinal))
                ?? throw new KeyNotFoundException($"找不到节点 {name}");

            var references = new List<string>();
            foreach (Message message in document.Messages)
            {
                if (string.Equals(message.Transmitter, name, StringComparison.Ordinal)
                    || (message.AdditionalTransmitters?.Contains(name, StringComparer.Ordinal) ?? false))
                {
                    references.Add($"报文 {message.Name}");
                }

                foreach (Signal signal in message.Signals)
                {
                    if (signal.Receiver?.Contains(name, StringComparer.Ordinal) ?? false)
                        references.Add($"信号 {message.Name}.{signal.Name}");
                }
            }

            if (references.Count > 0)
            {
                string preview = string.Join("、", references.Take(4));
                string suffix = references.Count > 4 ? $" 等 {references.Count} 处" : string.Empty;
                throw new InvalidOperationException($"无法删除节点 {name}：正被 {preview}{suffix} 引用");
            }

            nodes.Remove(target);
            return NewDocument(document, nodes, CloneMessages(document.Messages));
        }

        public static Dbc AddMessage(Dbc document, DbcMessageDefinition definition)
        {
            ArgumentNullException.ThrowIfNull(document);
            ArgumentNullException.ThrowIfNull(definition);
            ValidateMessageDefinition(document, definition, excludingOriginal: null);

            var nodes = CloneNodes(document.Nodes);
            var messages = CloneMessages(document.Messages);

            var added = new Message
            {
                ID = definition.Id,
                IsExtID = definition.IsExtended,
                Name = definition.Name,
                DLC = definition.Dlc,
                Transmitter = definition.Transmitter,
                AdditionalTransmitters = NormalizeAdditionalTransmitters(definition.Transmitter, definition.AdditionalTransmitters),
                Comment = definition.Comment ?? string.Empty,
            };
            DbcPropertyHelper.InheritMessageDefaults(messages, added);
            messages.Add(added);

            ApplyMessageProperties(messages, added, definition);
            return NewDocument(document, nodes, messages);
        }

        public static Dbc UpdateMessage(
            Dbc document,
            uint originalId,
            bool originalIsExtended,
            DbcMessageDefinition definition)
        {
            ArgumentNullException.ThrowIfNull(document);
            ArgumentNullException.ThrowIfNull(definition);

            var nodes = CloneNodes(document.Nodes);
            var messages = CloneMessages(document.Messages);
            var target = messages.SingleOrDefault(message =>
                message.ID == originalId && message.IsExtID == originalIsExtended)
                ?? throw new KeyNotFoundException($"找不到报文 {(originalIsExtended ? "扩展" : "标准")} 0x{originalId:X}");

            ValidateMessageDefinition(document, definition, (originalId, originalIsExtended));

            foreach (Signal signal in target.Signals)
            {
                if (BitLayout.IsOutOfBounds(signal, definition.Dlc))
                {
                    throw new ArgumentException(
                        $"不能将 DLC 改为 {definition.Dlc}：信号 {signal.Name}（起始位 {signal.StartBit}，位长 {signal.Length}）将越界",
                        nameof(definition));
                }
            }

            target.ID = definition.Id;
            target.IsExtID = definition.IsExtended;
            target.Name = definition.Name;
            target.DLC = definition.Dlc;
            target.Transmitter = definition.Transmitter;
            target.AdditionalTransmitters = NormalizeAdditionalTransmitters(definition.Transmitter, definition.AdditionalTransmitters);
            target.Comment = definition.Comment ?? string.Empty;

            ApplyMessageProperties(messages, target, definition);
            return NewDocument(document, nodes, messages);
        }

        public static Dbc DeleteMessage(Dbc document, uint messageId, bool isExtended)
        {
            ArgumentNullException.ThrowIfNull(document);
            var nodes = CloneNodes(document.Nodes);
            var messages = CloneMessages(document.Messages);
            var target = messages.SingleOrDefault(message =>
                message.ID == messageId && message.IsExtID == isExtended)
                ?? throw new KeyNotFoundException($"找不到报文 {(isExtended ? "扩展" : "标准")} 0x{messageId:X}");

            messages.Remove(target);
            return NewDocument(document, nodes, messages);
        }

        public static Dbc DuplicateMessage(Dbc document, uint messageId, bool isExtended)
        {
            ArgumentNullException.ThrowIfNull(document);
            var nodes = CloneNodes(document.Nodes);
            var messages = CloneMessages(document.Messages);
            var source = messages.SingleOrDefault(message =>
                message.ID == messageId && message.IsExtID == isExtended)
                ?? throw new KeyNotFoundException($"找不到报文 {(isExtended ? "扩展" : "标准")} 0x{messageId:X}");

            uint maxId = source.IsExtID ? 0x1FFFFFFFu : 0x7FFu;
            uint nextId = source.ID;
            bool foundId = false;
            for (uint offset = 1; offset <= maxId + 1; offset++)
            {
                uint candidate = (uint)((source.ID + offset) % (maxId + 1));
                if (!messages.Any(m => m.ID == candidate && m.IsExtID == source.IsExtID))
                {
                    nextId = candidate;
                    foundId = true;
                    break;
                }
            }
            if (!foundId)
                throw new InvalidOperationException("当前帧类型下已无可用 CAN ID，无法复制报文");

            string nextName = GenerateUniqueName(
                $"{source.Name}_Copy",
                messages.Select(m => m.Name));

            Message copy = CloneMessage(source);
            copy.ID = nextId;
            copy.Name = nextName;
            messages.Add(copy);
            return NewDocument(document, nodes, messages);
        }

        public static Dbc AddSignal(Dbc document, uint messageId, bool isExtended,
            DbcSignalDefinition definition)
        {
            ArgumentNullException.ThrowIfNull(document);
            ArgumentNullException.ThrowIfNull(definition);

            var nodes = CloneNodes(document.Nodes);
            var messages = CloneMessages(document.Messages);
            var targetMessage = messages.SingleOrDefault(message =>
                message.ID == messageId && message.IsExtID == isExtended)
                ?? throw new KeyNotFoundException($"找不到报文 {(isExtended ? "扩展" : "标准")} 0x{messageId:X}");

            ValidateSignal(document, targetMessage, definition, excludingSignalName: null);
            if (targetMessage.Signals.Any(signal => string.Equals(signal.Name, definition.Name, StringComparison.Ordinal)))
                throw new ArgumentException($"信号名称 {definition.Name} 重复", nameof(definition));

            var signal = CreateSignal(definition, ResolveReceivers(document, definition.Receivers));
            signal.Parent = targetMessage;
            DbcPropertyHelper.InheritSignalDefaults(messages, signal);
            targetMessage.Signals.Add(signal);

            if (definition.StartValueRaw.HasValue)
                DbcPropertyHelper.SetSignalStartValueRaw(messages, signal, definition.StartValueRaw.Value);

            return NewDocument(document, nodes, messages);
        }

        public static Dbc UpdateSignal(
            Dbc document,
            uint messageId,
            bool isExtended,
            string originalSignalName,
            DbcSignalDefinition definition)
        {
            ArgumentNullException.ThrowIfNull(document);
            ArgumentNullException.ThrowIfNull(definition);

            var nodes = CloneNodes(document.Nodes);
            var messages = CloneMessages(document.Messages);
            var targetMessage = messages.SingleOrDefault(message =>
                message.ID == messageId && message.IsExtID == isExtended)
                ?? throw new KeyNotFoundException($"找不到报文 {(isExtended ? "扩展" : "标准")} 0x{messageId:X}");

            var existingSignal = targetMessage.Signals.SingleOrDefault(signal =>
                string.Equals(signal.Name, originalSignalName, StringComparison.Ordinal))
                ?? throw new KeyNotFoundException($"找不到信号 {originalSignalName}");

            ValidateSignal(document, targetMessage, definition, excludingSignalName: originalSignalName);
            if (!string.Equals(originalSignalName, definition.Name, StringComparison.Ordinal)
                && targetMessage.Signals.Any(signal => string.Equals(signal.Name, definition.Name, StringComparison.Ordinal)))
                throw new ArgumentException($"信号名称 {definition.Name} 重复", nameof(definition));

            IReadOnlyList<string> receivers = ResolveReceivers(document, definition.Receivers);
            existingSignal.Name = definition.Name;
            existingSignal.StartBit = definition.StartBit;
            existingSignal.Length = definition.Length;
            existingSignal.ByteOrder = definition.ByteOrder;
            existingSignal.ValueType = definition.ValueType;
            existingSignal.Factor = definition.Factor;
            existingSignal.Offset = definition.Offset;
            existingSignal.Minimum = definition.Minimum;
            existingSignal.Maximum = definition.Maximum;
            existingSignal.Unit = definition.Unit ?? string.Empty;
            existingSignal.Receiver = receivers.ToArray();
            existingSignal.ValueTableMap = new Dictionary<int, string>(definition.ValueTable);
            existingSignal.Comment = definition.Comment ?? string.Empty;
            existingSignal.Multiplexing = definition.Multiplexing ?? string.Empty;
            existingSignal.MultiplexRanges = definition.MultiplexRanges.Select(range =>
                new SignalMultiplexRange(range.MultiplexorSignalName, range.Ranges)).ToList();

            if (!string.Equals(originalSignalName, definition.Name, StringComparison.Ordinal))
            {
                CascadeSignalRename(targetMessage, originalSignalName, definition.Name);
            }

            if (definition.StartValueRaw.HasValue)
                DbcPropertyHelper.SetSignalStartValueRaw(messages, existingSignal, definition.StartValueRaw.Value);

            return NewDocument(document, nodes, messages);
        }

        public static Dbc DeleteSignal(Dbc document, uint messageId, bool isExtended, string signalName)
        {
            ArgumentNullException.ThrowIfNull(document);
            var nodes = CloneNodes(document.Nodes);
            var messages = CloneMessages(document.Messages);
            var targetMessage = messages.SingleOrDefault(message =>
                message.ID == messageId && message.IsExtID == isExtended)
                ?? throw new KeyNotFoundException($"找不到报文 {(isExtended ? "扩展" : "标准")} 0x{messageId:X}");

            var targetSignal = targetMessage.Signals.SingleOrDefault(signal =>
                string.Equals(signal.Name, signalName, StringComparison.Ordinal))
                ?? throw new KeyNotFoundException($"找不到信号 {signalName}");

            if (MultiplexingSemantics.TryParse(targetSignal.Multiplexing, out MultiplexingDescriptor descriptor)
                && descriptor.IsMultiplexor)
            {
                bool hasDependentClassic = descriptor.IsRootMultiplexor && targetMessage.Signals.Any(other =>
                    !ReferenceEquals(other, targetSignal)
                    && other.MultiplexRanges.Count == 0
                    && MultiplexingSemantics.TryParse(other.Multiplexing, out MultiplexingDescriptor otherDesc)
                    && otherDesc.IsMultiplexed);
                bool hasDependentExtended = targetMessage.Signals.Any(other =>
                    !ReferenceEquals(other, targetSignal)
                    && other.MultiplexRanges.Any(range =>
                        string.Equals(range.MultiplexorSignalName, signalName, StringComparison.Ordinal)));

                if (hasDependentClassic || hasDependentExtended)
                    throw new InvalidOperationException($"无法删除多路复用选择器 {signalName}：仍有分支信号依赖它");
            }

            targetMessage.Signals.Remove(targetSignal);
            for (int i = targetMessage.SignalGroups.Count - 1; i >= 0; i--)
            {
                SignalGroup group = targetMessage.SignalGroups[i];
                string[] remaining = (group.SignalNames ?? Array.Empty<string>())
                    .Where(name => !string.Equals(name, signalName, StringComparison.Ordinal))
                    .ToArray();
                if (remaining.Length == 0)
                    targetMessage.SignalGroups.RemoveAt(i);
                else
                    targetMessage.SignalGroups[i] = new SignalGroup(group.Name, group.Repetitions, remaining);
            }

            return NewDocument(document, nodes, messages);
        }

        public static Dbc DuplicateSignal(Dbc document, uint messageId, bool isExtended, string signalName)
        {
            ArgumentNullException.ThrowIfNull(document);
            var nodes = CloneNodes(document.Nodes);
            var messages = CloneMessages(document.Messages);
            var targetMessage = messages.SingleOrDefault(message =>
                message.ID == messageId && message.IsExtID == isExtended)
                ?? throw new KeyNotFoundException($"找不到报文 {(isExtended ? "扩展" : "标准")} 0x{messageId:X}");

            var source = targetMessage.Signals.SingleOrDefault(signal =>
                string.Equals(signal.Name, signalName, StringComparison.Ordinal))
                ?? throw new KeyNotFoundException($"找不到信号 {signalName}");

            Signal copy = CloneSignal(source);
            copy.Parent = targetMessage;
            copy.Name = GenerateUniqueName($"{source.Name}_Copy", targetMessage.Signals.Select(s => s.Name));

            if (MultiplexingSemantics.TryParse(copy.Multiplexing, out MultiplexingDescriptor desc)
                && desc.IsRootMultiplexor)
            {
                copy.Multiplexing = string.Empty;
            }

            ushort? freeStartBit = FindFirstNonOverlappingStartBit(targetMessage, copy);
            if (freeStartBit.HasValue)
                copy.StartBit = freeStartBit.Value;

            targetMessage.Signals.Add(copy);
            return NewDocument(document, nodes, messages);
        }

        public static Dbc AddSignalGroup(Dbc document, uint messageId, bool isExtended, DbcSignalGroupDefinition definition)
        {
            ArgumentNullException.ThrowIfNull(document);
            ArgumentNullException.ThrowIfNull(definition);
            ValidateSignalGroupDefinition(definition);

            var nodes = CloneNodes(document.Nodes);
            var messages = CloneMessages(document.Messages);
            var targetMessage = messages.SingleOrDefault(m => m.ID == messageId && m.IsExtID == isExtended)
                ?? throw new KeyNotFoundException($"找不到报文 {(isExtended ? "扩展" : "标准")} 0x{messageId:X}");

            if (targetMessage.SignalGroups.Any(g => string.Equals(g.Name, definition.Name, StringComparison.Ordinal)))
                throw new ArgumentException($"信号组名称 {definition.Name} 已存在", nameof(definition));

            string[] validatedSignals = ValidateGroupSignals(targetMessage, definition.SignalNames);
            targetMessage.SignalGroups.Add(new SignalGroup(definition.Name, definition.Repetitions, validatedSignals));
            return NewDocument(document, nodes, messages);
        }

        public static Dbc UpdateSignalGroup(
            Dbc document,
            uint messageId,
            bool isExtended,
            string originalGroupName,
            DbcSignalGroupDefinition definition)
        {
            ArgumentNullException.ThrowIfNull(document);
            ArgumentNullException.ThrowIfNull(definition);
            ValidateSignalGroupDefinition(definition);

            var nodes = CloneNodes(document.Nodes);
            var messages = CloneMessages(document.Messages);
            var targetMessage = messages.SingleOrDefault(m => m.ID == messageId && m.IsExtID == isExtended)
                ?? throw new KeyNotFoundException($"找不到报文 {(isExtended ? "扩展" : "标准")} 0x{messageId:X}");

            int idx = targetMessage.SignalGroups.FindIndex(g => string.Equals(g.Name, originalGroupName, StringComparison.Ordinal));
            if (idx < 0)
                throw new KeyNotFoundException($"找不到信号组 {originalGroupName}");

            if (!string.Equals(originalGroupName, definition.Name, StringComparison.Ordinal)
                && targetMessage.SignalGroups.Any(g => string.Equals(g.Name, definition.Name, StringComparison.Ordinal)))
                throw new ArgumentException($"信号组名称 {definition.Name} 已存在", nameof(definition));

            string[] validatedSignals = ValidateGroupSignals(targetMessage, definition.SignalNames);
            targetMessage.SignalGroups[idx] = new SignalGroup(definition.Name, definition.Repetitions, validatedSignals);
            return NewDocument(document, nodes, messages);
        }

        public static Dbc DeleteSignalGroup(Dbc document, uint messageId, bool isExtended, string groupName)
        {
            ArgumentNullException.ThrowIfNull(document);
            var nodes = CloneNodes(document.Nodes);
            var messages = CloneMessages(document.Messages);
            var targetMessage = messages.SingleOrDefault(m => m.ID == messageId && m.IsExtID == isExtended)
                ?? throw new KeyNotFoundException($"找不到报文 {(isExtended ? "扩展" : "标准")} 0x{messageId:X}");

            int removed = targetMessage.SignalGroups.RemoveAll(g => string.Equals(g.Name, groupName, StringComparison.Ordinal));
            if (removed == 0)
                throw new KeyNotFoundException($"找不到信号组 {groupName}");

            return NewDocument(document, nodes, messages);
        }

        public static Dbc SetCustomPropertyValue(
            Dbc document,
            DbcPropertyScope scope,
            string propertyName,
            string valueText,
            string? nodeName = null,
            uint? messageId = null,
            bool? isExtended = null,
            string? signalName = null)
        {
            ArgumentNullException.ThrowIfNull(document);
            var nodes = CloneNodes(document.Nodes);
            var messages = CloneMessages(document.Messages);
            var globals = document.GlobalProperties.Select(DbcPropertyHelper.CloneProperty).ToList();
            DbcPropertyHelper.SetPropertyValue(nodes, messages, globals, scope, propertyName, valueText, nodeName, messageId, isExtended, signalName);
            return new Dbc(nodes, messages, document.EnvironmentVariables.ToList(), globals);
        }

        public static Dbc AddCustomPropertyDefinition(
            Dbc document,
            DbcPropertyScope scope,
            DbcCustomPropertySpec spec)
        {
            ArgumentNullException.ThrowIfNull(document);
            ArgumentNullException.ThrowIfNull(spec);
            ValidateIdentifier(spec.Name, "属性名称");

            var nodes = CloneNodes(document.Nodes);
            var messages = CloneMessages(document.Messages);
            var globals = document.GlobalProperties.Select(DbcPropertyHelper.CloneProperty).ToList();
            DbcPropertyHelper.AddPropertyDefinition(nodes, messages, globals, scope, spec);
            return new Dbc(nodes, messages, document.EnvironmentVariables.ToList(), globals);
        }

        public static Dbc RemoveCustomPropertyDefinition(
            Dbc document,
            DbcPropertyScope scope,
            string propertyName)
        {
            ArgumentNullException.ThrowIfNull(document);
            var nodes = CloneNodes(document.Nodes);
            var messages = CloneMessages(document.Messages);
            var globals = document.GlobalProperties.Select(DbcPropertyHelper.CloneProperty).ToList();
            DbcPropertyHelper.RemovePropertyDefinition(nodes, messages, globals, scope, propertyName);
            return new Dbc(nodes, messages, document.EnvironmentVariables.ToList(), globals);
        }

        private static string[] NormalizeAdditionalTransmitters(string primaryTransmitter, IReadOnlyList<string>? extra)
        {
            if (extra == null || extra.Count == 0) return Array.Empty<string>();
            return extra
                .Where(n => !string.IsNullOrWhiteSpace(n))
                .Select(n => n.Trim())
                .Where(n => !string.Equals(n, primaryTransmitter, StringComparison.Ordinal))
                .Distinct(StringComparer.Ordinal)
                .ToArray();
        }

        private static void ValidateSignalGroupDefinition(DbcSignalGroupDefinition def)
        {
            ValidateIdentifier(def.Name, "信号组名称");
            if (def.Repetitions < 1)
                throw new ArgumentOutOfRangeException(nameof(def.Repetitions), "信号组重复次数必须 >= 1");
            if (def.SignalNames == null || def.SignalNames.Count == 0)
                throw new ArgumentException("信号组至少需要包含 1 个信号", nameof(def));
        }

        private static string[] ValidateGroupSignals(Message targetMessage, IReadOnlyList<string> signalNames)
        {
            var existing = targetMessage.Signals.Select(s => s.Name).ToHashSet(StringComparer.Ordinal);
            var result = new List<string>();
            foreach (string raw in signalNames)
            {
                string name = raw.Trim();
                if (string.IsNullOrEmpty(name)) continue;
                if (!existing.Contains(name))
                    throw new ArgumentException($"报文 {targetMessage.Name} 中不存在信号 {name}");
                if (!result.Contains(name, StringComparer.Ordinal))
                    result.Add(name);
            }
            if (result.Count == 0)
                throw new ArgumentException("信号组至少需要包含 1 个有效信号");
            return result.ToArray();
        }

        private static void ValidateMessageDefinition(
            Dbc document,
            DbcMessageDefinition definition,
            (uint Id, bool IsExtended)? excludingOriginal)
        {
            ValidateIdentifier(definition.Name, "报文名称");
            ValidateMessageId(definition.Id, definition.IsExtended);
            if (definition.Dlc is < 1 or > 64)
                throw new ArgumentOutOfRangeException(nameof(definition.Dlc), "DLC 必须在 1..64 之间");

            var nodeNames = document.Nodes.Select(node => node.Name).ToHashSet(StringComparer.Ordinal);
            if (!nodeNames.Contains(definition.Transmitter) && definition.Transmitter != "Vector__XXX")
                throw new ArgumentException($"发送节点 {definition.Transmitter} 未在当前 DBC 中声明", nameof(definition));
            foreach (string transmitter in definition.AdditionalTransmitters)
                if (!nodeNames.Contains(transmitter) && transmitter != "Vector__XXX")
                    throw new ArgumentException($"附加发送节点 {transmitter} 未在当前 DBC 中声明", nameof(definition));

            foreach (Message message in document.Messages)
            {
                bool isSelf = excludingOriginal.HasValue
                    && message.ID == excludingOriginal.Value.Id
                    && message.IsExtID == excludingOriginal.Value.IsExtended;
                if (isSelf) continue;

                if (message.ID == definition.Id && message.IsExtID == definition.IsExtended)
                    throw new ArgumentException(
                        $"{(definition.IsExtended ? "扩展" : "标准")}报文 ID 0x{definition.Id:X} 重复",
                        nameof(definition));
                if (string.Equals(message.Name, definition.Name, StringComparison.Ordinal))
                    throw new ArgumentException($"报文名称 {definition.Name} 重复", nameof(definition));
            }
        }

        private static void ApplyMessageProperties(
            IList<Message> allMessages,
            Message target,
            DbcMessageDefinition definition)
        {
            if (definition.CycleTimeMs.HasValue)
                DbcPropertyHelper.SetCycleTimeMs(allMessages, target, definition.CycleTimeMs.Value);

            if (!string.IsNullOrWhiteSpace(definition.FrameFormat))
                DbcPropertyHelper.SetFrameFormat(allMessages, target, definition.FrameFormat);
        }

        private static void ValidateMessageId(uint id, bool isExtended)
        {
            uint maximum = isExtended ? 0x1FFFFFFFu : 0x7FFu;
            if (id > maximum)
                throw new ArgumentOutOfRangeException(nameof(id),
                    $"{(isExtended ? "扩展" : "标准")} CAN ID 必须在 0x0..0x{maximum:X} 之间");
        }

        private static void ValidateSignal(
            Dbc document,
            Message message,
            DbcSignalDefinition definition,
            string? excludingSignalName)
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

            ValidateMultiplexing(message, definition, excludingSignalName);
        }

        private static void ValidateMultiplexing(
            Message message,
            DbcSignalDefinition definition,
            string? excludingSignalName)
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

            var otherSignals = message.Signals
                .Where(signal => excludingSignalName == null
                    || !string.Equals(signal.Name, excludingSignalName, StringComparison.Ordinal))
                .ToList();

            if (descriptor.IsRootMultiplexor && otherSignals.Any(signal =>
                MultiplexingSemantics.TryParse(signal.Multiplexing, out MultiplexingDescriptor existing)
                && existing.IsRootMultiplexor))
                throw new ArgumentException("一个报文只能有一个经典多路复用选择器 M", nameof(definition));
            if (descriptor.IsMultiplexed && definition.MultiplexRanges.Count == 0
                && !otherSignals.Any(signal =>
                    MultiplexingSemantics.TryParse(signal.Multiplexing, out MultiplexingDescriptor existing)
                    && existing.IsRootMultiplexor))
                throw new ArgumentException("添加多路复用分支前必须先添加选择器 M", nameof(definition));

            foreach (var rangeSet in definition.MultiplexRanges)
            {
                var selectors = otherSignals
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

        private static void CascadeSignalRename(Message message, string oldName, string newName)
        {
            foreach (Signal other in message.Signals)
            {
                if (other.MultiplexRanges.Count == 0) continue;
                for (int i = 0; i < other.MultiplexRanges.Count; i++)
                {
                    if (string.Equals(other.MultiplexRanges[i].MultiplexorSignalName, oldName, StringComparison.Ordinal))
                        other.MultiplexRanges[i] = new SignalMultiplexRange(newName, other.MultiplexRanges[i].Ranges);
                }
            }

            for (int i = 0; i < message.SignalGroups.Count; i++)
            {
                SignalGroup group = message.SignalGroups[i];
                if (group.SignalNames != null && group.SignalNames.Contains(oldName, StringComparer.Ordinal))
                {
                    string[] updated = group.SignalNames
                        .Select(n => string.Equals(n, oldName, StringComparison.Ordinal) ? newName : n)
                        .ToArray();
                    message.SignalGroups[i] = new SignalGroup(group.Name, group.Repetitions, updated);
                }
            }
        }

        private static ushort? FindFirstNonOverlappingStartBit(Message message, Signal candidate)
        {
            var occupied = new HashSet<int>();
            foreach (Signal existing in message.Signals)
            {
                if (existing.Length < 1 || existing.Length > 64) continue;
                foreach (int bit in BitLayout.GetOccupiedBits(existing, message.DLC))
                    occupied.Add(bit);
            }

            int maxBits = message.DLC * 8;
            for (int startBit = 0; startBit < maxBits; startBit++)
            {
                var probe = new Signal
                {
                    StartBit = (ushort)startBit,
                    Length = candidate.Length,
                    ByteOrder = candidate.ByteOrder,
                };
                if (BitLayout.IsOutOfBounds(probe, message.DLC)) continue;
                List<int> bits = BitLayout.GetOccupiedBits(probe, message.DLC);
                if (bits.All(bit => !occupied.Contains(bit)))
                    return (ushort)startBit;
            }
            return null;
        }

        private static string GenerateUniqueName(string baseName, IEnumerable<string> existingNames)
        {
            var used = existingNames.ToHashSet(StringComparer.Ordinal);
            if (!used.Contains(baseName)) return baseName;
            for (int index = 2; ; index++)
            {
                string candidate = $"{baseName}{index}";
                if (!used.Contains(candidate)) return candidate;
            }
        }

        private static List<Node> CloneNodes(IEnumerable<Node> source)
        {
            var list = new List<Node>();
            foreach (Node node in source)
            {
                var clone = new Node
                {
                    Name = node.Name,
                    Comment = node.Comment ?? string.Empty,
                };
                foreach (var prop in node.CustomProperties)
                    clone.CustomProperties.Add(prop.Key, DbcPropertyHelper.CloneProperty(prop.Value));
                list.Add(clone);
            }
            return list;
        }

        private static List<Message> CloneMessages(IEnumerable<Message> source) =>
            source.Select(CloneMessage).ToList();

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
                Comment = source.Comment ?? string.Empty,
                SignalGroups = source.SignalGroups.Select(group =>
                    new SignalGroup(group.Name, group.Repetitions, group.SignalNames?.ToArray() ?? Array.Empty<string>())).ToList(),
                CustomProperties = source.CustomProperties.ToDictionary(
                    pair => pair.Key,
                    pair => DbcPropertyHelper.CloneProperty(pair.Value),
                    StringComparer.Ordinal),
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
                Unit = definition.Unit ?? string.Empty,
                Receiver = receivers.ToArray(),
                ValueTableMap = new Dictionary<int, string>(definition.ValueTable),
                Comment = definition.Comment ?? string.Empty,
                Multiplexing = definition.Multiplexing ?? string.Empty,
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
                Unit = source.Unit ?? string.Empty,
                Receiver = source.Receiver?.ToArray() ?? Array.Empty<string>(),
                ValueTableMap = source.ValueTableMap == null
                    ? new Dictionary<int, string>()
                    : new Dictionary<int, string>(source.ValueTableMap),
                Comment = source.Comment ?? string.Empty,
                Multiplexing = source.Multiplexing ?? string.Empty,
                MultiplexRanges = source.MultiplexRanges.Select(range => new SignalMultiplexRange(
                    range.MultiplexorSignalName, range.Ranges)).ToList(),
            };
            foreach (var property in source.CustomProperties)
                clone.CustomProperties.Add(property.Key, DbcPropertyHelper.CloneProperty(property.Value));
            return clone;
        }

        private static void InheritNodeDefaults(IEnumerable<Node> existingNodes, Node targetNode)
        {
            var definitions = existingNodes
                .SelectMany(node => node.CustomProperties.Values)
                .Select(property => property.CustomPropertyDefinition)
                .Where(definition => definition != null)
                .GroupBy(definition => definition.Name, StringComparer.Ordinal)
                .Select(group => group.First());

            foreach (CustomPropertyDefinition definition in definitions)
            {
                if (!targetNode.CustomProperties.ContainsKey(definition.Name))
                {
                    var prop = new CustomProperty(definition);
                    prop.SetCustomPropertyValueFromDefault();
                    targetNode.CustomProperties[definition.Name] = prop;
                }
            }
        }

        private static IReadOnlyList<string> ResolveReceivers(Dbc document, IReadOnlyList<string> receivers)
        {
            if (receivers.Count > 0) return receivers;
            string? firstNode = document.Nodes.Select(node => node.Name).FirstOrDefault();
            return new[] { firstNode ?? "Vector__XXX" };
        }

        private static Dbc NewDocument(Dbc source, List<Node> nodes, List<Message> messages) =>
            new(nodes, messages, source.EnvironmentVariables.ToList(),
                source.GlobalProperties.Select(DbcPropertyHelper.CloneProperty).ToList());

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
