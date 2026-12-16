using System.Globalization;
using EasyDbc.Models;
using EasyDbc.Observers;

namespace DbcWorkbench.Core.Editing
{
    public enum DbcPropertyScope
    {
        Global,
        Node,
        Message,
        Signal,
    }

    public sealed record DbcCustomPropertyItem(
        string Name,
        CustomPropertyDataType DataType,
        string ValueText,
        string DefaultText,
        string ConstraintSummary,
        IReadOnlyList<string> EnumValues);

    public sealed record DbcCustomPropertySpec(
        string Name,
        CustomPropertyDataType DataType,
        string DefaultValue,
        double? MinValue = null,
        double? MaxValue = null,
        IReadOnlyList<string>? EnumValues = null);
    /// <summary>
    /// 管理常用 DBC 自定义属性（周期、帧格式、信号初始 Raw 值），并保证文档内同类型对象的默认属性一致性，
    /// 以满足 DbcGenerator 写出与 DbcBuilder 回读的严格无损往返。
    /// </summary>
    public static class DbcPropertyHelper
    {
        public const string CycleTimePropertyName = "GenMsgCycleTime";
        public const string FrameFormatPropertyName = "VFrameFormat";
        public const string SignalStartValuePropertyName = "GenSigStartValue";

        public static readonly IReadOnlyList<string> StandardFrameFormats = new[]
        {
            "StandardCAN",
            "ExtendedCAN",
            "J1939PG",
            "StandardCAN_FD",
            "ExtendedCAN_FD",
        };

        private static readonly string[] AllVFrameFormatEnumValues =
        {
            "StandardCAN",
            "ExtendedCAN",
            "reserved",
            "J1939PG",
            "reserved",
            "reserved",
            "reserved",
            "reserved",
            "reserved",
            "reserved",
            "reserved",
            "reserved",
            "reserved",
            "reserved",
            "StandardCAN_FD",
            "ExtendedCAN_FD",
        };

        public static bool TryGetCycleTimeMs(Message message, out int cycleTimeMs)
        {
            ArgumentNullException.ThrowIfNull(message);
            cycleTimeMs = 0;
            if (!message.CustomProperties.TryGetValue(CycleTimePropertyName, out CustomProperty? property))
                return false;

            double? raw = property.CustomPropertyDefinition?.DataType switch
            {
                CustomPropertyDataType.Integer => property.IntegerCustomProperty?.Value,
                CustomPropertyDataType.Hex => property.HexCustomProperty?.Value,
                CustomPropertyDataType.Float => property.FloatCustomProperty?.Value,
                _ => null,
            };
            if (raw is null || !double.IsFinite(raw.Value)) return false;

            double rounded = Math.Round(raw.Value, MidpointRounding.AwayFromZero);
            if (rounded < int.MinValue || rounded > int.MaxValue) return false;
            cycleTimeMs = (int)rounded;
            return true;
        }

        public static bool TryGetFrameFormat(Message message, out string frameFormat)
        {
            ArgumentNullException.ThrowIfNull(message);
            frameFormat = string.Empty;
            if (!message.CustomProperties.TryGetValue(FrameFormatPropertyName, out CustomProperty? property))
                return false;

            string? value = property.CustomPropertyDefinition?.DataType switch
            {
                CustomPropertyDataType.Enum => property.EnumCustomProperty?.Value,
                CustomPropertyDataType.String => property.StringCustomProperty?.Value,
                _ => null,
            };
            if (string.IsNullOrWhiteSpace(value)) return false;
            frameFormat = value;
            return true;
        }

        public static bool TryGetStartValueRaw(Signal signal, out double startValueRaw)
        {
            ArgumentNullException.ThrowIfNull(signal);
            startValueRaw = 0;
            if (!signal.CustomProperties.TryGetValue(SignalStartValuePropertyName, out CustomProperty? property))
                return false;

            double? value = property.CustomPropertyDefinition?.DataType switch
            {
                CustomPropertyDataType.Float => property.FloatCustomProperty?.Value,
                CustomPropertyDataType.Integer => property.IntegerCustomProperty?.Value,
                CustomPropertyDataType.Hex => property.HexCustomProperty?.Value,
                _ => null,
            };
            if (value is null || !double.IsFinite(value.Value)) return false;
            startValueRaw = value.Value;
            return true;
        }

        public static void SetCycleTimeMs(IList<Message> allMessages, Message targetMessage, int cycleTimeMs)
        {
            if (cycleTimeMs is < 0 or > 65535)
                throw new ArgumentOutOfRangeException(nameof(cycleTimeMs), "报文周期必须在 0..65535 ms 之间");

            CustomPropertyDefinition definition = FindOrCreateMessagePropertyDefinition(
                allMessages,
                CycleTimePropertyName,
                CreateCycleTimeDefinition);

            EnsureMessageDefaults(allMessages, definition);

            var prop = new CustomProperty(definition);
            if (!prop.SetCustomPropertyValue(cycleTimeMs.ToString(CultureInfo.InvariantCulture), isNumeric: true))
                throw new ArgumentException($"无效的报文周期值：{cycleTimeMs}", nameof(cycleTimeMs));
            targetMessage.CustomProperties[CycleTimePropertyName] = prop;
        }

        public static void SetFrameFormat(IList<Message> allMessages, Message targetMessage, string frameFormat)
        {
            if (string.IsNullOrWhiteSpace(frameFormat))
                throw new ArgumentException("帧格式不能为空", nameof(frameFormat));

            string trimmed = frameFormat.Trim();
            CustomPropertyDefinition definition = FindOrCreateMessagePropertyDefinition(
                allMessages,
                FrameFormatPropertyName,
                CreateFrameFormatDefinition);

            EnsureMessageDefaults(allMessages, definition);

            var prop = new CustomProperty(definition);
            if (!prop.SetCustomPropertyValue(trimmed, isNumeric: false))
                throw new ArgumentException($"不支持的帧格式：{trimmed}", nameof(frameFormat));
            targetMessage.CustomProperties[FrameFormatPropertyName] = prop;
        }

        public static void SetSignalStartValueRaw(IList<Message> allMessages, Signal targetSignal, double startValueRaw)
        {
            if (!double.IsFinite(startValueRaw))
                throw new ArgumentException("信号初始值必须是有限数", nameof(startValueRaw));

            CustomPropertyDefinition definition = FindOrCreateSignalPropertyDefinition(
                allMessages,
                SignalStartValuePropertyName,
                CreateSignalStartValueDefinition);

            EnsureSignalDefaults(allMessages, definition);

            var prop = new CustomProperty(definition);
            string text = ((float)startValueRaw).ToString("R", CultureInfo.InvariantCulture);
            if (!prop.SetCustomPropertyValue(text, isNumeric: true))
                throw new ArgumentException($"无效的信号初始值：{startValueRaw}", nameof(startValueRaw));
            targetSignal.CustomProperties[SignalStartValuePropertyName] = prop;
        }

        public static void InheritMessageDefaults(IEnumerable<Message> existingMessages, Message targetMessage)
        {
            var definitions = existingMessages
                .SelectMany(message => message.CustomProperties.Values)
                .Select(property => property.CustomPropertyDefinition)
                .Where(definition => definition != null)
                .GroupBy(definition => definition.Name, StringComparer.Ordinal)
                .Select(group => group.First());

            foreach (CustomPropertyDefinition definition in definitions)
            {
                if (!targetMessage.CustomProperties.ContainsKey(definition.Name))
                {
                    var prop = new CustomProperty(definition);
                    prop.SetCustomPropertyValueFromDefault();
                    targetMessage.CustomProperties[definition.Name] = prop;
                }
            }
        }

        public static void InheritSignalDefaults(IEnumerable<Message> existingMessages, Signal targetSignal)
        {
            var definitions = existingMessages
                .SelectMany(message => message.Signals)
                .SelectMany(signal => signal.CustomProperties.Values)
                .Select(property => property.CustomPropertyDefinition)
                .Where(definition => definition != null)
                .GroupBy(definition => definition.Name, StringComparer.Ordinal)
                .Select(group => group.First());

            foreach (CustomPropertyDefinition definition in definitions)
            {
                if (!targetSignal.CustomProperties.ContainsKey(definition.Name))
                {
                    var prop = new CustomProperty(definition);
                    prop.SetCustomPropertyValueFromDefault();
                    targetSignal.CustomProperties[definition.Name] = prop;
                }
            }
        }

        public static void InheritNodeDefaults(IEnumerable<Node> existingNodes, Node targetNode)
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

        public static IReadOnlyList<DbcCustomPropertyItem> GetProperties(
            Dbc dbc,
            DbcPropertyScope scope,
            string? nodeName = null,
            uint? messageId = null,
            bool? isExtended = null,
            string? signalName = null)
        {
            ArgumentNullException.ThrowIfNull(dbc);
            IEnumerable<CustomProperty> props = scope switch
            {
                DbcPropertyScope.Global => dbc.GlobalProperties ?? Array.Empty<CustomProperty>(),
                DbcPropertyScope.Node => (dbc.Nodes ?? Array.Empty<Node>())
                    .FirstOrDefault(n => string.Equals(n.Name, nodeName, StringComparison.Ordinal))
                    ?.CustomProperties.Values ?? Enumerable.Empty<CustomProperty>(),
                DbcPropertyScope.Message => (dbc.Messages ?? Array.Empty<Message>())
                    .FirstOrDefault(m => m.ID == messageId && m.IsExtID == isExtended)
                    ?.CustomProperties.Values ?? Enumerable.Empty<CustomProperty>(),
                DbcPropertyScope.Signal => (dbc.Messages ?? Array.Empty<Message>())
                    .FirstOrDefault(m => m.ID == messageId && m.IsExtID == isExtended)
                    ?.Signals.FirstOrDefault(s => string.Equals(s.Name, signalName, StringComparison.Ordinal))
                    ?.CustomProperties.Values ?? Enumerable.Empty<CustomProperty>(),
                _ => Enumerable.Empty<CustomProperty>(),
            };

            return props
                .Where(p => p.CustomPropertyDefinition != null)
                .OrderBy(p => p.CustomPropertyDefinition.Name, StringComparer.Ordinal)
                .Select(p => new DbcCustomPropertyItem(
                    p.CustomPropertyDefinition.Name,
                    p.CustomPropertyDefinition.DataType,
                    FormatValue(p),
                    FormatDefault(p.CustomPropertyDefinition),
                    FormatConstraint(p.CustomPropertyDefinition),
                    p.CustomPropertyDefinition.EnumCustomProperty?.Values ?? Array.Empty<string>()))
                .ToList();
        }

        public static void SetPropertyValue(
            IList<Node> nodes,
            IList<Message> messages,
            IList<CustomProperty> globalProperties,
            DbcPropertyScope scope,
            string propertyName,
            string valueText,
            string? nodeName = null,
            uint? messageId = null,
            bool? isExtended = null,
            string? signalName = null)
        {
            if (string.IsNullOrWhiteSpace(propertyName))
                throw new ArgumentException("属性名称不能为空", nameof(propertyName));

            CustomProperty targetProp = scope switch
            {
                DbcPropertyScope.Global => globalProperties.FirstOrDefault(p =>
                    string.Equals(p.CustomPropertyDefinition?.Name, propertyName, StringComparison.Ordinal))
                    ?? throw new KeyNotFoundException($"找不到全局属性 {propertyName}"),
                DbcPropertyScope.Node => FindOrThrow(
                    (nodes.FirstOrDefault(n => string.Equals(n.Name, nodeName, StringComparison.Ordinal))
                        ?? throw new KeyNotFoundException($"找不到节点 {nodeName}")).CustomProperties,
                    propertyName,
                    "节点"),
                DbcPropertyScope.Message => FindOrThrow(
                    (messages.FirstOrDefault(m => m.ID == messageId && m.IsExtID == isExtended)
                        ?? throw new KeyNotFoundException($"找不到报文 0x{messageId:X}")).CustomProperties,
                    propertyName,
                    "报文"),
                DbcPropertyScope.Signal => FindOrThrow(
                    ((messages.FirstOrDefault(m => m.ID == messageId && m.IsExtID == isExtended)
                        ?? throw new KeyNotFoundException($"找不到报文 0x{messageId:X}"))
                        .Signals.FirstOrDefault(s => string.Equals(s.Name, signalName, StringComparison.Ordinal))
                        ?? throw new KeyNotFoundException($"找不到信号 {signalName}")).CustomProperties,
                    propertyName,
                    "信号"),
                _ => throw new ArgumentOutOfRangeException(nameof(scope)),
            };

            CustomPropertyDefinition def = EnsureDefinitionObserver(targetProp.CustomPropertyDefinition);
            var updated = new CustomProperty(def);
            bool isNumeric = def.DataType is CustomPropertyDataType.Integer
                or CustomPropertyDataType.Hex
                or CustomPropertyDataType.Float;
            string normalizedInput = (valueText ?? string.Empty).Trim();
            if (def.DataType == CustomPropertyDataType.Hex && normalizedInput.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            {
                if (int.TryParse(normalizedInput[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int hexVal))
                    normalizedInput = hexVal.ToString(CultureInfo.InvariantCulture);
            }

            if (!updated.SetCustomPropertyValue(normalizedInput, isNumeric))
                throw new ArgumentException($"属性值 '{valueText}' 不符合 {propertyName} ({FormatConstraint(def)}) 的类型或范围约束");

            switch (scope)
            {
                case DbcPropertyScope.Global:
                    int idx = globalProperties.ToList().FindIndex(p =>
                        string.Equals(p.CustomPropertyDefinition?.Name, propertyName, StringComparison.Ordinal));
                    globalProperties[idx] = updated;
                    break;
                case DbcPropertyScope.Node:
                    EnsureNodeDefaults(nodes, def);
                    nodes.First(n => string.Equals(n.Name, nodeName, StringComparison.Ordinal))
                        .CustomProperties[propertyName] = updated;
                    break;
                case DbcPropertyScope.Message:
                    EnsureMessageDefaults(messages, def);
                    messages.First(m => m.ID == messageId && m.IsExtID == isExtended)
                        .CustomProperties[propertyName] = updated;
                    break;
                case DbcPropertyScope.Signal:
                    EnsureSignalDefaults(messages, def);
                    messages.First(m => m.ID == messageId && m.IsExtID == isExtended)
                        .Signals.First(s => string.Equals(s.Name, signalName, StringComparison.Ordinal))
                        .CustomProperties[propertyName] = updated;
                    break;
            }
        }

        public static void AddPropertyDefinition(
            IList<Node> nodes,
            IList<Message> messages,
            IList<CustomProperty> globalProperties,
            DbcPropertyScope scope,
            DbcCustomPropertySpec spec)
        {
            ArgumentNullException.ThrowIfNull(spec);
            if (string.IsNullOrWhiteSpace(spec.Name))
                throw new ArgumentException("属性名称不能为空", nameof(spec));

            if (scope == DbcPropertyScope.Node && nodes.Count == 0)
                throw new InvalidOperationException("请先添加至少一个节点，再创建节点级自定义属性");
            if (scope == DbcPropertyScope.Message && messages.Count == 0)
                throw new InvalidOperationException("请先添加至少一条报文，再创建报文级自定义属性");
            if (scope == DbcPropertyScope.Signal && !messages.Any(m => m.Signals.Count > 0))
                throw new InvalidOperationException("请先添加至少一个信号，再创建信号级自定义属性");

            bool exists = scope switch
            {
                DbcPropertyScope.Global => globalProperties.Any(p => string.Equals(p.CustomPropertyDefinition?.Name, spec.Name, StringComparison.Ordinal)),
                DbcPropertyScope.Node => nodes.Any(n => n.CustomProperties.ContainsKey(spec.Name)),
                DbcPropertyScope.Message => messages.Any(m => m.CustomProperties.ContainsKey(spec.Name)),
                DbcPropertyScope.Signal => messages.SelectMany(m => m.Signals).Any(s => s.CustomProperties.ContainsKey(spec.Name)),
                _ => false,
            };
            if (exists)
                throw new ArgumentException($"作用域 {scope} 中已存在属性 {spec.Name}");

            CustomPropertyDefinition def = BuildDefinition(spec);
            switch (scope)
            {
                case DbcPropertyScope.Global:
                    var globalProp = new CustomProperty(def);
                    globalProp.SetCustomPropertyValueFromDefault();
                    globalProperties.Add(globalProp);
                    break;
                case DbcPropertyScope.Node:
                    EnsureNodeDefaults(nodes, def);
                    break;
                case DbcPropertyScope.Message:
                    EnsureMessageDefaults(messages, def);
                    break;
                case DbcPropertyScope.Signal:
                    EnsureSignalDefaults(messages, def);
                    break;
            }
        }

        public static void RemovePropertyDefinition(
            IList<Node> nodes,
            IList<Message> messages,
            IList<CustomProperty> globalProperties,
            DbcPropertyScope scope,
            string propertyName)
        {
            if (string.IsNullOrWhiteSpace(propertyName))
                throw new ArgumentException("属性名称不能为空", nameof(propertyName));

            switch (scope)
            {
                case DbcPropertyScope.Global:
                    for (int i = globalProperties.Count - 1; i >= 0; i--)
                    {
                        if (string.Equals(globalProperties[i].CustomPropertyDefinition?.Name, propertyName, StringComparison.Ordinal))
                            globalProperties.RemoveAt(i);
                    }
                    break;
                case DbcPropertyScope.Node:
                    foreach (Node node in nodes)
                        node.CustomProperties.Remove(propertyName);
                    break;
                case DbcPropertyScope.Message:
                    foreach (Message msg in messages)
                        msg.CustomProperties.Remove(propertyName);
                    break;
                case DbcPropertyScope.Signal:
                    foreach (Signal sig in messages.SelectMany(m => m.Signals))
                        sig.CustomProperties.Remove(propertyName);
                    break;
            }
        }

        public static string FormatValue(CustomProperty property)
        {
            CustomPropertyDefinition? def = property.CustomPropertyDefinition;
            if (def == null) return string.Empty;
            return def.DataType switch
            {
                CustomPropertyDataType.Integer => (property.IntegerCustomProperty?.Value ?? def.IntegerCustomProperty?.Default ?? 0).ToString(CultureInfo.InvariantCulture),
                CustomPropertyDataType.Hex => (property.HexCustomProperty?.Value ?? def.HexCustomProperty?.Default ?? 0).ToString(CultureInfo.InvariantCulture),
                CustomPropertyDataType.Float => (property.FloatCustomProperty?.Value ?? def.FloatCustomProperty?.Default ?? 0).ToString("G", CultureInfo.InvariantCulture),
                CustomPropertyDataType.String => property.StringCustomProperty?.Value ?? def.StringCustomProperty?.Default ?? string.Empty,
                CustomPropertyDataType.Enum => property.EnumCustomProperty?.Value ?? def.EnumCustomProperty?.Default ?? string.Empty,
                _ => string.Empty,
            };
        }

        public static string FormatDefault(CustomPropertyDefinition def) => def.DataType switch
        {
            CustomPropertyDataType.Integer => (def.IntegerCustomProperty?.Default ?? 0).ToString(CultureInfo.InvariantCulture),
            CustomPropertyDataType.Hex => (def.HexCustomProperty?.Default ?? 0).ToString(CultureInfo.InvariantCulture),
            CustomPropertyDataType.Float => (def.FloatCustomProperty?.Default ?? 0).ToString("G", CultureInfo.InvariantCulture),
            CustomPropertyDataType.String => def.StringCustomProperty?.Default ?? string.Empty,
            CustomPropertyDataType.Enum => def.EnumCustomProperty?.Default ?? string.Empty,
            _ => string.Empty,
        };

        public static string FormatConstraint(CustomPropertyDefinition def) => def.DataType switch
        {
            CustomPropertyDataType.Integer => $"INT [{def.IntegerCustomProperty?.Minimum ?? 0}..{def.IntegerCustomProperty?.Maximum ?? 0}]",
            CustomPropertyDataType.Hex => $"HEX [{def.HexCustomProperty?.Minimum ?? 0}..{def.HexCustomProperty?.Maximum ?? 0}]",
            CustomPropertyDataType.Float => $"FLOAT [{def.FloatCustomProperty?.Minimum ?? 0}..{def.FloatCustomProperty?.Maximum ?? 0}]",
            CustomPropertyDataType.String => "STRING",
            CustomPropertyDataType.Enum => $"ENUM ({string.Join(", ", def.EnumCustomProperty?.Values ?? Array.Empty<string>())})",
            _ => def.DataType.ToString(),
        };

        private static CustomProperty FindOrThrow(IDictionary<string, CustomProperty> map, string key, string scopeLabel)
        {
            if (map.TryGetValue(key, out CustomProperty? prop))
                return prop;
            throw new KeyNotFoundException($"{scopeLabel}上不存在属性 {key}");
        }

        private static CustomPropertyDefinition EnsureDefinitionObserver(CustomPropertyDefinition source)
        {
            var clone = new CustomPropertyDefinition(new SilentFailureObserver())
            {
                Name = source.Name,
                DataType = source.DataType,
            };
            if (source.IntegerCustomProperty != null)
                clone.IntegerCustomProperty = new NumericCustomPropertyDefinition<int>
                {
                    Minimum = source.IntegerCustomProperty.Minimum,
                    Maximum = source.IntegerCustomProperty.Maximum,
                    Default = source.IntegerCustomProperty.Default,
                };
            if (source.HexCustomProperty != null)
                clone.HexCustomProperty = new NumericCustomPropertyDefinition<int>
                {
                    Minimum = source.HexCustomProperty.Minimum,
                    Maximum = source.HexCustomProperty.Maximum,
                    Default = source.HexCustomProperty.Default,
                };
            if (source.FloatCustomProperty != null)
                clone.FloatCustomProperty = new NumericCustomPropertyDefinition<double>
                {
                    Minimum = source.FloatCustomProperty.Minimum,
                    Maximum = source.FloatCustomProperty.Maximum,
                    Default = source.FloatCustomProperty.Default,
                };
            if (source.StringCustomProperty != null)
                clone.StringCustomProperty = new StringCustomPropertyDefinition
                {
                    Default = source.StringCustomProperty.Default,
                };
            if (source.EnumCustomProperty != null)
                clone.EnumCustomProperty = new EnumCustomPropertyDefinition
                {
                    Default = source.EnumCustomProperty.Default,
                    Values = source.EnumCustomProperty.Values?.ToArray() ?? Array.Empty<string>(),
                };
            return clone;
        }

        private static CustomPropertyDefinition BuildDefinition(DbcCustomPropertySpec spec)
        {
            var def = new CustomPropertyDefinition(new SilentFailureObserver())
            {
                Name = spec.Name.Trim(),
                DataType = spec.DataType,
            };
            switch (spec.DataType)
            {
                case CustomPropertyDataType.Integer:
                    int intMin = (int)Math.Round(spec.MinValue ?? 0);
                    int intMax = (int)Math.Round(spec.MaxValue ?? 65535);
                    if (intMax < intMin) (intMin, intMax) = (intMax, intMin);
                    int intDef = int.TryParse(spec.DefaultValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedInt) ? parsedInt : intMin;
                    def.IntegerCustomProperty = new NumericCustomPropertyDefinition<int> { Minimum = intMin, Maximum = intMax, Default = intDef };
                    break;
                case CustomPropertyDataType.Hex:
                    int hexMin = (int)Math.Round(spec.MinValue ?? 0);
                    int hexMax = (int)Math.Round(spec.MaxValue ?? 0xFFFF);
                    if (hexMax < hexMin) (hexMin, hexMax) = (hexMax, hexMin);
                    int hexDef = int.TryParse(spec.DefaultValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedHex) ? parsedHex : hexMin;
                    def.HexCustomProperty = new NumericCustomPropertyDefinition<int> { Minimum = hexMin, Maximum = hexMax, Default = hexDef };
                    break;
                case CustomPropertyDataType.Float:
                    double fltMin = spec.MinValue ?? 0;
                    double fltMax = spec.MaxValue ?? 0;
                    double fltDef = double.TryParse(spec.DefaultValue, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsedFlt) ? parsedFlt : 0;
                    def.FloatCustomProperty = new NumericCustomPropertyDefinition<double> { Minimum = fltMin, Maximum = fltMax, Default = fltDef };
                    break;
                case CustomPropertyDataType.String:
                    def.StringCustomProperty = new StringCustomPropertyDefinition { Default = spec.DefaultValue ?? string.Empty };
                    break;
                case CustomPropertyDataType.Enum:
                    string[] values = (spec.EnumValues ?? Array.Empty<string>())
                        .Where(v => !string.IsNullOrWhiteSpace(v))
                        .Select(v => v.Trim())
                        .Distinct(StringComparer.Ordinal)
                        .ToArray();
                    if (values.Length == 0)
                        throw new ArgumentException("ENUM 类型属性至少需要提供一个枚举选项");
                    string enumDef = values.Contains(spec.DefaultValue, StringComparer.Ordinal) ? spec.DefaultValue : values[0];
                    def.EnumCustomProperty = new EnumCustomPropertyDefinition { Values = values, Default = enumDef };
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(spec.DataType));
            }
            return def;
        }

        private static void EnsureNodeDefaults(IEnumerable<Node> nodes, CustomPropertyDefinition definition)
        {
            foreach (Node node in nodes)
            {
                if (!node.CustomProperties.ContainsKey(definition.Name))
                {
                    var prop = new CustomProperty(definition);
                    prop.SetCustomPropertyValueFromDefault();
                    node.CustomProperties[definition.Name] = prop;
                }
            }
        }

        public static CustomProperty CloneProperty(CustomProperty source)
        {
            var clone = new CustomProperty(source.CustomPropertyDefinition);
            if (source.IntegerCustomProperty != null)
                clone.IntegerCustomProperty = new CustomPropertyValue<int> { Value = source.IntegerCustomProperty.Value };
            if (source.HexCustomProperty != null)
                clone.HexCustomProperty = new CustomPropertyValue<int> { Value = source.HexCustomProperty.Value };
            if (source.FloatCustomProperty != null)
                clone.FloatCustomProperty = new CustomPropertyValue<double> { Value = source.FloatCustomProperty.Value };
            if (source.StringCustomProperty != null)
                clone.StringCustomProperty = new CustomPropertyValue<string> { Value = source.StringCustomProperty.Value };
            if (source.EnumCustomProperty != null)
                clone.EnumCustomProperty = new CustomPropertyValue<string> { Value = source.EnumCustomProperty.Value };
            return clone;
        }

        private static CustomPropertyDefinition FindOrCreateMessagePropertyDefinition(
            IEnumerable<Message> messages,
            string name,
            Func<CustomPropertyDefinition> factory)
        {
            CustomPropertyDefinition? existing = messages
                .SelectMany(message => message.CustomProperties)
                .FirstOrDefault(pair => string.Equals(pair.Key, name, StringComparison.Ordinal))
                .Value?.CustomPropertyDefinition;
            return existing ?? factory();
        }

        private static CustomPropertyDefinition FindOrCreateSignalPropertyDefinition(
            IEnumerable<Message> messages,
            string name,
            Func<CustomPropertyDefinition> factory)
        {
            CustomPropertyDefinition? existing = messages
                .SelectMany(message => message.Signals)
                .SelectMany(signal => signal.CustomProperties)
                .FirstOrDefault(pair => string.Equals(pair.Key, name, StringComparison.Ordinal))
                .Value?.CustomPropertyDefinition;
            return existing ?? factory();
        }

        private static void EnsureMessageDefaults(IEnumerable<Message> messages, CustomPropertyDefinition definition)
        {
            foreach (Message message in messages)
            {
                if (!message.CustomProperties.ContainsKey(definition.Name))
                {
                    var prop = new CustomProperty(definition);
                    prop.SetCustomPropertyValueFromDefault();
                    message.CustomProperties[definition.Name] = prop;
                }
            }
        }

        private static void EnsureSignalDefaults(IEnumerable<Message> messages, CustomPropertyDefinition definition)
        {
            foreach (Signal signal in messages.SelectMany(message => message.Signals))
            {
                if (!signal.CustomProperties.ContainsKey(definition.Name))
                {
                    var prop = new CustomProperty(definition);
                    prop.SetCustomPropertyValueFromDefault();
                    signal.CustomProperties[definition.Name] = prop;
                }
            }
        }

        private static CustomPropertyDefinition CreateCycleTimeDefinition() => new(new SilentFailureObserver())
        {
            Name = CycleTimePropertyName,
            DataType = CustomPropertyDataType.Integer,
            IntegerCustomProperty = new NumericCustomPropertyDefinition<int>
            {
                Minimum = 0,
                Maximum = 65535,
                Default = 0,
            },
        };

        private static CustomPropertyDefinition CreateFrameFormatDefinition() => new(new SilentFailureObserver())
        {
            Name = FrameFormatPropertyName,
            DataType = CustomPropertyDataType.Enum,
            EnumCustomProperty = new EnumCustomPropertyDefinition
            {
                Values = AllVFrameFormatEnumValues.ToArray(),
                Default = "StandardCAN",
            },
        };

        private static CustomPropertyDefinition CreateSignalStartValueDefinition() => new(new SilentFailureObserver())
        {
            Name = SignalStartValuePropertyName,
            DataType = CustomPropertyDataType.Float,
            FloatCustomProperty = new NumericCustomPropertyDefinition<double>
            {
                Minimum = 0,
                Maximum = 0,
                Default = 0,
            },
        };
    }
}
