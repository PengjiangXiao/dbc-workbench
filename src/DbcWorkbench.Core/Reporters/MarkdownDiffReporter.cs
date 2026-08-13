using System.Text;

namespace DbcWorkbench.Core.Reporters
{
    /// <summary>把对比结果渲染成 Markdown（可进 git、可 diff、后人一眼看懂）。</summary>
    public class MarkdownDiffReporter : IDiffReporter
    {
        private readonly bool _expandAdded;

        /// <param name="expandAdded">新增/删除的报文、信号是否展开完整定义（供下游开发）。默认 true。</param>
        public MarkdownDiffReporter(bool expandAdded = true)
        {
            _expandAdded = expandAdded;
        }

        public void WriteToFile(DbcDiff diff, string outputPath, string baselineName, string revisedName)
        {
            File.WriteAllText(outputPath, Render(diff, baselineName, revisedName), new UTF8Encoding(false));
        }

        /// <summary>渲染成 Markdown 字符串（供写文件、控制台打印、单测断言复用）。</summary>
        public string Render(DbcDiff diff, string baselineName, string revisedName)
        {
            var sb = new StringBuilder();
            var s = diff.Summary;

            sb.AppendLine("# DBC 对比报告");
            sb.AppendLine();
            sb.AppendLine($"- 旧版（baseline）：`{baselineName}`");
            sb.AppendLine($"- 新版（revised）：`{revisedName}`");
            sb.AppendLine();

            if (!s.HasAnyChange)
            {
                sb.AppendLine("> ✅ 两份 DBC 语义一致，未检测到差异。");
                AppendCorruptedCommentWarning(sb, s.CorruptedComments);
                return sb.ToString();
            }

            // ---- 汇总 ----
            sb.AppendLine("## 汇总");
            sb.AppendLine();
            sb.AppendLine("| 类别 | 新增 | 删除 | 变更 | 疑似重命名 |");
            sb.AppendLine("|------|------|------|------|------------|");
            sb.AppendLine($"| 节点 | {s.NodesAdded} | {s.NodesRemoved} | - | - |");
            sb.AppendLine($"| 报文 | {s.MessagesAdded} | {s.MessagesRemoved} | {s.MessagesModified} | {s.MessagesRenamed} |");
            sb.AppendLine($"| 信号 | {s.SignalsAdded} | {s.SignalsRemoved} | {s.SignalsModified} | - |");
            sb.AppendLine();
            if (s.BreakingChanges > 0)
                sb.AppendLine($"> ⚠️ **破坏性变更 {s.BreakingChanges} 条**（下游 ECU 可能收不到帧 / 解错信号 / 需重新标定）。见下方 ⚠️ 标记。");
            else
                sb.AppendLine("> ✅ 未检测到破坏性变更（均为新增或提示性改动）。");
            sb.AppendLine();
            AppendCorruptedCommentWarning(sb, s.CorruptedComments);

            // ---- 节点 ----
            if (diff.NodeDiffs.Count > 0)
            {
                sb.AppendLine("## 节点（ECU）");
                sb.AppendLine();
                foreach (var n in diff.NodeDiffs)
                    sb.AppendLine($"- {Mark(n.Kind)} `{n.Name}`");
                sb.AppendLine();
            }

            // ---- 报文 ----
            if (diff.MessageDiffs.Count > 0)
            {
                sb.AppendLine("## 报文");
                sb.AppendLine();
                foreach (var m in diff.MessageDiffs)
                    RenderMessage(sb, m);
            }

            return sb.ToString();
        }

        private void RenderMessage(StringBuilder sb, MessageDiff m)
        {
            var breakingTag = m.IsBreaking ? " ⚠️" : "";
            var idText = m.Kind switch
            {
                ChangeKind.Added => $"0x{m.RevId:X}",
                ChangeKind.Removed => $"0x{m.BaseId:X}",
                ChangeKind.Renamed => $"0x{m.BaseId:X} → 0x{m.RevId:X}",
                _ => $"0x{m.RevId:X}",
            };

            sb.AppendLine($"### {Mark(m.Kind)} `{m.Name}`（{idText}）{breakingTag}");
            sb.AppendLine();

            // 新增/删除报文：展开完整定义（报文头 + 信号定义表），供下游开发
            if ((m.Kind == ChangeKind.Added || m.Kind == ChangeKind.Removed) && m.Snapshot != null)
            {
                var snap = m.Snapshot;
                sb.AppendLine($"- 帧格式：{DiffFormat.FrameFormat(snap.IsExtId)}｜DLC：{snap.Dlc}｜发送节点：{Esc(snap.Transmitter)}｜附加发送：{Esc(snap.AdditionalTransmitters)}｜周期：{Esc(snap.CycleTime)}");
                sb.AppendLine($"- 注释：{Esc(snap.Comment)}｜信号组：{Esc(snap.SignalGroups)}");
                sb.AppendLine();
                if (_expandAdded && snap.Signals.Count > 0)
                    RenderSignalDefTable(sb, snap.Signals, indent: false);
                return;
            }

            // 报文级字段变更
            if (m.FieldChanges.Count > 0)
            {
                sb.AppendLine("| 字段 | 旧值 | 新值 | 破坏性 |");
                sb.AppendLine("|------|------|------|:------:|");
                foreach (var c in m.FieldChanges)
                    sb.AppendLine($"| {c.Field} | {Esc(c.OldValue)} | {Esc(c.NewValue)} | {(c.Breaking ? "⚠️" : "")} |");
                sb.AppendLine();
            }

            // 信号变更
            if (m.SignalDiffs.Count > 0)
            {
                foreach (var sig in m.SignalDiffs)
                    RenderSignal(sb, sig);
            }
        }

        private void RenderSignal(StringBuilder sb, SignalDiff sig)
        {
            var breakingTag = sig.IsBreaking ? " ⚠️" : "";

            if (sig.Kind == ChangeKind.Added || sig.Kind == ChangeKind.Removed)
            {
                sb.AppendLine($"- 信号 {Mark(sig.Kind)} `{sig.SignalName}`{breakingTag}");
                sb.AppendLine();
                // 展开该信号完整定义，供下游开发
                if (_expandAdded && sig.Snapshot != null)
                    RenderSignalDefTable(sb, new List<SignalSnapshot> { sig.Snapshot }, indent: true);
                return;
            }

            // Modified：字段级表格
            sb.AppendLine($"- 信号 🔧 `{sig.SignalName}`{breakingTag}");
            sb.AppendLine();
            sb.AppendLine("  | 字段 | 旧值 | 新值 | 破坏性 |");
            sb.AppendLine("  |------|------|------|:------:|");
            foreach (var c in sig.FieldChanges)
                sb.AppendLine($"  | {c.Field} | {Esc(c.OldValue)} | {Esc(c.NewValue)} | {(c.Breaking ? "⚠️" : "")} |");
            sb.AppendLine();
        }

        /// <summary>渲染一张标准信号定义表（供中间件/应用层照着开发）。</summary>
        private static void RenderSignalDefTable(StringBuilder sb, List<SignalSnapshot> signals, bool indent)
        {
            var pad = indent ? "  " : "";
            sb.AppendLine($"{pad}| 信号 | 起始位 | 位长 | 字节序 | 类型 | Factor | Offset | 最小 | 最大 | 初值 | 单位 | 接收节点 | 值表 | 多路复用 | 多路复用范围 | 注释 |");
            sb.AppendLine($"{pad}|------|:----:|:----:|------|------|------|------|------|------|------|------|------|------|------|------|------|");
            foreach (var s in signals)
                sb.AppendLine($"{pad}| {Esc(s.Name)} | {s.StartBit} | {s.Length} | {DiffFormat.ByteOrder(s.ByteOrder)} | " +
                              $"{DiffFormat.ValueType(s.ValueType)} | {DiffFormat.Num(s.Factor)} | {DiffFormat.Num(s.Offset)} | " +
                              $"{DiffFormat.Num(s.Minimum)} | {DiffFormat.Num(s.Maximum)} | {DiffFormat.Num(s.InitialValue)} | " +
                              $"{Esc(s.Unit)} | {Esc(s.Receiver)} | {Esc(s.ValueTable)} | {Esc(s.Multiplexing)} | " +
                              $"{Esc(s.MultiplexRanges)} | {Esc(s.Comment)} |");
            sb.AppendLine();
        }

        private static void AppendCorruptedCommentWarning(StringBuilder sb, int count)
        {
            if (count <= 0) return;
            sb.AppendLine();
            sb.AppendLine($"> 📄 检测到 **{count} 处注释编码损坏**（新版源文件的中文注释在上游转码时已丢失，非本工具问题；需用正确编码重新导出 DBC 才能恢复）。");
            sb.AppendLine();
        }

        private static string Mark(ChangeKind kind) => kind switch
        {
            ChangeKind.Added => "🟢新增",
            ChangeKind.Removed => "🔴删除",
            ChangeKind.Modified => "🟡变更",
            ChangeKind.Renamed => "🔵疑似重命名/改ID",
            _ => "",
        };

        /// <summary>转义竖线，避免撑破 Markdown 表格；空值显示为 (空)。</summary>
        private static string Esc(string v) =>
            string.IsNullOrEmpty(v) ? "(空)" : v.Replace("|", "\\|");
    }
}
