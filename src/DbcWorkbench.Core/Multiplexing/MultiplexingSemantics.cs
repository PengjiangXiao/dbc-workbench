using System.Globalization;
using EasyDbc.Models;

namespace DbcWorkbench.Core.Multiplexing;

public readonly record struct MultiplexingDescriptor(
    bool IsMultiplexed,
    bool IsMultiplexor,
    int? Group)
{
    public bool IsRootMultiplexor => IsMultiplexor && !IsMultiplexed;
}

public sealed record MultiplexingValidationIssue(string SignalName, string Detail);

public static class MultiplexingSemantics
{
    public static bool TryParse(string? text, out MultiplexingDescriptor descriptor)
    {
        string value = text ?? string.Empty;
        if (value.Length == 0)
        {
            descriptor = new MultiplexingDescriptor(false, false, null);
            return true;
        }
        if (value == "M")
        {
            descriptor = new MultiplexingDescriptor(false, true, null);
            return true;
        }
        if (value[0] != 'm')
        {
            descriptor = default;
            return false;
        }

        bool isMultiplexor = value.EndsWith('M');
        int digitsLength = value.Length - 1 - (isMultiplexor ? 1 : 0);
        if (digitsLength <= 0)
        {
            descriptor = default;
            return false;
        }

        ReadOnlySpan<char> digits = value.AsSpan(1, digitsLength);
        if (digits.IndexOfAnyExceptInRange('0', '9') >= 0
            || !int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out int group))
        {
            descriptor = default;
            return false;
        }

        descriptor = new MultiplexingDescriptor(true, isMultiplexor, group);
        return true;
    }

    public static IReadOnlyList<MultiplexingValidationIssue> ValidateMessage(Message message)
    {
        ArgumentNullException.ThrowIfNull(message);
        var issues = new List<MultiplexingValidationIssue>();
        var descriptors = new Dictionary<Signal, MultiplexingDescriptor>();

        foreach (Signal signal in message.Signals)
        {
            if (TryParse(signal.Multiplexing, out MultiplexingDescriptor descriptor))
            {
                descriptors.Add(signal, descriptor);
                continue;
            }

            issues.Add(new MultiplexingValidationIssue(
                signal.Name,
                $"标记 {signal.Multiplexing} 无效；分组必须是非负整数"));
        }

        var roots = descriptors
            .Where(pair => pair.Value.IsRootMultiplexor)
            .Select(pair => pair.Key)
            .ToList();
        if (roots.Count > 1)
            issues.Add(new MultiplexingValidationIssue(
                roots[0].Name,
                $"报文存在多个根选择器 M：{string.Join(", ", roots.Select(signal => signal.Name))}"));

        var dependencies = message.Signals.ToDictionary(
            signal => signal,
            _ => new List<Signal>());

        foreach (Signal signal in message.Signals)
        {
            if (!descriptors.TryGetValue(signal, out MultiplexingDescriptor descriptor))
                continue;

            if (signal.MultiplexRanges.Count > 0 && !descriptor.IsMultiplexed)
                issues.Add(new MultiplexingValidationIssue(
                    signal.Name,
                    "带 MultiplexRanges 的信号必须使用 mN 或 mNM 标记"));
            if (descriptor.IsMultiplexed && signal.MultiplexRanges.Count == 0 && roots.Count != 1)
                issues.Add(new MultiplexingValidationIssue(
                    signal.Name,
                    "无范围的多路复用分支需要且只能有一个根选择器 M"));

            foreach (SignalMultiplexRange rangeSet in signal.MultiplexRanges)
            {
                if (rangeSet.Ranges.Count == 0
                    || rangeSet.Ranges.Any(range => range.From > range.To))
                    issues.Add(new MultiplexingValidationIssue(
                        signal.Name,
                        "多路复用范围为空或起点大于终点"));
                if (rangeSet.Ranges.Any(range => range.From < 0 || range.To < 0))
                    issues.Add(new MultiplexingValidationIssue(
                        signal.Name,
                        "多路复用范围必须是非负整数"));

                var selectors = message.Signals
                    .Where(candidate => string.Equals(
                        candidate.Name,
                        rangeSet.MultiplexorSignalName,
                        StringComparison.Ordinal))
                    .ToList();
                if (selectors.Count != 1)
                {
                    issues.Add(new MultiplexingValidationIssue(
                        signal.Name,
                        $"引用的选择器 {rangeSet.MultiplexorSignalName} 不存在或不唯一"));
                    continue;
                }

                Signal selector = selectors[0];
                if (!descriptors.TryGetValue(selector, out MultiplexingDescriptor selectorDescriptor)
                    || !selectorDescriptor.IsMultiplexor)
                {
                    issues.Add(new MultiplexingValidationIssue(
                        signal.Name,
                        $"引用的信号 {rangeSet.MultiplexorSignalName} 不是选择器"));
                    continue;
                }

                dependencies[signal].Add(selector);
            }
        }

        AddCycleIssue(dependencies, issues);
        return issues;
    }

    private static void AddCycleIssue(
        IReadOnlyDictionary<Signal, List<Signal>> dependencies,
        List<MultiplexingValidationIssue> issues)
    {
        var states = dependencies.Keys.ToDictionary(signal => signal, _ => 0);
        var path = new List<Signal>();

        foreach (Signal signal in dependencies.Keys)
        {
            if (states[signal] == 0 && Visit(signal))
                return;
        }

        bool Visit(Signal signal)
        {
            states[signal] = 1;
            path.Add(signal);
            foreach (Signal selector in dependencies[signal])
            {
                if (states[selector] == 0 && Visit(selector))
                    return true;
                if (states[selector] != 1)
                    continue;

                int cycleStart = path.IndexOf(selector);
                IEnumerable<string> cycle = path.Skip(cycleStart)
                    .Select(item => item.Name)
                    .Append(selector.Name);
                issues.Add(new MultiplexingValidationIssue(
                    signal.Name,
                    $"多路复用选择器依赖形成循环：{string.Join(" -> ", cycle)}"));
                return true;
            }
            path.RemoveAt(path.Count - 1);
            states[signal] = 2;
            return false;
        }
    }
}
