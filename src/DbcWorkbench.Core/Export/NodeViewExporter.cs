using System.Text;
using EasyDbc.Models;

namespace DbcWorkbench.Core.Export
{
    /// <summary>按节点（ECU）视角导出：该节点发送(Tx)哪些报文、接收(Rx)哪些信号。</summary>
    public static class NodeViewExporter
    {
        public static string Export(Dbc dbc, string nodeName, string dbcName)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"# 节点视角：`{nodeName}`");
            sb.AppendLine();
            sb.AppendLine($"- 文件：`{dbcName}`");
            sb.AppendLine();

            var messages = dbc.Messages.ToList();

            // Tx：该节点作为发送方的报文
            var tx = messages
                .Where(m => m.Transmitter == nodeName
                    || (m.AdditionalTransmitters?.Contains(nodeName) ?? false))
                .OrderBy(m => m.ID)
                .ToList();
            sb.AppendLine($"## 发送 Tx（{tx.Count} 帧）");
            sb.AppendLine();
            if (tx.Count > 0)
            {
                sb.AppendLine("| 报文 | ID | 帧格式 | DLC | 周期 | 信号数 |");
                sb.AppendLine("|------|------|------|:----:|:----:|:----:|");
                foreach (var m in tx)
                    sb.AppendLine($"| {Esc(m.Name)} | {DiffFormat.Hex(m.ID)} | {DiffFormat.FrameFormat(m.IsExtID)} | {m.DLC} | {Esc(DiffFormat.CycleTime(m))} | {m.Signals.Count} |");
                sb.AppendLine();
            }
            else sb.AppendLine("_（无）_\n");

            // Rx：该节点作为接收方的信号
            var rx = messages
                .SelectMany(m => m.Signals.Select(s => (m, s)))
                .Where(t => t.s.Receiver != null && t.s.Receiver.Contains(nodeName))
                .OrderBy(t => t.m.ID).ToList();
            sb.AppendLine($"## 接收 Rx（{rx.Count} 信号）");
            sb.AppendLine();
            if (rx.Count > 0)
            {
                sb.AppendLine("| 报文 | 信号 | 起始位 | 位长 | 字节序 | 类型 | Factor | Offset | 单位 |");
                sb.AppendLine("|------|------|:----:|:----:|------|------|------|------|------|");
                foreach (var (m, s) in rx)
                    sb.AppendLine($"| {Esc(m.Name)} | {Esc(s.Name)} | {s.StartBit} | {s.Length} | {DiffFormat.ByteOrder(s.ByteOrder)} | {DiffFormat.ValueType(s.ValueType)} | {DiffFormat.Num(s.Factor)} | {DiffFormat.Num(s.Offset)} | {Esc(s.Unit)} |");
                sb.AppendLine();
            }
            else sb.AppendLine("_（无）_\n");

            if (tx.Count == 0 && rx.Count == 0)
                sb.AppendLine($"> ⚠️ 未找到节点 `{nodeName}` 的收发（请确认节点名，或该节点在本 DBC 无收发定义）。");

            return sb.ToString();
        }

        private static string Esc(string? v) => string.IsNullOrEmpty(v) ? "-" : v.Replace("|", "\\|");
    }
}
