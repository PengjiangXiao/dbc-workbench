using System.Text;

namespace DbcWorkbench.Core.Checks
{
    /// <summary>把体检结果渲染成 Markdown。</summary>
    public static class CheckReporter
    {
        public static string RenderMarkdown(CheckReport report, string dbcName)
        {
            var sb = new StringBuilder();
            sb.AppendLine("# DBC 体检报告");
            sb.AppendLine();
            sb.AppendLine($"- 文件：`{dbcName}`");
            sb.AppendLine($"- 结果：**Error {report.ErrorCount}** / Warning {report.WarningCount}");
            sb.AppendLine();

            if (report.Issues.Count == 0)
            {
                sb.AppendLine("> ✅ 未发现问题。");
                return sb.ToString();
            }

            // 按 严重度 → 类别 分组
            foreach (var sev in new[] { IssueSeverity.Error, IssueSeverity.Warning })
            {
                var group = report.Issues.Where(i => i.Severity == sev).ToList();
                if (group.Count == 0) continue;

                var tag = sev == IssueSeverity.Error ? "🔴 Error" : "🟡 Warning";
                sb.AppendLine($"## {tag}（{group.Count}）");
                sb.AppendLine();
                sb.AppendLine("| 类别 | 报文 | 信号 | 说明 |");
                sb.AppendLine("|------|------|------|------|");
                foreach (var i in group)
                    sb.AppendLine($"| {i.Category} | {Esc(i.MessageName)} | {Esc(i.SignalName)} | {Esc(i.Detail)} |");
                sb.AppendLine();
            }

            return sb.ToString();
        }

        private static string Esc(string v) =>
            string.IsNullOrEmpty(v) ? "-" : v.Replace("|", "\\|");
    }
}
