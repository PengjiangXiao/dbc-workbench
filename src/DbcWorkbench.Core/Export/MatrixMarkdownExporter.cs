using System.Text;
using EasyDbc.Models;

namespace DbcWorkbench.Core.Export
{
    /// <summary>把单个 DBC 导成 Markdown 矩阵总览（每报文一节 + 信号定义表）。</summary>
    public static class MatrixMarkdownExporter
    {
        public static string Export(Dbc dbc, string dbcName)
        {
            var sb = new StringBuilder();
            var messages = dbc.Messages.ToList();
            int sigCount = messages.Sum(m => m.Signals.Count);

            sb.AppendLine("# DBC 矩阵总览");
            sb.AppendLine();
            sb.AppendLine($"- 文件：`{dbcName}`");
            sb.AppendLine($"- 报文 {messages.Count} · 信号 {sigCount} · 节点 {dbc.Nodes.Count()}");
            sb.AppendLine();

            foreach (var m in messages.OrderBy(m => m.ID))
            {
                sb.AppendLine($"## `{m.Name}`（{DiffFormat.Hex(m.ID)}）");
                sb.AppendLine();
                sb.AppendLine($"- {DiffFormat.FrameFormat(m.IsExtID)}｜DLC {m.DLC}｜发送 {Esc(m.Transmitter)}｜周期 {Esc(DiffFormat.CycleTime(m))}");
                sb.AppendLine();
                if (m.Signals.Count > 0)
                    ExportRow.RenderSignalTable(sb, m.Signals);
            }

            return sb.ToString();
        }

        private static string Esc(string? v) => string.IsNullOrEmpty(v) ? "-" : v.Replace("|", "\\|");
    }
}
