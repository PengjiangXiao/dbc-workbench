using System.IO;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DbcWorkbench.App.Presentation;

namespace DbcWorkbench.App.Services;

internal static class VisualPreviewCapture
{
    private sealed record PreviewEntry(string FileName, string Title, string Subtitle, int Width, int Height);

    public static async Task RunAsync(string outputDir)
    {
        Directory.CreateDirectory(outputDir);

        var window = new MainWindow(() => true)
        {
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -32000,
            Top = -32000,
            Width = 1440,
            Height = 900,
        };
        window.Show();
        await FlushRenderAsync(window);

        var entries = new List<PreviewEntry>();
        try
        {
            var workspace = (StudioWorkspace)typeof(MainWindow)
                .GetField("_workspace", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
            MethodInfo refreshDoc = typeof(MainWindow).GetMethod("RefreshDocument", BindingFlags.Instance | BindingFlags.NonPublic)!;

            var navList = Find<ListBox>(window, "NavigationList");

            // Load classic EV sample
            workspace.Open(SampleCatalog.ResolveSamplePath("ev_powertrain_classic.dbc"));
            refreshDoc.Invoke(window, null);
            await FlushRenderAsync(window);

            // 1. Editor Light & Dark (1440x900)
            navList.SelectedItem = NavigationCatalog.All.Single(i => i.Id == "editor");
            ThemeManager.ApplyTheme(AppTheme.Light, window);
            await FlushRenderAsync(window);
            entries.Add(Capture(window, outputDir, "01_editor_light_1440.png", "DBC 编辑器 · 浅色 (1440×900)", "Daylight Slate · 报文/信号/位布局矩阵"));

            ThemeManager.ApplyTheme(AppTheme.Dark, window);
            Find<Button>(window, "ThemeToggleButton").Content = "☀ 浅色";
            await FlushRenderAsync(window);
            entries.Add(Capture(window, outputDir, "01_editor_dark_1440.png", "DBC 编辑器 · 深色 (1440×900)", "Obsidian Dark · 夜间模式位布局与检视器"));

            // 2. J1939 + ADAS Advanced Tab (Light 1440x900)
            ThemeManager.ApplyTheme(AppTheme.Light, window);
            Find<Button>(window, "ThemeToggleButton").Content = "☾ 深色";
            workspace.Open(SampleCatalog.ResolveSamplePath("j1939_heavy_truck.dbc"));
            refreshDoc.Invoke(window, null);
            Find<TabControl>(window, "EditorInspectorTabs").SelectedIndex = 0;
            await FlushRenderAsync(window);
            entries.Add(Capture(window, outputDir, "02_editor_j1939_light_1440.png", "J1939 PGN 解码徽章 (1440×900)", "29位扩展ID自动解析 Priority / PGN / SA"));

            workspace.Open(SampleCatalog.ResolveSamplePath("adas_canfd_64b.dbc"));
            refreshDoc.Invoke(window, null);
            Find<TabControl>(window, "EditorInspectorTabs").SelectedIndex = 3; // 高级 Tab
            await FlushRenderAsync(window);
            entries.Add(Capture(window, outputDir, "02_editor_advanced_light_1440.png", "高级实体编辑 · SIG_GROUP_ & BA_ (1440×900)", "CAN FD 64B + 信号组 + 自定义属性编辑"));

            // Switch back to classic EV for Decoder, Analysis, LogReplay
            workspace.Open(SampleCatalog.ResolveSamplePath("ev_powertrain_classic.dbc"));
            refreshDoc.Invoke(window, null);

            // 3. Decoder & Reverse Encoder
            navList.SelectedItem = NavigationCatalog.All.Single(i => i.Id == "decoder");
            Find<TabControl>(window, "DecoderModeTabs").SelectedIndex = 1;
            Find<Button>(window, "EncodeButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await FlushRenderAsync(window);
            entries.Add(Capture(window, outputDir, "03_encoder_light_1440.png", "反向组帧器 · 浅色 (1440×900)", "物理值/枚举 -> Hex 载荷生成与位布局"));

            ThemeManager.ApplyTheme(AppTheme.Dark, window);
            Find<Button>(window, "ThemeToggleButton").Content = "☀ 浅色";
            await FlushRenderAsync(window);
            entries.Add(Capture(window, outputDir, "03_encoder_dark_1440.png", "反向组帧器 · 深色 (1440×900)", "Obsidian Dark 反向组帧与位布局"));

            // 4. Bus Analysis & Topology
            ThemeManager.ApplyTheme(AppTheme.Light, window);
            Find<Button>(window, "ThemeToggleButton").Content = "☾ 深色";
            navList.SelectedItem = NavigationCatalog.All.Single(i => i.Id == "analysis");
            await FlushRenderAsync(window);
            entries.Add(Capture(window, outputDir, "04_analysis_light_1440.png", "总线负载与 ECU 拓扑 · 浅色 (1440×900)", "ISO 11898 负载率 KPI 进度条与交互拓扑"));

            ThemeManager.ApplyTheme(AppTheme.Dark, window);
            Find<Button>(window, "ThemeToggleButton").Content = "☀ 浅色";
            await FlushRenderAsync(window);
            entries.Add(Capture(window, outputDir, "04_analysis_dark_1440.png", "总线负载与 ECU 拓扑 · 深色 (1440×900)", "Obsidian Dark 拓扑视图与负载明细"));

            // 5. Log Replay
            navList.SelectedItem = NavigationCatalog.All.Single(i => i.Id == "logreplay");
            string ascPath = SampleCatalog.ResolveSamplePath("ev_drive_cycle.asc");
            Find<TextBox>(window, "LogFilePathTextBox").Text = ascPath;
            var replayTask = (Task)typeof(MainWindow)
                .GetMethod("ReplayLogAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(window, new object[] { ascPath })!;
            await replayTask;
            await FlushRenderAsync(window);
            entries.Add(Capture(window, outputDir, "05_logreplay_dark_1440.png", "CAN 日志回放与波形 · 深色 (1440×900)", "多信号归一化叠加波形 + 缩放平移"));

            ThemeManager.ApplyTheme(AppTheme.Light, window);
            Find<Button>(window, "ThemeToggleButton").Content = "☾ 深色";
            await FlushRenderAsync(window);
            entries.Add(Capture(window, outputDir, "05_logreplay_light_1440.png", "CAN 日志回放与波形 · 浅色 (1440×900)", "零重叠双行图例与交叉十字读数栏"));

            // 6. Conversion & OEM Templates
            navList.SelectedItem = NavigationCatalog.All.Single(i => i.Id == "conversion");
            Find<ComboBox>(window, "ConversionExcelTemplateComboBox").SelectedIndex = 1;
            await FlushRenderAsync(window);
            entries.Add(Capture(window, outputDir, "06_conversion_light_1440.png", "文件转换 & OEM Excel 模板 (1440×900)", "支持标准工作簿与自定义 OEM 列映射 JSON"));

            // 7. Ctrl+K Quick Search in Dark Mode
            ThemeManager.ApplyTheme(AppTheme.Dark, window);
            Find<Button>(window, "ThemeToggleButton").Content = "☀ 浅色";
            navList.SelectedItem = NavigationCatalog.All.Single(i => i.Id == "editor");
            typeof(MainWindow).GetMethod("OpenQuickSearch", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, null);
            Find<TextBox>(window, "QuickSearchInputTextBox").Text = "BMS";
            await FlushRenderAsync(window);
            entries.Add(Capture(window, outputDir, "07_quicksearch_dark_1440.png", "Ctrl+K 全局快速检索 · 深色 (1440×900)", "跨页面/报文/ID/信号瞬时跳转"));
            typeof(MainWindow).GetMethod("CloseQuickSearch", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, null);

            // 8. Compact 1280x800 Light Mode Check
            ThemeManager.ApplyTheme(AppTheme.Light, window);
            Find<Button>(window, "ThemeToggleButton").Content = "☾ 深色";
            window.Width = 1280;
            window.Height = 800;
            await FlushRenderAsync(window);
            entries.Add(Capture(window, outputDir, "08_editor_compact_1280.png", "1280×800 紧凑窗口适配检验", "验证小分辨率下无裁切、无重叠"));

            // 9. C Codegen Light & Dark (1440x900)
            window.Width = 1440;
            window.Height = 900;
            navList.SelectedItem = NavigationCatalog.All.Single(i => i.Id == "cgen");
            Find<Button>(window, "CgenUseCurrentButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Find<Button>(window, "RunCgenButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Task.Delay(250);
            await FlushRenderAsync(window);
            entries.Add(Capture(window, outputDir, "09_cgen_light_1440.png", "生成 C 预览 · 浅色 (1440×900)", "浅色高对比度代码阅读区"));

            ThemeManager.ApplyTheme(AppTheme.Dark, window);
            Find<Button>(window, "ThemeToggleButton").Content = "☀ 浅色";
            await FlushRenderAsync(window);
            entries.Add(Capture(window, outputDir, "09_cgen_dark_1440.png", "生成 C 预览 · 深色 (1440×900)", "深色高对比度代码阅读区"));

            // 10. Collapsed Sidebar with Short Labels (Dark & Light)
            Find<Button>(window, "SidebarToggleButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await FlushRenderAsync(window);
            entries.Add(Capture(window, outputDir, "10_collapsed_sidebar_dark_1440.png", "收起侧边栏 · 简称模式 (深色)", "图标 + 2~3 字简称，分组分隔线无裁切"));

            ThemeManager.ApplyTheme(AppTheme.Light, window);
            Find<Button>(window, "ThemeToggleButton").Content = "☾ 深色";
            await FlushRenderAsync(window);
            entries.Add(Capture(window, outputDir, "10_collapsed_sidebar_light_1440.png", "收起侧边栏 · 简称模式 (浅色)", "图标 + 2~3 字简称，分组分隔线无裁切"));

            WriteGalleryHtml(outputDir, entries);
        }
        finally
        {
            window.Close();
        }
    }

    private static PreviewEntry Capture(Window window, string outputDir, string fileName, string title, string subtitle)
    {
        int width = Math.Max(1, (int)Math.Round(window.ActualWidth > 0 ? window.ActualWidth : window.Width));
        int height = Math.Max(1, (int)Math.Round(window.ActualHeight > 0 ? window.ActualHeight : window.Height));

        var rtb = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(window);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(rtb));
        string fullPath = Path.Combine(outputDir, fileName);
        using (var fs = new FileStream(fullPath, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            encoder.Save(fs);
        }

        return new PreviewEntry(fileName, title, subtitle, width, height);
    }

    private static async Task FlushRenderAsync(Window window)
    {
        window.UpdateLayout();
        await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Render);
        await Task.Delay(60);
        window.UpdateLayout();
        await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Background);
    }

    private static void WriteGalleryHtml(string outputDir, IReadOnlyList<PreviewEntry> entries)
    {
        var sb = new StringBuilder();
        sb.AppendLine("<!DOCTYPE html><html lang=\"zh-CN\"><head><meta charset=\"utf-8\" />");
        sb.AppendLine("<title>DBC Workbench UI Visual QA Gallery</title>");
        sb.AppendLine("<style>");
        sb.AppendLine("body{margin:0;padding:24px;font-family:'Segoe UI','Microsoft YaHei UI',sans-serif;background:#0f131a;color:#f1f5f9;}");
        sb.AppendLine("h1{margin:0 0 6px;font-size:22px;} p.meta{margin:0 0 22px;color:#94a3b8;font-size:13px;}");
        sb.AppendLine(".grid{display:grid;grid-template-columns:repeat(auto-fit,minmax(640px,1fr));gap:20px;}");
        sb.AppendLine(".card{background:#1a212e;border:1px solid #2b3548;border-radius:10px;overflow:hidden;}");
        sb.AppendLine(".card-head{padding:12px 16px;border-bottom:1px solid #2b3548;display:flex;justify-content:space-between;align-items:center;}");
        sb.AppendLine(".card-title{font-weight:600;font-size:14px;} .card-sub{color:#94a3b8;font-size:12px;margin-top:2px;}");
        sb.AppendLine(".badge{background:#242e40;color:#38bdf8;font-size:11px;padding:3px 8px;border-radius:99px;}");
        sb.AppendLine("img{display:block;width:100%;height:auto;background:#141a24;}");
        sb.AppendLine("</style></head><body>");
        sb.AppendLine("<h1>DBC Workbench — Fluent Precision 双主题视觉验收画廊</h1>");
        sb.AppendLine($"<p class=\"meta\">共渲染 {entries.Count} 张原生 WPF 实机截图（Light + Dark + 1280×800 适配）</p>");
        sb.AppendLine("<div class=\"grid\">");
        foreach (PreviewEntry e in entries)
        {
            sb.AppendLine("<div class=\"card\">");
            sb.AppendLine($"<div class=\"card-head\"><div><div class=\"card-title\">{System.Net.WebUtility.HtmlEncode(e.Title)}</div><div class=\"card-sub\">{System.Net.WebUtility.HtmlEncode(e.Subtitle)}</div></div><span class=\"badge\">{e.Width}×{e.Height}</span></div>");
            sb.AppendLine($"<img src=\"{e.FileName}\" alt=\"{System.Net.WebUtility.HtmlEncode(e.Title)}\" />");
            sb.AppendLine("</div>");
        }
        sb.AppendLine("</div></body></html>");
        File.WriteAllText(Path.Combine(outputDir, "gallery.html"), sb.ToString(), Encoding.UTF8);
    }

    private static T Find<T>(FrameworkElement root, string name) where T : FrameworkElement =>
        (T)(root.FindName(name) ?? throw new InvalidOperationException($"找不到控件 {name}"));
}
