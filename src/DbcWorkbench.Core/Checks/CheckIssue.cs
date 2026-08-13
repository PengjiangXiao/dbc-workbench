namespace DbcWorkbench.Core.Checks
{
    public enum IssueSeverity
    {
        Error,   // 会导致打解包出错 / 数据丢失
        Warning, // 可疑、建议核对，不一定错
    }

    /// <summary>一条体检发现。</summary>
    public class CheckIssue
    {
        public IssueSeverity Severity { get; set; }
        public string Category { get; set; } = string.Empty;   // 位重叠 / 越界 / 重复 / 悬空节点 / 可疑值 / 注释损坏
        public string MessageName { get; set; } = string.Empty;
        public string SignalName { get; set; } = string.Empty; // 报文级问题留空
        public string Detail { get; set; } = string.Empty;
    }

    public class CheckReport
    {
        public List<CheckIssue> Issues { get; set; } = new();
        public int ErrorCount => Issues.Count(i => i.Severity == IssueSeverity.Error);
        public int WarningCount => Issues.Count(i => i.Severity == IssueSeverity.Warning);
    }
}
