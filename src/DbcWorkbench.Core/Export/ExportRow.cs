using System.Text;
using EasyDbc.Models;

namespace DbcWorkbench.Core.Export
{
    /// <summary>导出用的信号定义表渲染（矩阵总览与节点视角共用）。</summary>
    internal static class ExportRow
    {
        public static void RenderSignalTable(StringBuilder sb, IEnumerable<Signal> signals)
        {
            sb.AppendLine("| 信号 | 起始位 | 位长 | 字节序 | 类型 | Factor | Offset | 最小 | 最大 | 初值 | 单位 | 接收 | 注释 |");
            sb.AppendLine("|------|:----:|:----:|------|------|------|------|------|------|------|------|------|------|");
            foreach (var s in signals)
                sb.AppendLine(
                    $"| {Esc(s.Name)} | {s.StartBit} | {s.Length} | {DiffFormat.ByteOrder(s.ByteOrder)} | " +
                    $"{DiffFormat.ValueType(s.ValueType)} | {DiffFormat.Num(s.Factor)} | {DiffFormat.Num(s.Offset)} | " +
                    $"{DiffFormat.Num(s.Minimum)} | {DiffFormat.Num(s.Maximum)} | {DiffFormat.Num(DiffFormat.SafeInitialValue(s))} | " +
                    $"{Esc(s.Unit)} | {Esc(DiffFormat.JoinArray(s.Receiver))} | {Esc(DiffFormat.SanitizeComment(s.Comment))} |");
            sb.AppendLine();
        }

        public static string Esc(string? v) => string.IsNullOrEmpty(v) ? "-" : v.Replace("|", "\\|");
    }
}
