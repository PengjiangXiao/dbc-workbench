using EasyDbc.Helpers;
using DbcWorkbench.Core.Multiplexing;
using EasyDbc.Models;

namespace DbcWorkbench.Core.Checks
{
    /// <summary>
    /// DBC 离线体检 / DRC：找出手改 DBC 最常见的致命错误与可疑点。
    /// 位相关检测复用 <see cref="BitLayout"/>（对齐 Packer 字节序）。
    /// </summary>
    public static class DbcChecker
    {
        public static CheckReport Check(Dbc dbc)
        {
            var report = new CheckReport();

            CheckDuplicateMessageIds(dbc, report);

            var nodeNames = dbc.Nodes.Select(n => n.Name).ToHashSet();
            foreach (var node in dbc.Nodes)
                CheckCorruptedComment(node.Name, "", node.Comment, report);

            foreach (var m in dbc.Messages)
            {
                CheckDuplicateSignalNames(m, report);
                CheckDanglingTransmitter(m, nodeNames, report);
                CheckCorruptedComment(m.Name, "", m.Comment, report);
                CheckMultiplexing(m, report);

                // VECTOR__INDEPENDENT_SIG_MSG / DLC=0 是「独立信号容器」，不是真实 CAN 报文，
                // 位布局无意义，跳过越界与位重叠检查（否则每个带独立信号的 DBC 都会误报一堆越界）。
                bool isContainer = IsSignalContainer(m);

                foreach (var s in m.Signals)
                {
                    if (!isContainer) CheckOutOfBounds(m, s, report);
                    CheckDanglingReceivers(m, s, nodeNames, report);
                    CheckSuspiciousValues(m, s, report);
                    CheckCorruptedComment(m.Name, s.Name, s.Comment, report);
                }

                if (!isContainer) CheckBitOverlap(m, report);
            }

            return report;
        }

        private static bool IsSignalContainer(Message m) =>
            m.DLC == 0 || m.Name == "VECTOR__INDEPENDENT_SIG_MSG";

        // 标准帧和扩展帧可以使用相同数值 ID；只有帧格式与数值 ID 都相同才算重复。
        private static void CheckDuplicateMessageIds(Dbc dbc, CheckReport report)
        {
            foreach (var g in dbc.Messages.GroupBy(m => (m.ID, m.IsExtID)).Where(g => g.Count() > 1))
            {
                report.Issues.Add(new CheckIssue
                {
                    Severity = IssueSeverity.Error,
                    Category = "重复",
                    Detail = $"{(g.Key.IsExtID ? "扩展" : "标准")}报文 ID {DiffFormat.Hex(g.Key.ID)} "
                        + $"被 {g.Count()} 个报文使用：{string.Join(", ", g.Select(m => m.Name))}",
                });
            }
        }

        // 报文内重复信号名
        private static void CheckDuplicateSignalNames(Message m, CheckReport report)
        {
            foreach (var g in m.Signals.GroupBy(s => s.Name).Where(g => g.Count() > 1))
            {
                report.Issues.Add(new CheckIssue
                {
                    Severity = IssueSeverity.Error,
                    Category = "重复",
                    MessageName = m.Name,
                    SignalName = g.Key,
                    Detail = $"信号名在报文内出现 {g.Count()} 次",
                });
            }
        }

        private static void CheckMultiplexing(Message message, CheckReport report)
        {
            foreach (MultiplexingValidationIssue issue in MultiplexingSemantics.ValidateMessage(message))
            {
                report.Issues.Add(new CheckIssue
                {
                    Severity = IssueSeverity.Error,
                    Category = "多路复用",
                    MessageName = message.Name,
                    SignalName = issue.SignalName,
                    Detail = issue.Detail,
                });
            }
        }

        // 信号越界
        private static void CheckOutOfBounds(Message m, Signal s, CheckReport report)
        {
            if (BitLayout.IsOutOfBounds(s, m.DLC))
            {
                report.Issues.Add(new CheckIssue
                {
                    Severity = IssueSeverity.Error,
                    Category = "越界",
                    MessageName = m.Name,
                    SignalName = s.Name,
                    Detail = $"信号（起始位 {s.StartBit}，位长 {s.Length}，{DiffFormat.ByteOrder(s.ByteOrder)}）超出报文 DLC={m.DLC}（{m.DLC * 8} 位）",
                });
            }
        }

        // 位重叠（跳过越界信号；只有能够证明互斥的多路复用分支才允许共位）
        private static void CheckBitOverlap(Message m, CheckReport report)
        {
            var usable = m.Signals
                .Where(s => !BitLayout.IsOutOfBounds(s, m.DLC))
                .ToList();
            var activationCache = new Dictionary<Signal, ActivationConstraints?>();

            for (int i = 0; i < usable.Count; i++)
            {
                var aBits = new HashSet<int>(BitLayout.GetOccupiedBits(usable[i], m.DLC));
                for (int j = i + 1; j < usable.Count; j++)
                {
                    if (!CanBeActiveTogether(m, usable[i], usable[j], activationCache))
                        continue;

                    var bBits = BitLayout.GetOccupiedBits(usable[j], m.DLC);
                    if (bBits.Any(aBits.Contains))
                    {
                        report.Issues.Add(new CheckIssue
                        {
                            Severity = IssueSeverity.Error,
                            Category = "位重叠",
                            MessageName = m.Name,
                            SignalName = $"{usable[i].Name} × {usable[j].Name}",
                            Detail = "两信号位段重叠，打解包会互相破坏",
                        });
                    }
                }
            }
        }

        private static bool CanBeActiveTogether(Message message, Signal first, Signal second,
            Dictionary<Signal, ActivationConstraints?> cache)
        {
            if (!TryBuildActivationConstraints(message, first, cache, new HashSet<Signal>(), out var firstConstraints)
                || !TryBuildActivationConstraints(message, second, cache, new HashSet<Signal>(), out var secondConstraints))
                return true;

            var combined = firstConstraints.Clone();
            return combined.Merge(secondConstraints);
        }

        private static bool TryBuildActivationConstraints(Message message, Signal signal,
            Dictionary<Signal, ActivationConstraints?> cache, HashSet<Signal> visiting,
            out ActivationConstraints constraints)
        {
            if (cache.TryGetValue(signal, out var cached))
            {
                constraints = cached?.Clone() ?? new ActivationConstraints();
                return cached != null;
            }

            if (!visiting.Add(signal))
            {
                cache[signal] = null;
                constraints = new ActivationConstraints();
                return false;
            }

            constraints = new ActivationConstraints();
            var dependencies = new List<(Signal Selector, IEnumerable<MultiplexRange> Ranges)>();

            if (signal.MultiplexRanges.Count > 0)
            {
                foreach (var rangeSet in signal.MultiplexRanges)
                {
                    var matches = message.Signals
                        .Where(candidate => string.Equals(candidate.Name, rangeSet.MultiplexorSignalName, StringComparison.Ordinal))
                        .ToList();
                    if (matches.Count != 1 || rangeSet.Ranges.Count == 0)
                        return CacheUnsupported(signal, cache, visiting, out constraints);
                    dependencies.Add((matches[0], rangeSet.Ranges));
                }
            }
            else
            {
                var info = signal.MultiplexingInfo();
                if (info.Role == MultiplexingRole.Unknown)
                    return CacheUnsupported(signal, cache, visiting, out constraints);
                if (info.Role == MultiplexingRole.Multiplexed)
                {
                    var selectors = message.Signals
                        .Where(candidate => candidate.MultiplexingInfo().Role == MultiplexingRole.Multiplexor)
                        .ToList();
                    if (selectors.Count != 1)
                        return CacheUnsupported(signal, cache, visiting, out constraints);
                    dependencies.Add((selectors[0], new[] { new MultiplexRange(info.Group, info.Group) }));
                }
            }

            foreach (var dependency in dependencies)
            {
                if (!constraints.Add(dependency.Selector.Name, dependency.Ranges)
                    || !TryBuildActivationConstraints(message, dependency.Selector, cache, visiting, out var parent)
                    || !constraints.Merge(parent))
                    return CacheUnsupported(signal, cache, visiting, out constraints);
            }

            visiting.Remove(signal);
            cache[signal] = constraints.Clone();
            return true;
        }

        private static bool CacheUnsupported(Signal signal, Dictionary<Signal, ActivationConstraints?> cache,
            HashSet<Signal> visiting, out ActivationConstraints constraints)
        {
            visiting.Remove(signal);
            cache[signal] = null;
            constraints = new ActivationConstraints();
            return false;
        }

        private sealed class ActivationConstraints
        {
            private readonly Dictionary<string, List<MultiplexRange>> _ranges = new(StringComparer.Ordinal);

            public bool Add(string selector, IEnumerable<MultiplexRange> ranges)
            {
                var incoming = Normalize(ranges);
                if (incoming.Count == 0) return false;
                if (!_ranges.TryGetValue(selector, out var current))
                {
                    _ranges[selector] = incoming;
                    return true;
                }

                var intersection = new List<MultiplexRange>();
                foreach (var left in current)
                foreach (var right in incoming)
                {
                    int from = Math.Max(left.From, right.From);
                    int to = Math.Min(left.To, right.To);
                    if (from <= to) intersection.Add(new MultiplexRange(from, to));
                }
                _ranges[selector] = Normalize(intersection);
                return _ranges[selector].Count > 0;
            }

            public bool Merge(ActivationConstraints other)
            {
                foreach (var item in other._ranges)
                    if (!Add(item.Key, item.Value)) return false;
                return true;
            }

            public ActivationConstraints Clone()
            {
                var clone = new ActivationConstraints();
                foreach (var item in _ranges)
                    clone._ranges[item.Key] = item.Value.ToList();
                return clone;
            }

            private static List<MultiplexRange> Normalize(IEnumerable<MultiplexRange> ranges)
            {
                var ordered = ranges.OrderBy(range => range.From).ThenBy(range => range.To).ToList();
                var result = new List<MultiplexRange>();
                foreach (var range in ordered)
                {
                    if (range.From > range.To) continue;
                    if (result.Count == 0 || (long)range.From > (long)result[^1].To + 1)
                    {
                        result.Add(range);
                        continue;
                    }
                    var previous = result[^1];
                    result[^1] = new MultiplexRange(previous.From, Math.Max(previous.To, range.To));
                }
                return result;
            }
        }

        // 发送节点未声明
        private static void CheckDanglingTransmitter(Message m, HashSet<string> nodeNames, CheckReport report)
        {
            if (!string.IsNullOrEmpty(m.Transmitter)
                && m.Transmitter != "Vector__XXX"
                && !nodeNames.Contains(m.Transmitter))
            {
                report.Issues.Add(new CheckIssue
                {
                    Severity = IssueSeverity.Warning,
                    Category = "悬空节点",
                    MessageName = m.Name,
                    Detail = $"发送节点 {m.Transmitter} 未在 BU_ 声明",
                });
            }

            foreach (var transmitter in m.AdditionalTransmitters ?? Array.Empty<string>())
            {
                if (string.IsNullOrEmpty(transmitter)
                    || transmitter == "Vector__XXX"
                    || nodeNames.Contains(transmitter))
                    continue;

                report.Issues.Add(new CheckIssue
                {
                    Severity = IssueSeverity.Warning,
                    Category = "悬空节点",
                    MessageName = m.Name,
                    Detail = $"附加发送节点 {transmitter} 未在 BU_ 声明",
                });
            }
        }

        // 接收节点未声明
        private static void CheckDanglingReceivers(Message m, Signal s, HashSet<string> nodeNames, CheckReport report)
        {
            if (s.Receiver == null) return;
            foreach (var r in s.Receiver)
            {
                if (!string.IsNullOrEmpty(r) && r != "Vector__XXX" && !nodeNames.Contains(r))
                {
                    report.Issues.Add(new CheckIssue
                    {
                        Severity = IssueSeverity.Warning,
                        Category = "悬空节点",
                        MessageName = m.Name,
                        SignalName = s.Name,
                        Detail = $"接收节点 {r} 未在 BU_ 声明",
                    });
                }
            }
        }

        // 可疑值
        private static void CheckSuspiciousValues(Message m, Signal s, CheckReport report)
        {
            if (s.Factor == 0)
            {
                report.Issues.Add(new CheckIssue
                {
                    Severity = IssueSeverity.Warning,
                    Category = "可疑值",
                    MessageName = m.Name,
                    SignalName = s.Name,
                    Detail = "Factor 为 0，物理值恒为 Offset（多半是写错）",
                });
            }

            // 只在「Offset 非负却有负最小值」时才报。unsigned + 负 Offset（如温度 (1,-40)）
            // 物理最小值为负是正常的，不能误报。
            if (s.ValueType == DbcValueType.Unsigned && s.Offset >= 0 && s.Minimum < 0)
            {
                report.Issues.Add(new CheckIssue
                {
                    Severity = IssueSeverity.Warning,
                    Category = "可疑值",
                    MessageName = m.Name,
                    SignalName = s.Name,
                    Detail = $"无符号信号 Offset={DiffFormat.Num(s.Offset)} 却有负最小值 {DiffFormat.Num(s.Minimum)}",
                });
            }

            if (s.Maximum < s.Minimum)
            {
                report.Issues.Add(new CheckIssue
                {
                    Severity = IssueSeverity.Warning,
                    Category = "可疑值",
                    MessageName = m.Name,
                    SignalName = s.Name,
                    Detail = $"最大值 {DiffFormat.Num(s.Maximum)} < 最小值 {DiffFormat.Num(s.Minimum)}",
                });
            }
        }

        // 注释编码损坏
        private static void CheckCorruptedComment(string messageName, string signalName, string? comment, CheckReport report)
        {
            if (DiffFormat.IsCommentCorrupted(comment))
            {
                report.Issues.Add(new CheckIssue
                {
                    Severity = IssueSeverity.Warning,
                    Category = "注释损坏",
                    MessageName = messageName,
                    SignalName = signalName,
                    Detail = "注释含替换字符（源文件转码事故，原文已丢失）",
                });
            }
        }
    }
}
