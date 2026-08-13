using EasyDbc.Models;

namespace DbcWorkbench.Core
{
    /// <summary>
    /// 对两份已解析的 <see cref="Dbc"/> 做语义级对比。
    /// 匹配策略：节点按名；报文先按 ID、剩余再按名（疑似重命名/改 ID）；信号在报文对内按名。
    /// </summary>
    public static class DbcComparer
    {
        public static DbcDiff Compare(Dbc baseline, Dbc revised)
        {
            var diff = new DbcDiff();

            CompareNodes(baseline, revised, diff);
            CompareMessages(baseline, revised, diff);
            FillSummary(diff);

            // 新版文件里损坏注释计数（源文件问题，报告里提示）
            diff.Summary.CorruptedComments = DiffFormat.CountCorruptedComments(revised);

            return diff;
        }

        // ---------- 节点 ----------
        private static void CompareNodes(Dbc baseline, Dbc revised, DbcDiff diff)
        {
            var baseNames = baseline.Nodes.Select(n => n.Name).ToHashSet();
            var revNames = revised.Nodes.Select(n => n.Name).ToHashSet();

            foreach (var name in revNames.Where(n => !baseNames.Contains(n)).OrderBy(n => n))
                diff.NodeDiffs.Add(new NodeDiff { Kind = ChangeKind.Added, Name = name });

            foreach (var name in baseNames.Where(n => !revNames.Contains(n)).OrderBy(n => n))
                diff.NodeDiffs.Add(new NodeDiff { Kind = ChangeKind.Removed, Name = name });
        }

        // ---------- 报文 ----------
        private static void CompareMessages(Dbc baseline, Dbc revised, DbcDiff diff)
        {
            var baseById = ToMessageKeyMap(baseline.Messages);
            var revById = ToMessageKeyMap(revised.Messages);

            var matchedBaseIds = new HashSet<(uint Id, bool IsExtended)>();
            var matchedRevIds = new HashSet<(uint Id, bool IsExtended)>();

            // 第一轮：按 (数值 ID, 标准/扩展帧) 匹配。
            foreach (var kv in baseById)
            {
                if (revById.TryGetValue(kv.Key, out var revMsg))
                {
                    matchedBaseIds.Add(kv.Key);
                    matchedRevIds.Add(kv.Key);
                    diff.MessageDiffs.Add(BuildMessagePairDiff(kv.Value, revMsg, renamed: false));
                }
            }

            // 剩余未匹配的报文
            var remainingBase = baseById.Where(kv => !matchedBaseIds.Contains(kv.Key)).Select(kv => kv.Value).ToList();
            var remainingRev = revById.Where(kv => !matchedRevIds.Contains(kv.Key)).Select(kv => kv.Value).ToList();

            // 第二轮：剩余的按名字二次匹配 → 疑似重命名 / 改 ID
            var remainingRevByName = new Dictionary<string, Message>();
            foreach (var m in remainingRev)
                remainingRevByName.TryAdd(m.Name, m);

            foreach (var baseMsg in remainingBase.ToList())
            {
                if (remainingRevByName.TryGetValue(baseMsg.Name, out var revMsg))
                {
                    diff.MessageDiffs.Add(BuildMessagePairDiff(baseMsg, revMsg, renamed: true));
                    remainingBase.Remove(baseMsg);
                    remainingRev.Remove(revMsg);
                    remainingRevByName.Remove(baseMsg.Name);
                }
            }

            // 仍未匹配：base 剩余 = 删除，rev 剩余 = 新增（带完整定义快照，供下游开发）
            foreach (var baseMsg in remainingBase.OrderBy(m => m.ID))
                diff.MessageDiffs.Add(new MessageDiff
                {
                    Kind = ChangeKind.Removed,
                    BaseId = baseMsg.ID,
                    Name = baseMsg.Name,
                    Snapshot = BuildMessageSnapshot(baseMsg),
                });

            foreach (var revMsg in remainingRev.OrderBy(m => m.ID))
                diff.MessageDiffs.Add(new MessageDiff
                {
                    Kind = ChangeKind.Added,
                    RevId = revMsg.ID,
                    Name = revMsg.Name,
                    Snapshot = BuildMessageSnapshot(revMsg),
                });
        }

        private static Dictionary<(uint Id, bool IsExtended), Message> ToMessageKeyMap(
            IEnumerable<Message> messages)
        {
            var map = new Dictionary<(uint Id, bool IsExtended), Message>();
            foreach (var m in messages)
                map.TryAdd((m.ID, m.IsExtID), m); // 非法的完全重复键由 DRC 报告；比较时先到者胜。
            return map;
        }

        /// <summary>比一对匹配上的报文（含字段级 + 信号级）。renamed=true 时额外把 ID/名字变化记为字段变更。</summary>
        private static MessageDiff BuildMessagePairDiff(Message baseMsg, Message revMsg, bool renamed)
        {
            var md = new MessageDiff
            {
                BaseId = baseMsg.ID,
                RevId = revMsg.ID,
                Name = revMsg.Name,
                Snapshot = BuildMessageSnapshot(revMsg),
            };

            // 报文级字段：改 ID / 帧格式 / DLC = 破坏性
            AddChange(md.FieldChanges, "报文名", baseMsg.Name, revMsg.Name, breaking: false);
            AddChange(md.FieldChanges, "报文ID", DiffFormat.Hex(baseMsg.ID), DiffFormat.Hex(revMsg.ID), breaking: true);
            AddChange(md.FieldChanges, "帧格式", DiffFormat.FrameFormat(baseMsg.IsExtID), DiffFormat.FrameFormat(revMsg.IsExtID), breaking: true);
            AddChange(md.FieldChanges, "数据长度DLC", baseMsg.DLC.ToString(), revMsg.DLC.ToString(), breaking: true);
            AddChange(md.FieldChanges, "发送节点", baseMsg.Transmitter ?? "", revMsg.Transmitter ?? "", breaking: false);
            AddChange(md.FieldChanges, "附加发送节点", DiffFormat.JoinArray(baseMsg.AdditionalTransmitters), DiffFormat.JoinArray(revMsg.AdditionalTransmitters), breaking: false);
            AddChange(md.FieldChanges, "周期(ms)", DiffFormat.CycleTime(baseMsg), DiffFormat.CycleTime(revMsg), breaking: false);
            // 第三档：报文注释 / 信号组
            AddChange(md.FieldChanges, "注释", DiffFormat.SanitizeComment(baseMsg.Comment), DiffFormat.SanitizeComment(revMsg.Comment), breaking: false);
            if (!SignalGroupsEqual(baseMsg.SignalGroups, revMsg.SignalGroups))
                md.FieldChanges.Add(new FieldChange
                {
                    Field = "信号组",
                    OldValue = FormatSignalGroups(baseMsg.SignalGroups),
                    NewValue = FormatSignalGroups(revMsg.SignalGroups),
                    Breaking = false,
                });

            // 信号级
            md.SignalDiffs = CompareSignals(baseMsg, revMsg);

            // 定 Kind：优先 Renamed，否则有任何变更为 Modified，否则也算 Modified（会在汇总时过滤无变更的）
            if (renamed)
                md.Kind = ChangeKind.Renamed;
            else
                md.Kind = ChangeKind.Modified;

            return md;
        }

        // ---------- 信号 ----------
        private static List<SignalDiff> CompareSignals(Message baseMsg, Message revMsg)
        {
            var result = new List<SignalDiff>();

            var baseByName = new Dictionary<string, Signal>();
            foreach (var s in baseMsg.Signals)
                baseByName.TryAdd(s.Name, s);

            var revByName = new Dictionary<string, Signal>();
            foreach (var s in revMsg.Signals)
                revByName.TryAdd(s.Name, s);

            // 新增（带完整定义，供下游开发）
            foreach (var s in revMsg.Signals.Where(s => !baseByName.ContainsKey(s.Name)))
                result.Add(new SignalDiff
                {
                    Kind = ChangeKind.Added,
                    MessageName = revMsg.Name,
                    SignalName = s.Name,
                    Snapshot = BuildSignalSnapshot(s),
                });

            // 删除（破坏性，带旧定义，供下游确认要移除什么）
            foreach (var s in baseMsg.Signals.Where(s => !revByName.ContainsKey(s.Name)))
                result.Add(new SignalDiff
                {
                    Kind = ChangeKind.Removed,
                    MessageName = revMsg.Name,
                    SignalName = s.Name,
                    Snapshot = BuildSignalSnapshot(s),
                });

            // 变更
            foreach (var s in baseMsg.Signals.Where(s => revByName.ContainsKey(s.Name)))
            {
                var revSig = revByName[s.Name];
                var changes = CompareSignalFields(s, revSig);
                if (changes.Count > 0)
                    result.Add(new SignalDiff
                    {
                        Kind = ChangeKind.Modified,
                        MessageName = revMsg.Name,
                        SignalName = s.Name,
                        FieldChanges = changes,
                    });
            }

            return result;
        }

        private static List<FieldChange> CompareSignalFields(Signal b, Signal r)
        {
            var list = new List<FieldChange>();

            // 位布局 = 破坏性
            AddChange(list, "起始位", b.StartBit.ToString(), r.StartBit.ToString(), breaking: true);
            AddChange(list, "位长度", b.Length.ToString(), r.Length.ToString(), breaking: true);
            AddChange(list, "字节序", DiffFormat.ByteOrder(b.ByteOrder), DiffFormat.ByteOrder(r.ByteOrder), breaking: true);
            AddChange(list, "数据类型", DiffFormat.ValueType(b.ValueType), DiffFormat.ValueType(r.ValueType), breaking: true);

            // 换算 = 破坏性（物理值会整体偏移/缩放）
            AddChange(list, "Factor", DiffFormat.Num(b.Factor), DiffFormat.Num(r.Factor), breaking: true);
            AddChange(list, "Offset", DiffFormat.Num(b.Offset), DiffFormat.Num(r.Offset), breaking: true);

            // 范围/初值/单位/接收 = 兼容（提示性）
            AddChange(list, "最小值", DiffFormat.Num(b.Minimum), DiffFormat.Num(r.Minimum), breaking: false);
            AddChange(list, "最大值", DiffFormat.Num(b.Maximum), DiffFormat.Num(r.Maximum), breaking: false);
            AddChange(list, "初始值", DiffFormat.Num(DiffFormat.SafeInitialValue(b)), DiffFormat.Num(DiffFormat.SafeInitialValue(r)), breaking: false);
            AddChange(list, "单位", b.Unit ?? "", r.Unit ?? "", breaking: false);
            AddChange(list, "接收节点", DiffFormat.JoinArray(b.Receiver), DiffFormat.JoinArray(r.Receiver), breaking: false);

            // 第三档：值表 / 注释 / 多路复用
            CompareValueTable(list, b, r);
            AddChange(list, "注释", DiffFormat.SanitizeComment(b.Comment), DiffFormat.SanitizeComment(r.Comment), breaking: false);
            // 多路复用角色/组变化会改变解析布局 → 破坏性
            AddChange(list, "多路复用", b.Multiplexing ?? "", r.Multiplexing ?? "", breaking: true);
            if (!MultiplexRangesEqual(b.MultiplexRanges, r.MultiplexRanges))
                list.Add(new FieldChange
                {
                    Field = "多路复用范围",
                    OldValue = FormatMultiplexRanges(b.MultiplexRanges),
                    NewValue = FormatMultiplexRanges(r.MultiplexRanges),
                    Breaking = true,
                });

            return list;
        }

        /// <summary>值表 VAL_ 枚举项对比：删项或改值 = 破坏性；仅新增枚举项 = 兼容。</summary>
        private static void CompareValueTable(List<FieldChange> list, Signal b, Signal r)
        {
            if (ValueTablesEqual(b.ValueTableMap, r.ValueTableMap)) return;
            string bs = FormatValueTable(b.ValueTableMap);
            string rs = FormatValueTable(r.ValueTableMap);

            bool breaking = false;
            if (b.ValueTableMap != null)
            {
                foreach (var kv in b.ValueTableMap)
                    if (r.ValueTableMap == null || !r.ValueTableMap.TryGetValue(kv.Key, out var v) || v != kv.Value)
                    {
                        breaking = true; // 有枚举项被删或改值
                        break;
                    }
            }
            list.Add(new FieldChange { Field = "值表", OldValue = bs, NewValue = rs, Breaking = breaking });
        }

        private static string FormatValueTable(IReadOnlyDictionary<int, string>? map)
        {
            if (map == null || map.Count == 0) return "";
            return string.Join("; ", map.OrderBy(k => k.Key).Select(k => $"{k.Key}={k.Value}"));
        }

        private static bool ValueTablesEqual(IReadOnlyDictionary<int, string>? first,
            IReadOnlyDictionary<int, string>? second)
        {
            if (ReferenceEquals(first, second)) return true;
            int firstCount = first?.Count ?? 0;
            int secondCount = second?.Count ?? 0;
            if (firstCount != secondCount) return false;
            if (firstCount == 0) return true;
            return first!.All(item => second!.TryGetValue(item.Key, out var value)
                && string.Equals(item.Value, value, StringComparison.Ordinal));
        }

        private static string FormatSignalGroups(List<SignalGroup>? groups)
        {
            if (groups == null || groups.Count == 0) return "";
            return string.Join(" | ", groups
                .OrderBy(g => g.Name)
                .Select(g => $"{g.Name} x{g.Repetitions}[{string.Join(",", g.SignalNames ?? Array.Empty<string>())}]"));
        }

        private static bool SignalGroupsEqual(List<SignalGroup>? first, List<SignalGroup>? second)
        {
            int firstCount = first?.Count ?? 0;
            int secondCount = second?.Count ?? 0;
            if (firstCount != secondCount) return false;
            if (firstCount == 0) return true;

            var unmatched = second!.ToList();
            foreach (SignalGroup group in first!)
            {
                int index = unmatched.FindIndex(candidate =>
                    string.Equals(group.Name, candidate.Name, StringComparison.Ordinal)
                    && group.Repetitions == candidate.Repetitions
                    && (group.SignalNames ?? Array.Empty<string>()).SequenceEqual(
                        candidate.SignalNames ?? Array.Empty<string>(), StringComparer.Ordinal));
                if (index < 0) return false;
                unmatched.RemoveAt(index);
            }
            return true;
        }

        private static string FormatMultiplexRanges(IEnumerable<SignalMultiplexRange>? multiplexRanges)
        {
            return string.Join("; ", NormalizeMultiplexRanges(multiplexRanges)
                .Select(item => $"{item.Selector}:{item.From}-{item.To}"));
        }

        private static bool MultiplexRangesEqual(IEnumerable<SignalMultiplexRange>? first,
            IEnumerable<SignalMultiplexRange>? second) =>
            NormalizeMultiplexRanges(first).SequenceEqual(NormalizeMultiplexRanges(second));

        private static List<(string Selector, int From, int To)> NormalizeMultiplexRanges(
            IEnumerable<SignalMultiplexRange>? multiplexRanges)
        {
            var result = new List<(string Selector, int From, int To)>();
            if (multiplexRanges == null) return result;

            foreach (var group in multiplexRanges
                .GroupBy(range => range.MultiplexorSignalName ?? string.Empty, StringComparer.Ordinal)
                .OrderBy(group => group.Key, StringComparer.Ordinal))
            {
                var ordered = group.SelectMany(range => range.Ranges ?? new List<MultiplexRange>())
                    .Where(range => range.From <= range.To)
                    .OrderBy(range => range.From)
                    .ThenBy(range => range.To)
                    .ToList();
                foreach (var range in ordered)
                {
                    if (result.Count == 0 || result[^1].Selector != group.Key
                        || (long)range.From > (long)result[^1].To + 1)
                    {
                        result.Add((group.Key, range.From, range.To));
                        continue;
                    }
                    var previous = result[^1];
                    result[^1] = (previous.Selector, previous.From, Math.Max(previous.To, range.To));
                }
            }
            return result;
        }

        // ---------- 汇总 ----------
        private static void FillSummary(DbcDiff diff)
        {
            var s = diff.Summary;

            s.NodesAdded = diff.NodeDiffs.Count(n => n.Kind == ChangeKind.Added);
            s.NodesRemoved = diff.NodeDiffs.Count(n => n.Kind == ChangeKind.Removed);

            // 剔除“匹配上但实际零变更”的报文（既非增删、无字段变更、无信号变更）
            diff.MessageDiffs.RemoveAll(m =>
                m.Kind == ChangeKind.Modified
                && m.FieldChanges.Count == 0
                && m.SignalDiffs.Count == 0);

            foreach (var m in diff.MessageDiffs)
            {
                switch (m.Kind)
                {
                    case ChangeKind.Added:
                        s.MessagesAdded++;
                        s.SignalsAdded += m.Snapshot?.Signals.Count ?? 0;
                        break;
                    case ChangeKind.Removed:
                        s.MessagesRemoved++;
                        s.SignalsRemoved += m.Snapshot?.Signals.Count ?? 0;
                        break;
                    case ChangeKind.Renamed: s.MessagesRenamed++; break;
                    case ChangeKind.Modified: s.MessagesModified++; break;
                }

                foreach (var sig in m.SignalDiffs)
                {
                    switch (sig.Kind)
                    {
                        case ChangeKind.Added: s.SignalsAdded++; break;
                        case ChangeKind.Removed: s.SignalsRemoved++; break;
                        case ChangeKind.Modified: s.SignalsModified++; break;
                    }
                    s.BreakingChanges += sig.FieldChanges.Count(c => c.Breaking);
                    if (sig.Kind == ChangeKind.Removed) s.BreakingChanges++;
                }

                s.BreakingChanges += m.FieldChanges.Count(c => c.Breaking);
                if (m.Kind == ChangeKind.Removed) s.BreakingChanges++;
            }
        }

        // ---------- 小工具 ----------
        /// <summary>仅当新旧不同才记一条变更。</summary>
        private static void AddChange(List<FieldChange> list, string field, string oldVal, string newVal, bool breaking)
        {
            if (!string.Equals(oldVal, newVal, StringComparison.Ordinal))
                list.Add(new FieldChange { Field = field, OldValue = oldVal, NewValue = newVal, Breaking = breaking });
        }

        // ---------- 完整定义快照（供下游开发）----------
        private static MessageSnapshot BuildMessageSnapshot(Message m)
        {
            return new MessageSnapshot
            {
                Id = m.ID,
                IsExtId = m.IsExtID,
                Dlc = m.DLC,
                Transmitter = m.Transmitter ?? "",
                AdditionalTransmitters = DiffFormat.JoinArray(m.AdditionalTransmitters),
                CycleTime = DiffFormat.CycleTime(m),
                Comment = DiffFormat.SanitizeComment(m.Comment),
                SignalGroups = FormatSignalGroups(m.SignalGroups),
                Signals = m.Signals.Select(BuildSignalSnapshot).ToList(),
            };
        }

        private static SignalSnapshot BuildSignalSnapshot(Signal s)
        {
            return new SignalSnapshot
            {
                Name = s.Name,
                StartBit = s.StartBit,
                Length = s.Length,
                ByteOrder = s.ByteOrder,
                ValueType = s.ValueType,
                Factor = s.Factor,
                Offset = s.Offset,
                Minimum = s.Minimum,
                Maximum = s.Maximum,
                InitialValue = DiffFormat.SafeInitialValue(s),
                Unit = s.Unit ?? "",
                Receiver = DiffFormat.JoinArray(s.Receiver),
                Comment = DiffFormat.SanitizeComment(s.Comment),
                ValueTable = FormatValueTable(s.ValueTableMap),
                Multiplexing = s.Multiplexing ?? "",
                MultiplexRanges = FormatMultiplexRanges(s.MultiplexRanges),
            };
        }
    }
}
