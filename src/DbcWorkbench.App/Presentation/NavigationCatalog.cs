namespace DbcWorkbench.App.Presentation;

public sealed record NavigationItem(string Id, string Icon, string Title, string Subtitle, string Group = "", string ShortTitle = "");

public static class NavigationCatalog
{
    public static IReadOnlyList<NavigationItem> All { get; } = new[]
    {
        new NavigationItem("editor", "✎", "DBC 编辑", "Untitled.dbc", "工作台", "编辑"),
        new NavigationItem("decoder", "0x", "原始帧解码", "使用当前 DBC", "工作台", "解码"),
        new NavigationItem("diff", "Δ", "版本对比", "未选择文件", "评审与交付", "对比"),
        new NavigationItem("check", "✓", "DBC 体检", "未选择文件", "评审与交付", "体检"),
        new NavigationItem("cgen", "{ }", "生成 C", "未选择文件", "评审与交付", "生成C"),
        new NavigationItem("export", "⇩", "矩阵导出", "未选择文件", "评审与交付", "导出"),
        new NavigationItem("conversion", "↔", "文件转换", "DBC 与 Excel", "文件工具箱", "转换"),
        new NavigationItem("merge", "⇄", "DBC 合并", "按文件顺序合并", "文件工具箱", "合并"),
        new NavigationItem("encoding", "A", "编码转换", "DBC 文本编码", "文件工具箱", "编码"),
        new NavigationItem("analysis", "◎", "总线与拓扑", "负载率与 ECU 通信图", "分析与回放", "拓扑"),
        new NavigationItem("logreplay", "∿", "日志回放", "离线 BLF/ASC/CSV 与曲线", "分析与回放", "回放"),
    };
}
