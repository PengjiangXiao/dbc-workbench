using EasyDbc.Models;

namespace DbcWorkbench.Core.Maintenance;

internal static class DbcDeepCloner
{
    public static Dbc Clone(Dbc source, IEnumerable<CustomProperty>? globalProperties = null)
    {
        ArgumentNullException.ThrowIfNull(source);

        var environments = (source.EnvironmentVariables ?? Array.Empty<EnvironmentVariable>())
            .Select(CloneEnvironment)
            .ToList();
        var environmentByName = environments
            .Where(item => !string.IsNullOrEmpty(item.Name))
            .GroupBy(item => item.Name, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);

        var nodes = (source.Nodes ?? Array.Empty<Node>())
            .Select(node => CloneNode(node, environmentByName))
            .ToList();
        var messages = (source.Messages ?? Array.Empty<Message>())
            .Select(CloneMessage)
            .ToList();
        var globals = (globalProperties ?? source.GlobalProperties ?? Array.Empty<CustomProperty>())
            .Select(CloneProperty)
            .ToList();
        return new Dbc(nodes, messages, environments, globals);
    }

    private static Node CloneNode(
        Node source,
        IReadOnlyDictionary<string, EnvironmentVariable> environmentByName)
    {
        var clone = new Node
        {
            Name = source.Name,
            Comment = source.Comment,
        };
        CopyProperties(source.CustomProperties, clone.CustomProperties);
        foreach (KeyValuePair<string, EnvironmentVariable> association in source.EnvironmentVariables)
        {
            EnvironmentVariable environment = environmentByName.TryGetValue(association.Key, out EnvironmentVariable? global)
                ? global
                : CloneEnvironment(association.Value);
            clone.EnvironmentVariables.Add(association.Key, environment);
        }
        return clone;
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
            SignalGroups = source.SignalGroups.Select(CloneSignalGroup).ToList(),
        };
        CopyProperties(source.CustomProperties, clone.CustomProperties);
        foreach (Signal sourceSignal in source.Signals)
        {
            Signal signal = CloneSignal(sourceSignal);
            signal.Parent = clone;
            clone.Signals.Add(signal);
        }
        return clone;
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
            ValueTableMap = source.ValueTableMap is null
                ? new Dictionary<int, string>()
                : new Dictionary<int, string>(source.ValueTableMap),
            Comment = source.Comment,
            Multiplexing = source.Multiplexing,
            MultiplexRanges = source.MultiplexRanges.Select(CloneMultiplexRange).ToList(),
        };
        CopyProperties(source.CustomProperties, clone.CustomProperties);
        return clone;
    }

    private static SignalMultiplexRange CloneMultiplexRange(SignalMultiplexRange source)
        => new(source.MultiplexorSignalName, source.Ranges.Select(range => new MultiplexRange(range.From, range.To)));

    private static SignalGroup CloneSignalGroup(SignalGroup source)
        => new(source.Name, source.Repetitions, source.SignalNames?.ToArray() ?? Array.Empty<string>());

    private static EnvironmentVariable CloneEnvironment(EnvironmentVariable source)
    {
        var clone = new EnvironmentVariable
        {
            Type = source.Type,
            Name = source.Name,
            Unit = source.Unit,
            Comment = source.Comment,
            Access = source.Access,
            ID = source.ID,
            AccessNodes = source.AccessNodes?.ToArray() ?? Array.Empty<string>(),
            ValueTableMap = source.ValueTableMap is null
                ? new Dictionary<int, string>()
                : new Dictionary<int, string>(source.ValueTableMap),
        };
        if (source.IntegerEnvironmentVariable is not null)
        {
            clone.IntegerEnvironmentVariable = new NumericEnvironmentVariable<int>
            {
                Minimum = source.IntegerEnvironmentVariable.Minimum,
                Maximum = source.IntegerEnvironmentVariable.Maximum,
                Default = source.IntegerEnvironmentVariable.Default,
            };
        }
        if (source.FloatEnvironmentVariable is not null)
        {
            clone.FloatEnvironmentVariable = new NumericEnvironmentVariable<double>
            {
                Minimum = source.FloatEnvironmentVariable.Minimum,
                Maximum = source.FloatEnvironmentVariable.Maximum,
                Default = source.FloatEnvironmentVariable.Default,
            };
        }
        if (source.DataEnvironmentVariable is not null)
        {
            clone.DataEnvironmentVariable = new DataEnvironmentVariable
            {
                Length = source.DataEnvironmentVariable.Length,
            };
        }
        CopyProperties(source.CustomProperties, clone.CustomProperties);
        return clone;
    }

    private static void CopyProperties(
        IEnumerable<KeyValuePair<string, CustomProperty>> source,
        IDictionary<string, CustomProperty> target)
    {
        foreach (KeyValuePair<string, CustomProperty> item in source)
        {
            target.Add(item.Key, CloneProperty(item.Value));
        }
    }

    private static CustomProperty CloneProperty(CustomProperty source)
    {
        var clone = new CustomProperty(CloneDefinition(source.CustomPropertyDefinition));
        if (source.IntegerCustomProperty is not null) clone.IntegerCustomProperty = CloneValue(source.IntegerCustomProperty);
        if (source.HexCustomProperty is not null) clone.HexCustomProperty = CloneValue(source.HexCustomProperty);
        if (source.FloatCustomProperty is not null) clone.FloatCustomProperty = CloneValue(source.FloatCustomProperty);
        if (source.StringCustomProperty is not null) clone.StringCustomProperty = CloneValue(source.StringCustomProperty);
        if (source.EnumCustomProperty is not null) clone.EnumCustomProperty = CloneValue(source.EnumCustomProperty);
        return clone;
    }

    private static CustomPropertyDefinition CloneDefinition(CustomPropertyDefinition source)
    {
        var clone = new CustomPropertyDefinition(new EasyDbc.Observers.SilentFailureObserver())
        {
            Name = source.Name,
            DataType = source.DataType,
        };
        if (source.IntegerCustomProperty is not null)
        {
            clone.IntegerCustomProperty = new NumericCustomPropertyDefinition<int>
            {
                Minimum = source.IntegerCustomProperty.Minimum,
                Maximum = source.IntegerCustomProperty.Maximum,
                Default = source.IntegerCustomProperty.Default,
            };
        }
        if (source.HexCustomProperty is not null)
        {
            clone.HexCustomProperty = new NumericCustomPropertyDefinition<int>
            {
                Minimum = source.HexCustomProperty.Minimum,
                Maximum = source.HexCustomProperty.Maximum,
                Default = source.HexCustomProperty.Default,
            };
        }
        if (source.FloatCustomProperty is not null)
        {
            clone.FloatCustomProperty = new NumericCustomPropertyDefinition<double>
            {
                Minimum = source.FloatCustomProperty.Minimum,
                Maximum = source.FloatCustomProperty.Maximum,
                Default = source.FloatCustomProperty.Default,
            };
        }
        if (source.StringCustomProperty is not null)
        {
            clone.StringCustomProperty = new StringCustomPropertyDefinition
            {
                Default = source.StringCustomProperty.Default,
            };
        }
        if (source.EnumCustomProperty is not null)
        {
            clone.EnumCustomProperty = new EnumCustomPropertyDefinition
            {
                Default = source.EnumCustomProperty.Default,
                Values = source.EnumCustomProperty.Values?.ToArray() ?? Array.Empty<string>(),
            };
        }
        return clone;
    }

    private static CustomPropertyValue<T> CloneValue<T>(CustomPropertyValue<T> source)
        => new() { Value = source.Value };
}
