namespace DbcWorkbench.App.Presentation;

public sealed record NavigationItem(string Id, string Icon, string Title, string Subtitle);

public static class NavigationCatalog
{
    public static IReadOnlyList<NavigationItem> All { get; } = new[]
    {
        new NavigationItem("editor", "✎", "DBC 编辑", "Untitled.dbc"),
        new NavigationItem("decoder", "0x", "原始帧解码", "使用当前 DBC"),
        new NavigationItem("diff", "Δ", "版本对比", "未选择文件"),
        new NavigationItem("check", "✓", "DBC 体检", "未选择文件"),
        new NavigationItem("cgen", "{ }", "生成 C", "未选择文件"),
        new NavigationItem("export", "⇩", "矩阵导出", "未选择文件"),
        new NavigationItem("conversion", "↔", "文件转换", "DBC 与 Excel"),
        new NavigationItem("merge", "⇄", "DBC 合并", "按文件顺序合并"),
        new NavigationItem("encoding", "A", "编码转换", "DBC 文本编码"),
    };
}
