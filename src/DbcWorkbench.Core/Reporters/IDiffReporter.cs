namespace DbcWorkbench.Core.Reporters
{
    /// <summary>把对比结果写成某种格式的报告文件。</summary>
    public interface IDiffReporter
    {
        /// <param name="diff">对比结果</param>
        /// <param name="outputPath">输出文件路径</param>
        /// <param name="baselineName">旧版文件名（用于报告标题）</param>
        /// <param name="revisedName">新版文件名（用于报告标题）</param>
        void WriteToFile(DbcDiff diff, string outputPath, string baselineName, string revisedName);
    }
}
