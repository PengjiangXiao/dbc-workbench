using DbcWorkbench.Core;
using EasyDbc.Models;

namespace DbcWorkbench.App.Services;

internal static class DbcRoundTripValidator
{
    public static IReadOnlyList<string> FindLosses(Dbc original, Dbc reparsed)
    {
        var losses = new List<string>();

        if (DbcComparer.Compare(original, reparsed).Summary.HasAnyChange)
            losses.Add("报文或信号定义");
        if (!NodeCommentsEqual(original.Nodes, reparsed.Nodes))
            losses.Add("节点注释");
        if (!NodePropertiesEqual(original.Nodes, reparsed.Nodes))
            losses.Add("节点自定义属性");
        if (!MessagePropertiesEqual(original.Messages, reparsed.Messages))
            losses.Add("报文自定义属性");
        if (!SignalPropertiesEqual(original.Messages, reparsed.Messages))
            losses.Add("信号自定义属性");
        if (!SignalGroupsEqual(original.Messages, reparsed.Messages))
            losses.Add("信号组");
        if (!AdditionalTransmittersEqual(original.Messages, reparsed.Messages))
            losses.Add("附加发送节点");
        if (!EnvironmentVariablesEqual(original.EnvironmentVariables, reparsed.EnvironmentVariables))
            losses.Add("环境变量");
        if (!PropertyCollectionsEqual(original.GlobalProperties, reparsed.GlobalProperties))
            losses.Add("全局自定义属性");

        return losses;
    }

    private static bool NodeCommentsEqual(IEnumerable<Node> first, IEnumerable<Node> second)
    {
        var secondByName = second.ToDictionary(node => node.Name, StringComparer.Ordinal);
        return first.All(node => secondByName.TryGetValue(node.Name, out Node? match)
            && string.Equals(node.Comment ?? string.Empty, match.Comment ?? string.Empty, StringComparison.Ordinal));
    }

    private static bool NodePropertiesEqual(IEnumerable<Node> first, IEnumerable<Node> second)
    {
        var secondByName = second.ToDictionary(node => node.Name, StringComparer.Ordinal);
        return first.All(node => secondByName.TryGetValue(node.Name, out Node? match)
            && PropertyMapsEqual(node.CustomProperties, match.CustomProperties));
    }

    private static bool MessagePropertiesEqual(IEnumerable<Message> first, IEnumerable<Message> second)
    {
        var secondByKey = second.ToDictionary(MessageKey);
        return first.All(message => secondByKey.TryGetValue(MessageKey(message), out Message? match)
            && PropertyMapsEqual(message.CustomProperties, match.CustomProperties));
    }

    private static bool SignalPropertiesEqual(IEnumerable<Message> first, IEnumerable<Message> second)
    {
        var secondByKey = second.ToDictionary(MessageKey);
        foreach (Message message in first)
        {
            if (!secondByKey.TryGetValue(MessageKey(message), out Message? match))
                return false;
            var secondSignals = match.Signals.ToDictionary(signal => signal.Name, StringComparer.Ordinal);
            if (message.Signals.Any(signal =>
                !secondSignals.TryGetValue(signal.Name, out Signal? secondSignal)
                || !PropertyMapsEqual(signal.CustomProperties, secondSignal.CustomProperties)))
                return false;
        }
        return true;
    }

    private static bool SignalGroupsEqual(IEnumerable<Message> first, IEnumerable<Message> second)
    {
        var secondByKey = second.ToDictionary(MessageKey);
        foreach (Message message in first)
        {
            if (!secondByKey.TryGetValue(MessageKey(message), out Message? match)
                || message.SignalGroups.Count != match.SignalGroups.Count)
                return false;

            var unmatched = match.SignalGroups.ToList();
            foreach (SignalGroup group in message.SignalGroups)
            {
                int index = unmatched.FindIndex(candidate =>
                    string.Equals(group.Name, candidate.Name, StringComparison.Ordinal)
                    && group.Repetitions == candidate.Repetitions
                    && (group.SignalNames ?? Array.Empty<string>()).SequenceEqual(
                        candidate.SignalNames ?? Array.Empty<string>(), StringComparer.Ordinal));
                if (index < 0) return false;
                unmatched.RemoveAt(index);
            }
        }
        return true;
    }

    private static bool AdditionalTransmittersEqual(IEnumerable<Message> first, IEnumerable<Message> second)
    {
        var secondByKey = second.ToDictionary(MessageKey);
        foreach (Message message in first)
        {
            if (!secondByKey.TryGetValue(MessageKey(message), out Message? match))
                return false;

            string[] firstExtra = (message.AdditionalTransmitters ?? Array.Empty<string>())
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .Distinct(StringComparer.Ordinal)
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToArray();
            string[] secondExtra = (match.AdditionalTransmitters ?? Array.Empty<string>())
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .Distinct(StringComparer.Ordinal)
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToArray();
            if (!firstExtra.SequenceEqual(secondExtra, StringComparer.Ordinal))
                return false;
        }
        return true;
    }

    private static bool EnvironmentVariablesEqual(
        IEnumerable<EnvironmentVariable> first,
        IEnumerable<EnvironmentVariable> second)
    {
        var firstByName = first.ToDictionary(variable => variable.Name, StringComparer.Ordinal);
        var secondByName = second.ToDictionary(variable => variable.Name, StringComparer.Ordinal);
        if (!firstByName.Keys.OrderBy(name => name, StringComparer.Ordinal)
            .SequenceEqual(secondByName.Keys.OrderBy(name => name, StringComparer.Ordinal), StringComparer.Ordinal))
            return false;

        return firstByName.All(pair => EnvironmentVariableEqual(pair.Value, secondByName[pair.Key]));
    }

    private static bool EnvironmentVariableEqual(EnvironmentVariable first, EnvironmentVariable second)
    {
        if (first.Type != second.Type
            || !string.Equals(first.Unit ?? string.Empty, second.Unit ?? string.Empty, StringComparison.Ordinal)
            || !string.Equals(first.Comment ?? string.Empty, second.Comment ?? string.Empty, StringComparison.Ordinal)
            || first.Access != second.Access
            || first.ID != second.ID
            || !(first.AccessNodes ?? Array.Empty<string>()).SequenceEqual(
                second.AccessNodes ?? Array.Empty<string>(), StringComparer.Ordinal)
            || !ValueTablesEqual(first.ValueTableMap, second.ValueTableMap)
            || !PropertyMapsEqual(first.CustomProperties, second.CustomProperties))
            return false;

        return first.Type switch
        {
            EnvDataType.Integer => first.IntegerEnvironmentVariable?.Minimum == second.IntegerEnvironmentVariable?.Minimum
                && first.IntegerEnvironmentVariable?.Maximum == second.IntegerEnvironmentVariable?.Maximum
                && first.IntegerEnvironmentVariable?.Default == second.IntegerEnvironmentVariable?.Default,
            EnvDataType.Float => first.FloatEnvironmentVariable?.Minimum == second.FloatEnvironmentVariable?.Minimum
                && first.FloatEnvironmentVariable?.Maximum == second.FloatEnvironmentVariable?.Maximum
                && first.FloatEnvironmentVariable?.Default == second.FloatEnvironmentVariable?.Default,
            EnvDataType.Data => first.DataEnvironmentVariable?.Length == second.DataEnvironmentVariable?.Length,
            EnvDataType.String => true,
            _ => false,
        };
    }

    private static bool ValueTablesEqual(
        IReadOnlyDictionary<int, string>? first,
        IReadOnlyDictionary<int, string>? second)
    {
        int firstCount = first?.Count ?? 0;
        int secondCount = second?.Count ?? 0;
        return firstCount == secondCount
            && (firstCount == 0 || first!.All(pair => second!.TryGetValue(pair.Key, out string? value)
                && string.Equals(pair.Value, value, StringComparison.Ordinal)));
    }

    private static bool PropertyMapsEqual(
        IEnumerable<KeyValuePair<string, CustomProperty>> first,
        IEnumerable<KeyValuePair<string, CustomProperty>> second)
    {
        var firstByName = first.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
        var secondByName = second.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
        if (firstByName.Count != secondByName.Count)
            return false;
        return firstByName.All(pair => secondByName.TryGetValue(pair.Key, out CustomProperty? property)
            && PropertyEqual(pair.Value, property));
    }

    private static bool PropertyCollectionsEqual(
        IEnumerable<CustomProperty> first,
        IEnumerable<CustomProperty> second)
    {
        var firstList = first.ToList();
        var secondByName = second.ToDictionary(
            property => property.CustomPropertyDefinition.Name,
            StringComparer.Ordinal);
        return firstList.Count == secondByName.Count
            && firstList.All(property => secondByName.TryGetValue(
                property.CustomPropertyDefinition.Name,
                out CustomProperty? match) && PropertyEqual(property, match));
    }

    private static bool PropertyEqual(CustomProperty first, CustomProperty second)
    {
        CustomPropertyDefinition firstDefinition = first.CustomPropertyDefinition;
        CustomPropertyDefinition secondDefinition = second.CustomPropertyDefinition;
        if (!string.Equals(firstDefinition.Name, secondDefinition.Name, StringComparison.Ordinal)
            || firstDefinition.DataType != secondDefinition.DataType)
            return false;

        return firstDefinition.DataType switch
        {
            CustomPropertyDataType.Integer =>
                firstDefinition.IntegerCustomProperty?.Minimum == secondDefinition.IntegerCustomProperty?.Minimum
                && firstDefinition.IntegerCustomProperty?.Maximum == secondDefinition.IntegerCustomProperty?.Maximum
                && firstDefinition.IntegerCustomProperty?.Default == secondDefinition.IntegerCustomProperty?.Default
                && first.IntegerCustomProperty?.Value == second.IntegerCustomProperty?.Value,
            CustomPropertyDataType.Hex =>
                firstDefinition.HexCustomProperty?.Minimum == secondDefinition.HexCustomProperty?.Minimum
                && firstDefinition.HexCustomProperty?.Maximum == secondDefinition.HexCustomProperty?.Maximum
                && firstDefinition.HexCustomProperty?.Default == secondDefinition.HexCustomProperty?.Default
                && first.HexCustomProperty?.Value == second.HexCustomProperty?.Value,
            CustomPropertyDataType.Float =>
                firstDefinition.FloatCustomProperty?.Minimum == secondDefinition.FloatCustomProperty?.Minimum
                && firstDefinition.FloatCustomProperty?.Maximum == secondDefinition.FloatCustomProperty?.Maximum
                && firstDefinition.FloatCustomProperty?.Default == secondDefinition.FloatCustomProperty?.Default
                && first.FloatCustomProperty?.Value == second.FloatCustomProperty?.Value,
            CustomPropertyDataType.String =>
                string.Equals(firstDefinition.StringCustomProperty?.Default,
                    secondDefinition.StringCustomProperty?.Default, StringComparison.Ordinal)
                && string.Equals(first.StringCustomProperty?.Value,
                    second.StringCustomProperty?.Value, StringComparison.Ordinal),
            CustomPropertyDataType.Enum =>
                string.Equals(firstDefinition.EnumCustomProperty?.Default,
                    secondDefinition.EnumCustomProperty?.Default, StringComparison.Ordinal)
                && (firstDefinition.EnumCustomProperty?.Values ?? Array.Empty<string>()).SequenceEqual(
                    secondDefinition.EnumCustomProperty?.Values ?? Array.Empty<string>(), StringComparer.Ordinal)
                && string.Equals(first.EnumCustomProperty?.Value,
                    second.EnumCustomProperty?.Value, StringComparison.Ordinal),
            _ => false,
        };
    }

    private static (uint Id, bool IsExtended) MessageKey(Message message) =>
        (message.ID, message.IsExtID);
}
