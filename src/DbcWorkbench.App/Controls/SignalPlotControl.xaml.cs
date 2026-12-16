using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using DbcWorkbench.App.Services;
using DbcWorkbench.Core.Replay;

namespace DbcWorkbench.App.Controls;

public partial class SignalPlotControl : UserControl
{
    private static readonly Color[] SeriesColorsLight =
    {
        Color.FromRgb(0x0B, 0x74, 0xDE), // Blue
        Color.FromRgb(0xD9, 0x77, 0x06), // Amber
        Color.FromRgb(0x10, 0xB9, 0x81), // Emerald
        Color.FromRgb(0xDC, 0x26, 0x26), // Red
        Color.FromRgb(0x8B, 0x5C, 0xF6), // Violet
        Color.FromRgb(0x06, 0xB6, 0xD4), // Cyan
    };

    private static readonly Color[] SeriesColorsDark =
    {
        Color.FromRgb(0x38, 0xBD, 0xF8), // Sky
        Color.FromRgb(0xFB, 0xBF, 0x24), // Amber
        Color.FromRgb(0x34, 0xD3, 0x99), // Emerald
        Color.FromRgb(0xF8, 0x71, 0x71), // Red
        Color.FromRgb(0xA7, 0x8B, 0xFA), // Violet
        Color.FromRgb(0x22, 0xD3, 0xEE), // Cyan
    };

    private const string DefaultReadoutHint = "滚轮缩放时间轴 · 拖拽平移 · 悬停查看精确信号读数";

    private static readonly SolidColorBrush GridLineLight = Freeze(Color.FromRgb(0xEB, 0xEE, 0xF2));
    private static readonly SolidColorBrush AxisLight = Freeze(Color.FromRgb(0xB8, 0xC0, 0xCC));
    private static readonly SolidColorBrush TextMutedLight = Freeze(Color.FromRgb(0x64, 0x74, 0x8B));
    private static readonly SolidColorBrush CrosshairLight = Freeze(Color.FromRgb(0x64, 0x74, 0x8B));

    private IReadOnlyList<SignalTimeSeries> _series = Array.Empty<SignalTimeSeries>();
    private bool _normalizedOverlay = true;
    private double _fullMinTime;
    private double _fullMaxTime;
    private double _minTime;
    private double _maxTime;
    private bool _isZoomed;
    private double _globalMinVal;
    private double _globalMaxVal;
    private Line? _crosshairLine;
    private bool _isPanning;
    private Point _panStartPoint;
    private double _panStartMinTime;
    private double _panStartMaxTime;

    public SignalPlotControl()
    {
        InitializeComponent();
        Loaded += (_, _) => ThemeManager.ThemeChanged += OnThemeChanged;
        Unloaded += (_, _) => ThemeManager.ThemeChanged -= OnThemeChanged;
    }

    private void OnThemeChanged(AppTheme _) => Render();

    private Brush GridLineBrush => ResolveBrush("GridLineBrush", GridLineLight);
    private Brush AxisBrush => ResolveBrush("LineBrush", AxisLight);
    private Brush TextMutedBrush => ResolveBrush("MutedBrush", TextMutedLight);
    private Brush CrosshairBrush => ResolveBrush("MutedBrush", CrosshairLight);
    private Brush ResolveBrush(string key, Brush fallback)
        => TryFindResource(key) as Brush ?? Application.Current?.TryFindResource(key) as Brush ?? fallback;

    public void SetSeries(IReadOnlyList<SignalTimeSeries> selectedSeries, bool normalizedOverlay)
    {
        _series = selectedSeries.Take(6).ToList();
        _normalizedOverlay = normalizedOverlay;
        ResetZoomInternal(render: true);
    }

    public void ResetZoom() => ResetZoomInternal(render: true);

    private void ResetZoomInternal(bool render)
    {
        _isZoomed = false;
        if (_series.Any(s => s.Points.Count > 0))
        {
            _fullMinTime = _series.Where(s => s.Points.Count > 0).Min(s => s.Points[0].TimestampSeconds);
            _fullMaxTime = _series.Where(s => s.Points.Count > 0).Max(s => s.Points[^1].TimestampSeconds);
        }
        else
        {
            _fullMinTime = 0;
            _fullMaxTime = 0;
        }
        _minTime = _fullMinTime;
        _maxTime = _fullMaxTime;
        if (ResetZoomButton != null)
            ResetZoomButton.Visibility = Visibility.Collapsed;
        if (render)
            Render();
    }

    private void ResetZoomButton_Click(object sender, RoutedEventArgs e) => ResetZoom();

    private void PlotCanvas_SizeChanged(object sender, SizeChangedEventArgs e) => Render();

    private void PlotCanvas_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (_series.Count == 0 || _fullMaxTime - _fullMinTime <= 1e-6) return;

        double width = PlotCanvas.ActualWidth > 40 ? PlotCanvas.ActualWidth : 640;
        const double padLeft = 56;
        const double padRight = 18;
        double plotW = Math.Max(40, width - padLeft - padRight);
        Point pos = e.GetPosition(PlotCanvas);
        double anchorFrac = Math.Clamp((pos.X - padLeft) / plotW, 0, 1);

        double curSpan = Math.Max(1e-6, _maxTime - _minTime);
        double anchorTime = _minTime + anchorFrac * curSpan;
        double factor = e.Delta > 0 ? 0.8 : 1.25;
        double fullSpan = _fullMaxTime - _fullMinTime;
        double nextSpan = Math.Clamp(curSpan * factor, Math.Min(fullSpan, 1e-3), fullSpan);

        double nextMin = anchorTime - anchorFrac * nextSpan;
        double nextMax = nextMin + nextSpan;
        if (nextMin < _fullMinTime)
        {
            nextMin = _fullMinTime;
            nextMax = nextMin + nextSpan;
        }
        if (nextMax > _fullMaxTime)
        {
            nextMax = _fullMaxTime;
            nextMin = Math.Max(_fullMinTime, nextMax - nextSpan);
        }

        _minTime = nextMin;
        _maxTime = nextMax;
        _isZoomed = (_maxTime - _minTime) < fullSpan * 0.995;
        ResetZoomButton.Visibility = _isZoomed ? Visibility.Visible : Visibility.Collapsed;
        Render();
    }

    private void PlotCanvas_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_series.Count == 0) return;
        if (e.ClickCount >= 2)
        {
            ResetZoom();
            return;
        }
        if (!_isZoomed) return;
        _isPanning = true;
        _panStartPoint = e.GetPosition(PlotCanvas);
        _panStartMinTime = _minTime;
        _panStartMaxTime = _maxTime;
        PlotCanvas.CaptureMouse();
    }

    private void PlotCanvas_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isPanning) return;
        _isPanning = false;
        PlotCanvas.ReleaseMouseCapture();
    }

    private void PlotCanvas_MouseMove(object sender, MouseEventArgs e)
    {
        if (_series.Count == 0) return;
        double width = PlotCanvas.ActualWidth > 40 ? PlotCanvas.ActualWidth : 640;
        const double padLeft = 56;
        const double padRight = 18;
        double plotW = Math.Max(40, width - padLeft - padRight);
        Point pos = e.GetPosition(PlotCanvas);

        if (_isPanning && e.LeftButton == MouseButtonState.Pressed)
        {
            double span = _panStartMaxTime - _panStartMinTime;
            double deltaSec = -((pos.X - _panStartPoint.X) / plotW) * span;
            double nextMin = _panStartMinTime + deltaSec;
            double nextMax = _panStartMaxTime + deltaSec;
            if (nextMin < _fullMinTime)
            {
                nextMin = _fullMinTime;
                nextMax = nextMin + span;
            }
            if (nextMax > _fullMaxTime)
            {
                nextMax = _fullMaxTime;
                nextMin = Math.Max(_fullMinTime, nextMax - span);
            }
            _minTime = nextMin;
            _maxTime = nextMax;
            Render();
            return;
        }

        if (_crosshairLine == null) return;

        double clampedX = Math.Clamp(pos.X, padLeft, padLeft + plotW);
        _crosshairLine.X1 = clampedX;
        _crosshairLine.X2 = clampedX;
        _crosshairLine.Visibility = Visibility.Visible;

        double spanT = Math.Max(1e-6, _maxTime - _minTime);
        double t = _minTime + ((clampedX - padLeft) / plotW) * spanT;

        var parts = new List<string> { $"t={t:F2}s" };
        foreach (SignalTimeSeries s in _series)
        {
            if (s.Points.Count == 0) continue;
            SignalSamplePoint nearest = FindNearestPoint(s.Points, t);
            string val = string.IsNullOrEmpty(nearest.ValueDescription)
                ? nearest.PhysicalValue.ToString("G5", CultureInfo.InvariantCulture)
                : $"{nearest.PhysicalValue:G5}({nearest.ValueDescription})";
            parts.Add($"{s.SignalName}={val}{(string.IsNullOrEmpty(s.Unit) ? string.Empty : " " + s.Unit)}");
        }
        CrosshairReadoutText.Text = string.Join(" | ", parts);
    }

    private void PlotCanvas_MouseLeave(object sender, MouseEventArgs e)
    {
        if (_crosshairLine != null)
            _crosshairLine.Visibility = Visibility.Collapsed;
        CrosshairReadoutText.Text = DefaultReadoutHint;
    }

    private void Render()
    {
        PlotCanvas.Children.Clear();
        LegendPanel.Children.Clear();
        CrosshairReadoutText.Text = DefaultReadoutHint;
        _crosshairLine = null;

        if (_series.Count == 0 || _series.All(s => s.Points.Count == 0))
        {
            PlotCanvas.Children.Add(new TextBlock
            {
                Text = "勾选左侧信号后在此绘制时序波形（最多同时叠加 6 条信号）",
                Foreground = TextMutedBrush,
                Margin = new Thickness(18, 20, 18, 20),
            });
            return;
        }

        double width = PlotCanvas.ActualWidth > 40 ? PlotCanvas.ActualWidth : 640;
        double height = PlotCanvas.ActualHeight > 40 ? PlotCanvas.ActualHeight : 240;
        const double padLeft = 56;
        const double padRight = 18;
        const double padTop = 14;
        const double padBottom = 26;
        double plotW = Math.Max(40, width - padLeft - padRight);
        double plotH = Math.Max(40, height - padTop - padBottom);

        if (!_isZoomed)
        {
            _fullMinTime = _series.Where(s => s.Points.Count > 0).Min(s => s.Points[0].TimestampSeconds);
            _fullMaxTime = _series.Where(s => s.Points.Count > 0).Max(s => s.Points[^1].TimestampSeconds);
            _minTime = _fullMinTime;
            _maxTime = _fullMaxTime;
        }
        double spanT = Math.Max(1e-6, _maxTime - _minTime);

        _globalMinVal = _series.Min(s => s.MinValue);
        _globalMaxVal = _series.Max(s => s.MaxValue);
        if (Math.Abs(_globalMaxVal - _globalMinVal) < 1e-9)
        {
            _globalMinVal -= 1;
            _globalMaxVal += 1;
        }

        // Grid & Y labels
        for (int i = 0; i <= 4; i++)
        {
            double frac = i / 4.0;
            double y = padTop + plotH * (1.0 - frac);
            PlotCanvas.Children.Add(new Line
            {
                X1 = padLeft,
                Y1 = y,
                X2 = padLeft + plotW,
                Y2 = y,
                Stroke = i == 0 ? AxisBrush : GridLineBrush,
                StrokeThickness = 1,
            });

            string yLabel = _normalizedOverlay
                ? $"{frac * 100:0}%"
                : (_globalMinVal + (_globalMaxVal - _globalMinVal) * frac).ToString("G4", CultureInfo.InvariantCulture);
            var tb = new TextBlock
            {
                Text = yLabel,
                FontSize = 10,
                Foreground = TextMutedBrush,
            };
            Canvas.SetLeft(tb, 6);
            Canvas.SetTop(tb, y - 7);
            PlotCanvas.Children.Add(tb);
        }

        // X grid & time labels
        for (int i = 0; i <= 4; i++)
        {
            double frac = i / 4.0;
            double x = padLeft + plotW * frac;
            PlotCanvas.Children.Add(new Line
            {
                X1 = x,
                Y1 = padTop,
                X2 = x,
                Y2 = padTop + plotH,
                Stroke = i == 0 ? AxisBrush : GridLineBrush,
                StrokeThickness = 1,
            });

            double tLabel = _minTime + spanT * frac;
            var tb = new TextBlock
            {
                Text = $"{tLabel:F1}s",
                FontSize = 10,
                Foreground = TextMutedBrush,
            };
            Canvas.SetLeft(tb, x - 12);
            Canvas.SetTop(tb, padTop + plotH + 5);
            PlotCanvas.Children.Add(tb);
        }

        // Polylines & Legend
        Color[] seriesPalette = ThemeManager.CurrentTheme == AppTheme.Dark ? SeriesColorsDark : SeriesColorsLight;
        int maxDrawableSamples = Math.Max(600, (int)(plotW * 2));
        for (int idx = 0; idx < _series.Count; idx++)
        {
            SignalTimeSeries s = _series[idx];
            Color seriesColor = seriesPalette[idx % seriesPalette.Length];
            SolidColorBrush brush = Freeze(seriesColor);

            LegendPanel.Children.Add(new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(26, seriesColor.R, seriesColor.G, seriesColor.B)),
                BorderBrush = brush,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(7, 2, 7, 2),
                Margin = new Thickness(0, 2, 8, 2),
                Child = new TextBlock
                {
                    Text = $"{s.Key} [{s.MinValue:G4}..{s.MaxValue:G4}]",
                    FontSize = 11,
                    Foreground = brush,
                    FontWeight = FontWeights.SemiBold,
                },
            });

            if (s.Points.Count == 0) continue;

            double yMin = _normalizedOverlay ? s.MinValue : _globalMinVal;
            double yMax = _normalizedOverlay ? s.MaxValue : _globalMaxVal;
            double ySpan = Math.Abs(yMax - yMin);

            IReadOnlyList<SignalSamplePoint> drawable = DecimateVisiblePoints(s.Points, _minTime, _maxTime, maxDrawableSamples);
            var points = new PointCollection(drawable.Count);
            foreach (SignalSamplePoint pt in drawable)
            {
                double x = padLeft + ((pt.TimestampSeconds - _minTime) / spanT) * plotW;
                double normY = ySpan < 1e-9 ? 0.5 : (pt.PhysicalValue - yMin) / ySpan;
                double y = padTop + plotH * (1.0 - Math.Clamp(normY, 0, 1));
                points.Add(new Point(x, y));
            }

            PlotCanvas.Children.Add(new Polyline
            {
                Points = points,
                Stroke = brush,
                StrokeThickness = 1.8,
                StrokeLineJoin = PenLineJoin.Round,
            });
        }

        _crosshairLine = new Line
        {
            Y1 = padTop,
            Y2 = padTop + plotH,
            Stroke = CrosshairBrush,
            StrokeThickness = 1,
            StrokeDashArray = new DoubleCollection { 3, 3 },
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false,
        };
        PlotCanvas.Children.Add(_crosshairLine);
    }

    public static IReadOnlyList<SignalSamplePoint> DecimateVisiblePoints(
        IReadOnlyList<SignalSamplePoint> allPoints,
        double minTime,
        double maxTime,
        int maxPoints)
    {
        if (allPoints.Count == 0) return allPoints;

        int start = LowerBound(allPoints, minTime);
        if (start > 0) start--;
        int end = UpperBound(allPoints, maxTime);
        if (end < allPoints.Count - 1) end++;

        int count = end - start + 1;
        if (count <= maxPoints || maxPoints < 8)
        {
            if (start == 0 && end == allPoints.Count - 1)
                return allPoints;
            var slice = new List<SignalSamplePoint>(count);
            for (int i = start; i <= end; i++)
                slice.Add(allPoints[i]);
            return slice;
        }

        int bucketCount = Math.Max(4, maxPoints / 2);
        var result = new List<SignalSamplePoint>(bucketCount * 2);
        double step = (double)count / bucketCount;
        for (int b = 0; b < bucketCount; b++)
        {
            int bStart = start + (int)(b * step);
            int bEnd = Math.Min(end, start + (int)((b + 1) * step) - 1);
            if (bEnd < bStart) bEnd = bStart;

            SignalSamplePoint minPt = allPoints[bStart];
            SignalSamplePoint maxPt = allPoints[bStart];
            for (int i = bStart + 1; i <= bEnd; i++)
            {
                SignalSamplePoint pt = allPoints[i];
                if (pt.PhysicalValue < minPt.PhysicalValue) minPt = pt;
                if (pt.PhysicalValue > maxPt.PhysicalValue) maxPt = pt;
            }
            if (minPt.TimestampSeconds <= maxPt.TimestampSeconds)
            {
                result.Add(minPt);
                if (!ReferenceEquals(minPt, maxPt)) result.Add(maxPt);
            }
            else
            {
                result.Add(maxPt);
                result.Add(minPt);
            }
        }
        return result;
    }

    private static int LowerBound(IReadOnlyList<SignalSamplePoint> points, double targetTime)
    {
        int lo = 0, hi = points.Count - 1;
        while (lo < hi)
        {
            int mid = (lo + hi) / 2;
            if (points[mid].TimestampSeconds < targetTime) lo = mid + 1;
            else hi = mid;
        }
        return lo;
    }

    private static int UpperBound(IReadOnlyList<SignalSamplePoint> points, double targetTime)
    {
        int lo = 0, hi = points.Count - 1;
        while (lo < hi)
        {
            int mid = (lo + hi + 1) / 2;
            if (points[mid].TimestampSeconds > targetTime) hi = mid - 1;
            else lo = mid;
        }
        return lo;
    }

    private static SignalSamplePoint FindNearestPoint(IReadOnlyList<SignalSamplePoint> points, double targetTime)
    {
        int lo = 0;
        int hi = points.Count - 1;
        while (lo < hi)
        {
            int mid = (lo + hi) / 2;
            if (points[mid].TimestampSeconds < targetTime) lo = mid + 1;
            else hi = mid;
        }
        if (lo > 0 && Math.Abs(points[lo - 1].TimestampSeconds - targetTime) < Math.Abs(points[lo].TimestampSeconds - targetTime))
            return points[lo - 1];
        return points[lo];
    }

    private static SolidColorBrush Freeze(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
