using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using DbcWorkbench.App.Services;
using DbcWorkbench.Core.Analysis;
using Path = System.Windows.Shapes.Path;

namespace DbcWorkbench.App.Controls;

public partial class NetworkTopologyControl : UserControl
{
    private static readonly SolidColorBrush NodeBgLight = Freeze(Color.FromRgb(0xFF, 0xFF, 0xFF));
    private static readonly SolidColorBrush NodeSelectedBgLight = Freeze(Color.FromRgb(0xE2, 0xF1, 0xFA));
    private static readonly SolidColorBrush NodeIsolatedBgLight = Freeze(Color.FromRgb(0xF3, 0xF4, 0xF6));
    private static readonly SolidColorBrush NodeBorderLight = Freeze(Color.FromRgb(0xC2, 0xC8, 0xD1));
    private static readonly SolidColorBrush TxLight = Freeze(Color.FromRgb(0x14, 0x7F, 0xC1));
    private static readonly SolidColorBrush RxLight = Freeze(Color.FromRgb(0x2E, 0x8B, 0x57));
    private static readonly SolidColorBrush DefaultEdgeLight = Freeze(Color.FromRgb(0x9A, 0xA3, 0xAF));
    private static readonly SolidColorBrush TextDarkLight = Freeze(Color.FromRgb(0x20, 0x21, 0x24));
    private static readonly SolidColorBrush TextMutedLight = Freeze(Color.FromRgb(0x6B, 0x70, 0x78));

    private NetworkTopology? _topology;
    private string? _selectedNodeName;
    private double _zoom = 1.0;
    private double _panX;
    private double _panY;
    private bool _isPanning;
    private Point _panAnchor;

    public NetworkTopologyControl()
    {
        InitializeComponent();
        Loaded += (_, _) => ThemeManager.ThemeChanged += OnThemeChanged;
        Unloaded += (_, _) => ThemeManager.ThemeChanged -= OnThemeChanged;
    }

    private void OnThemeChanged(AppTheme _) => Render();

    private Brush NodeBgBrush => ResolveBrush("SurfaceBrush", NodeBgLight);
    private Brush NodeSelectedBgBrush => ResolveBrush("SelectionBrush", NodeSelectedBgLight);
    private Brush NodeIsolatedBgBrush => ResolveBrush("CardBrush", NodeIsolatedBgLight);
    private Brush NodeBorderBrush => ResolveBrush("LineBrush", NodeBorderLight);
    private Brush TxBrush => ResolveBrush("PrimaryBrush", TxLight);
    private Brush RxBrush => ResolveBrush("SuccessBrush", RxLight);
    private Brush DefaultEdgeBrush => ResolveBrush("MutedBrush", DefaultEdgeLight);
    private Brush TextDarkBrush => ResolveBrush("TextBrush", TextDarkLight);
    private Brush TextMutedBrush => ResolveBrush("MutedBrush", TextMutedLight);

    private Brush ResolveBrush(string key, Brush fallback)
        => TryFindResource(key) as Brush ?? Application.Current?.TryFindResource(key) as Brush ?? fallback;

    public event Action<string?>? NodeSelected;

    public string? SelectedNodeName => _selectedNodeName;

    public void SetTopology(NetworkTopology? topology)
    {
        _topology = topology;
        if (_topology == null || !_topology.Nodes.Any(n => string.Equals(n.Name, _selectedNodeName, StringComparison.Ordinal)))
            _selectedNodeName = null;
        ResetView();
    }

    public void ResetView()
    {
        _zoom = 1.0;
        _panX = 0;
        _panY = 0;
        if (ZoomPercentText != null)
            ZoomPercentText.Text = "100%";
        Render();
    }

    private void ResetViewButton_Click(object sender, RoutedEventArgs e) => ResetView();

    private void TopologyCanvas_SizeChanged(object sender, SizeChangedEventArgs e) => Render();

    private void TopologyCanvas_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        double factor = e.Delta > 0 ? 1.15 : 1.0 / 1.15;
        double nextZoom = Math.Clamp(_zoom * factor, 0.5, 2.5);
        if (Math.Abs(nextZoom - _zoom) < 1e-4) return;
        _zoom = nextZoom;
        ZoomPercentText.Text = $"{_zoom * 100:0}%";
        Render();
    }

    private void TopologyCanvas_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (Equals(e.OriginalSource, TopologyCanvas))
        {
            if (e.ClickCount >= 2)
            {
                ResetView();
                return;
            }
            _isPanning = true;
            _panAnchor = e.GetPosition(TopologyCanvas);
            TopologyCanvas.CaptureMouse();
            if (_selectedNodeName != null)
            {
                _selectedNodeName = null;
                NodeSelected?.Invoke(null);
                Render();
            }
        }
    }

    private void TopologyCanvas_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_isPanning) return;
        Point cur = e.GetPosition(TopologyCanvas);
        _panX += cur.X - _panAnchor.X;
        _panY += cur.Y - _panAnchor.Y;
        _panAnchor = cur;
        Render();
    }

    private void TopologyCanvas_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isPanning) return;
        _isPanning = false;
        TopologyCanvas.ReleaseMouseCapture();
    }

    private void Render()
    {
        TopologyCanvas.Children.Clear();
        if (_topology == null || _topology.Nodes.Count == 0)
        {
            SelectionSummaryText.Text = "当前文档没有声明 ECU 节点";
            return;
        }

        double width = TopologyCanvas.ActualWidth > 40 ? TopologyCanvas.ActualWidth : 640;
        double height = TopologyCanvas.ActualHeight > 40 ? TopologyCanvas.ActualHeight : 360;

        int count = _topology.Nodes.Count;
        double cx = width / 2.0 + _panX;
        double cy = height / 2.0 + _panY;
        double nodeW = Math.Clamp(116 - Math.Max(0, count - 6) * 4, 78, 120) * Math.Clamp(_zoom, 0.75, 1.35);
        double nodeH = 48 * Math.Clamp(_zoom, 0.75, 1.35);
        double rx = Math.Max(60, (width - nodeW - 48) / 2.0) * _zoom;
        double ry = Math.Max(50, (height - nodeH - 44) / 2.0) * _zoom;

        var positions = new Dictionary<string, Point>(StringComparer.Ordinal);
        if (count == 1)
        {
            positions[_topology.Nodes[0].Name] = new Point(cx, cy);
        }
        else
        {
            for (int i = 0; i < count; i++)
            {
                double angle = -Math.PI / 2.0 + (2.0 * Math.PI * i / count);
                positions[_topology.Nodes[i].Name] = new Point(
                    cx + rx * Math.Cos(angle),
                    cy + ry * Math.Sin(angle));
            }
        }

        // Draw edges first
        var linkSet = _topology.Links
            .Select(l => (l.SourceNode, l.TargetNode))
            .ToHashSet();

        foreach (TopologyLink link in _topology.Links)
        {
            if (!positions.TryGetValue(link.SourceNode, out Point p1)
                || !positions.TryGetValue(link.TargetNode, out Point p2))
                continue;

            bool hasReverse = linkSet.Contains((link.TargetNode, link.SourceNode));
            bool isSelectedTx = string.Equals(link.SourceNode, _selectedNodeName, StringComparison.Ordinal);
            bool isSelectedRx = string.Equals(link.TargetNode, _selectedNodeName, StringComparison.Ordinal);
            bool dimmed = _selectedNodeName != null && !isSelectedTx && !isSelectedRx;

            Brush stroke = isSelectedTx ? TxBrush
                : isSelectedRx ? RxBrush
                : DefaultEdgeBrush;

            DrawCurvedLink(p1, p2, hasReverse, nodeW, nodeH, link, stroke, dimmed, isSelectedTx || isSelectedRx);
        }

        // Draw nodes
        foreach (TopologyNode node in _topology.Nodes)
        {
            Point center = positions[node.Name];
            bool isSelected = string.Equals(node.Name, _selectedNodeName, StringComparison.Ordinal);
            var border = new Border
            {
                Width = nodeW,
                Height = nodeH,
                CornerRadius = new CornerRadius(7),
                Background = isSelected ? NodeSelectedBgBrush : (node.IsIsolated ? NodeIsolatedBgBrush : NodeBgBrush),
                BorderBrush = isSelected ? TxBrush : NodeBorderBrush,
                BorderThickness = new Thickness(isSelected ? 2 : 1.2),
                Cursor = Cursors.Hand,
                ToolTip = string.IsNullOrWhiteSpace(node.Comment)
                    ? $"{node.Name} · Tx {node.TxMessageCount} / Rx {node.RxMessageCount}"
                    : $"{node.Name}：{node.Comment}\nTx {node.TxMessageCount} 报文 ({node.TxNominalLoadPercent:F2}%) · Rx {node.RxMessageCount} 报文",
                Child = new StackPanel
                {
                    VerticalAlignment = VerticalAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Children =
                    {
                        new TextBlock
                        {
                            Text = node.Name,
                            FontWeight = FontWeights.SemiBold,
                            FontSize = 12,
                            Foreground = TextDarkBrush,
                            HorizontalAlignment = HorizontalAlignment.Center,
                            TextTrimming = TextTrimming.CharacterEllipsis,
                            MaxWidth = nodeW - 12,
                        },
                        new TextBlock
                        {
                            Text = $"Tx {node.TxMessageCount} · Rx {node.RxMessageCount}",
                            FontSize = 10,
                            Foreground = TextMutedBrush,
                            HorizontalAlignment = HorizontalAlignment.Center,
                            Margin = new Thickness(0, 2, 0, 0),
                        },
                    },
                },
            };

            string nodeName = node.Name;
            border.MouseLeftButtonDown += (_, e) =>
            {
                e.Handled = true;
                _selectedNodeName = string.Equals(_selectedNodeName, nodeName, StringComparison.Ordinal)
                    ? null
                    : nodeName;
                NodeSelected?.Invoke(_selectedNodeName);
                Render();
            };

            Canvas.SetLeft(border, center.X - nodeW / 2.0);
            Canvas.SetTop(border, center.Y - nodeH / 2.0);
            TopologyCanvas.Children.Add(border);
        }

        UpdateSummaryBar();
    }

    private void DrawCurvedLink(
        Point p1,
        Point p2,
        bool hasReverse,
        double nodeW,
        double nodeH,
        TopologyLink link,
        Brush stroke,
        bool dimmed,
        bool emphasized)
    {
        Vector dir = p2 - p1;
        double len = dir.Length;
        if (len < 1) return;
        dir /= len;

        // Trim endpoints to box boundary
        double startOffset = ComputeBoxRadius(dir, nodeW / 2.0, nodeH / 2.0) + 2;
        double endOffset = ComputeBoxRadius(-dir, nodeW / 2.0, nodeH / 2.0) + 6;
        if (len <= startOffset + endOffset + 10) return;

        Point start = p1 + dir * startOffset;
        Point end = p2 - dir * endOffset;

        Vector normal = new(-dir.Y, dir.X);
        double curveOffset = hasReverse ? 24.0 : 10.0;
        Point mid = new((start.X + end.X) / 2.0, (start.Y + end.Y) / 2.0);
        Point control = mid + normal * curveOffset;

        var figure = new PathFigure { StartPoint = start };
        figure.Segments.Add(new QuadraticBezierSegment(control, end, true));
        var geometry = new PathGeometry();
        geometry.Figures.Add(figure);

        var path = new Path
        {
            Data = geometry,
            Stroke = stroke,
            StrokeThickness = emphasized ? 2.2 : 1.3,
            Opacity = dimmed ? 0.22 : 0.9,
            ToolTip = $"{link.SourceNode} → {link.TargetNode}\n报文 ({link.MessageNames.Count})：{string.Join(", ", link.MessageNames)}\n信号数：{link.SignalCount}",
        };
        TopologyCanvas.Children.Add(path);

        // Arrowhead aligned with tangent at end (end - control)
        Vector tangent = end - control;
        if (tangent.Length > 0.1) tangent.Normalize();
        else tangent = dir;
        Vector perp = new(-tangent.Y, tangent.X);
        Point tip = end + tangent * 4;
        Point leftWing = end - tangent * 7 + perp * 4;
        Point rightWing = end - tangent * 7 - perp * 4;

        var arrow = new Polygon
        {
            Points = new PointCollection { tip, leftWing, rightWing },
            Fill = stroke,
            Opacity = dimmed ? 0.22 : 0.95,
        };
        TopologyCanvas.Children.Add(arrow);

        if (!dimmed)
        {
            // Point on quadratic bezier at t=0.5: 0.25*start + 0.5*control + 0.25*end
            Point labelPos = new(
                0.25 * start.X + 0.5 * control.X + 0.25 * end.X,
                0.25 * start.Y + 0.5 * control.Y + 0.25 * end.Y);
            var badge = new Border
            {
                Background = NodeBgBrush,
                BorderBrush = stroke,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(5, 1, 5, 1),
                IsHitTestVisible = false,
                Child = new TextBlock
                {
                    Text = $"{link.MessageNames.Count}",
                    FontSize = 9,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = stroke,
                },
            };
            Canvas.SetLeft(badge, labelPos.X - 9);
            Canvas.SetTop(badge, labelPos.Y - 8);
            TopologyCanvas.Children.Add(badge);
        }
    }

    private void UpdateSummaryBar()
    {
        if (_topology == null) return;
        if (string.IsNullOrEmpty(_selectedNodeName))
        {
            SelectionSummaryText.Text = string.Create(
                CultureInfo.InvariantCulture,
                $"共 {_topology.Nodes.Count} 个 ECU 节点 · {_topology.Links.Count} 条通信链路（点击节点高亮 Tx/Rx）");
            return;
        }

        TopologyNode? node = _topology.Nodes.FirstOrDefault(n =>
            string.Equals(n.Name, _selectedNodeName, StringComparison.Ordinal));
        if (node == null) return;

        int outLinks = _topology.Links.Count(l => string.Equals(l.SourceNode, node.Name, StringComparison.Ordinal));
        int inLinks = _topology.Links.Count(l => string.Equals(l.TargetNode, node.Name, StringComparison.Ordinal));
        SelectionSummaryText.Text = string.Create(
            CultureInfo.InvariantCulture,
            $"{node.Name}：发送 {node.TxMessageCount} 报文 / {node.TxSignalCount} 信号 ({node.TxNominalLoadPercent:F2}%) · 接收 {node.RxMessageCount} 报文 / {node.RxSignalCount} 信号 · 出边 {outLinks} / 入边 {inLinks}");
    }

    private static double ComputeBoxRadius(Vector dir, double halfW, double halfH)
    {
        double tx = Math.Abs(dir.X) > 1e-6 ? halfW / Math.Abs(dir.X) : double.PositiveInfinity;
        double ty = Math.Abs(dir.Y) > 1e-6 ? halfH / Math.Abs(dir.Y) : double.PositiveInfinity;
        return Math.Min(tx, ty);
    }

    private static SolidColorBrush Freeze(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
