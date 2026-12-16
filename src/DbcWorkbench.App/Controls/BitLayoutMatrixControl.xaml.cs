using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using DbcWorkbench.App.Services;
using DbcWorkbench.Core.Checks;

namespace DbcWorkbench.App.Controls;

public partial class BitLayoutMatrixControl : UserControl
{
    private static readonly Color[] PaletteBg =
    {
        Color.FromRgb(0xDB, 0xEA, 0xFE), // Blue
        Color.FromRgb(0xD1, 0xFA, 0xE5), // Emerald
        Color.FromRgb(0xFE, 0xF3, 0xC7), // Amber
        Color.FromRgb(0xED, 0xE9, 0xFE), // Violet
        Color.FromRgb(0xFC, 0xE7, 0xF3), // Pink
        Color.FromRgb(0xCF, 0xFA, 0xFE), // Cyan
        Color.FromRgb(0xFF, 0xED, 0xD5), // Orange
        Color.FromRgb(0xEC, 0xFC, 0xCB), // Lime
        Color.FromRgb(0xE0, 0xE7, 0xFF), // Indigo
        Color.FromRgb(0xCC, 0xFB, 0xF1), // Teal
        Color.FromRgb(0xFA, 0xE8, 0xFF), // Fuchsia
        Color.FromRgb(0xF1, 0xF5, 0xF9), // Slate
    };

    private static readonly Color[] PaletteBorder =
    {
        Color.FromRgb(0x3B, 0x82, 0xF6),
        Color.FromRgb(0x10, 0xB9, 0x81),
        Color.FromRgb(0xD9, 0x77, 0x06),
        Color.FromRgb(0x8B, 0x5C, 0xF6),
        Color.FromRgb(0xEC, 0x48, 0x99),
        Color.FromRgb(0x06, 0xB6, 0xD4),
        Color.FromRgb(0xF9, 0x73, 0x16),
        Color.FromRgb(0x65, 0xA3, 0x0D),
        Color.FromRgb(0x63, 0x66, 0xF1),
        Color.FromRgb(0x14, 0xB8, 0xA6),
        Color.FromRgb(0xD9, 0x46, 0xEF),
        Color.FromRgb(0x64, 0x74, 0x8B),
    };

    private static readonly Color[] PaletteBgDark =
    {
        Color.FromRgb(0x1E, 0x3A, 0x5F),
        Color.FromRgb(0x13, 0x4E, 0x4A),
        Color.FromRgb(0x52, 0x36, 0x10),
        Color.FromRgb(0x3B, 0x24, 0x62),
        Color.FromRgb(0x5B, 0x1E, 0x43),
        Color.FromRgb(0x14, 0x46, 0x5A),
        Color.FromRgb(0x5C, 0x2D, 0x14),
        Color.FromRgb(0x2B, 0x48, 0x16),
        Color.FromRgb(0x26, 0x2F, 0x61),
        Color.FromRgb(0x13, 0x48, 0x42),
        Color.FromRgb(0x4F, 0x1F, 0x5A),
        Color.FromRgb(0x28, 0x35, 0x48),
    };

    private static readonly SolidColorBrush HeaderBgLight = Freeze(Color.FromRgb(0xF5, 0xF6, 0xF7));
    private static readonly SolidColorBrush EmptyCellBgLight = Freeze(Color.FromRgb(0xFA, 0xFB, 0xFC));
    private static readonly SolidColorBrush EmptyCellBorderLight = Freeze(Color.FromRgb(0xE3, 0xE6, 0xEB));
    private static readonly SolidColorBrush ConflictBgLight = Freeze(Color.FromRgb(0xFD, 0xE8, 0xE8));
    private static readonly SolidColorBrush ConflictBorderLight = Freeze(Color.FromRgb(0xC0, 0x39, 0x2B));
    private static readonly SolidColorBrush SelectedBorderLight = Freeze(Color.FromRgb(0x14, 0x7F, 0xC1));
    private static readonly SolidColorBrush TextDarkLight = Freeze(Color.FromRgb(0x20, 0x21, 0x24));
    private static readonly SolidColorBrush TextMutedLight = Freeze(Color.FromRgb(0x6B, 0x70, 0x78));

    private BitLayoutMatrix? _matrix;
    private byte[]? _liveBytes;
    private string? _highlightedSignal;
    private bool _updatingMuxCombo;
    private bool _isCompact;
    private readonly List<(Border CellBorder, BitLayoutCell Cell)> _renderedCells = new();
    private readonly List<(Border ChipBorder, string SignalName)> _renderedLegend = new();

    public BitLayoutMatrixControl()
    {
        InitializeComponent();
        Loaded += (_, _) => ThemeManager.ThemeChanged += OnThemeChanged;
        Unloaded += (_, _) => ThemeManager.ThemeChanged -= OnThemeChanged;
    }

    private void OnThemeChanged(AppTheme _) => RenderMatrix();

    private void DensityToggleButton_Click(object sender, RoutedEventArgs e)
    {
        _isCompact = !_isCompact;
        DensityToggleButton.Content = _isCompact ? "标准视图" : "紧凑视图";
        RenderMatrix();
    }

    private bool IsDarkTheme => ThemeManager.CurrentTheme == AppTheme.Dark;
    private Brush HeaderBgBrush => ResolveBrush("SurfaceSubtleBrush", HeaderBgLight);
    private Brush EmptyCellBgBrush => ResolveBrush("CanvasBgBrush", EmptyCellBgLight);
    private Brush EmptyCellBorderBrush => ResolveBrush("LineBrush", EmptyCellBorderLight);
    private Brush ConflictBgBrush => ResolveBrush("DangerBgBrush", ConflictBgLight);
    private Brush ConflictBorderBrush => ResolveBrush("DangerBrush", ConflictBorderLight);
    private Brush SelectedBorderBrush => ResolveBrush("PrimaryBrush", SelectedBorderLight);
    private Brush TextDarkBrush => ResolveBrush("TextBrush", TextDarkLight);
    private Brush TextMutedBrush => ResolveBrush("MutedBrush", TextMutedLight);

    private Brush ResolveBrush(string key, Brush fallback)
        => TryFindResource(key) as Brush ?? Application.Current?.TryFindResource(key) as Brush ?? fallback;

    public event Action<string>? SignalSelected;
    public event Action<ushort>? EmptyBitClicked;
    public event Action<int?>? MuxBranchChanged;

    public void SetMatrix(BitLayoutMatrix? matrix, byte[]? liveBytes = null)
    {
        _matrix = matrix;
        _liveBytes = liveBytes;
        RenderMatrix();
    }

    public void HighlightSignal(string? signalName)
    {
        _highlightedSignal = signalName;
        ApplySelectionVisuals();
    }

    private void RenderMatrix()
    {
        MatrixRowsHost.Children.Clear();
        LegendPanel.Children.Clear();
        _renderedCells.Clear();
        _renderedLegend.Clear();

        if (_matrix == null)
        {
            UtilizationText.Text = "未选择报文";
            ConflictBadge.Visibility = Visibility.Collapsed;
            MuxBranchLabel.Visibility = Visibility.Collapsed;
            MuxBranchComboBox.Visibility = Visibility.Collapsed;
            LegendHostBorder.Visibility = Visibility.Collapsed;
            MatrixRowsHost.Children.Add(new TextBlock
            {
                Text = "选择报文后显示 8×8 / 64×8 位布局矩阵，点击空白位可快速填入起始位",
                Foreground = TextMutedBrush,
                Margin = new Thickness(4, 12, 4, 12),
            });
            return;
        }

        UtilizationText.Text = $"{_matrix.UsedBits} / {_matrix.TotalBits} bit · {_matrix.UtilizationPercent:0.#}%";
        if (_matrix.ConflictBitCount > 0)
        {
            ConflictBadge.Visibility = Visibility.Visible;
            ConflictText.Text = $"冲突 {_matrix.ConflictBitCount} bit";
        }
        else
        {
            ConflictBadge.Visibility = Visibility.Collapsed;
        }

        UpdateMuxBranchSelector(_matrix);

        bool showHex = _liveBytes != null && _liveBytes.Length >= _matrix.Dlc;
        MatrixRowsHost.Children.Add(BuildHeaderRow(showHex));

        foreach (BitLayoutByteRow row in _matrix.Rows)
        {
            MatrixRowsHost.Children.Add(BuildByteRow(row, showHex));
        }

        if (_matrix.Legend.Count > 0)
        {
            LegendHostBorder.Visibility = Visibility.Visible;
            foreach (BitLayoutSignalLegend item in _matrix.Legend)
            {
                LegendPanel.Children.Add(BuildLegendChip(item));
            }
        }
        else
        {
            LegendHostBorder.Visibility = Visibility.Collapsed;
        }

        ApplySelectionVisuals();
    }

    private void UpdateMuxBranchSelector(BitLayoutMatrix matrix)
    {
        if (matrix.AvailableMuxBranches.Count == 0)
        {
            MuxBranchLabel.Visibility = Visibility.Collapsed;
            MuxBranchComboBox.Visibility = Visibility.Collapsed;
            return;
        }

        MuxBranchLabel.Visibility = Visibility.Visible;
        MuxBranchComboBox.Visibility = Visibility.Visible;

        _updatingMuxCombo = true;
        try
        {
            var items = new List<MuxBranchOption> { new("全部", null) };
            items.AddRange(matrix.AvailableMuxBranches.Select(b => new MuxBranchOption($"m{b}", b)));
            MuxBranchComboBox.ItemsSource = items;
            MuxBranchComboBox.SelectedItem = items.FirstOrDefault(item => item.Branch == matrix.SelectedMuxBranch)
                ?? items[0];
        }
        finally
        {
            _updatingMuxCombo = false;
        }
    }

    private void MuxBranchComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingMuxCombo) return;
        if (MuxBranchComboBox.SelectedItem is MuxBranchOption option)
            MuxBranchChanged?.Invoke(option.Branch);
    }

    private Grid BuildHeaderRow(bool showHex)
    {
        Grid grid = CreateRowGrid(showHex);
        grid.Margin = new Thickness(0, 0, 0, 3);

        grid.Children.Add(MakeHeaderCell("Byte", 0));
        for (int col = 0; col < 8; col++)
        {
            int bitInByte = 7 - col;
            grid.Children.Add(MakeHeaderCell($"b{bitInByte}", col + 1));
        }
        if (showHex)
            grid.Children.Add(MakeHeaderCell("Hex", 9));
        return grid;
    }

    private Grid BuildByteRow(BitLayoutByteRow row, bool showHex)
    {
        Grid grid = CreateRowGrid(showHex);
        grid.Margin = new Thickness(0, 0, 0, 3);

        var byteLabel = new Border
        {
            Background = HeaderBgBrush,
            BorderBrush = EmptyCellBorderBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(3),
            Margin = new Thickness(0, 0, 3, 0),
            Child = new TextBlock
            {
                Text = $"B{row.ByteIndex}",
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                Foreground = TextMutedBrush,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
        Grid.SetColumn(byteLabel, 0);
        grid.Children.Add(byteLabel);

        for (int col = 0; col < 8; col++)
        {
            BitLayoutCell cell = row.Cells[col];
            Border cellBorder = BuildBitCell(cell);
            Grid.SetColumn(cellBorder, col + 1);
            grid.Children.Add(cellBorder);
            _renderedCells.Add((cellBorder, cell));
        }

        if (showHex)
        {
            byte val = _liveBytes![row.ByteIndex];
            var hexBorder = new Border
            {
                Background = HeaderBgBrush,
                BorderBrush = EmptyCellBorderBrush,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(3),
                Margin = new Thickness(3, 0, 0, 0),
                Child = new TextBlock
                {
                    Text = $"0x{val:X2}",
                    FontFamily = new FontFamily("Cascadia Mono, Consolas"),
                    FontSize = 11,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = TextDarkBrush,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                },
            };
            Grid.SetColumn(hexBorder, 9);
            grid.Children.Add(hexBorder);
        }

        return grid;
    }

    private Border BuildBitCell(BitLayoutCell cell)
    {
        bool occupied = cell.Occupants.Count > 0;
        var border = new Border
        {
            Height = _isCompact ? 22 : 30,
            Margin = new Thickness(1.5, 0, 1.5, 0),
            CornerRadius = new CornerRadius(_isCompact ? 3 : 4),
            BorderThickness = new Thickness(1),
            Cursor = Cursors.Hand,
        };

        var inner = new Grid { Margin = new Thickness(3, 1, 3, 1) };
        if (!occupied)
        {
            border.Background = EmptyCellBgBrush;
            border.BorderBrush = EmptyCellBorderBrush;
            inner.Children.Add(new TextBlock
            {
                Text = cell.AbsoluteBitIndex.ToString(CultureInfo.InvariantCulture),
                FontSize = 10,
                Foreground = TextMutedBrush,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            });
            border.ToolTip = $"Byte {cell.ByteIndex} · Bit {cell.BitInByte}（全局位 {cell.AbsoluteBitIndex}）\n点击可将起始位设为 {cell.AbsoluteBitIndex}";
            border.MouseLeftButtonUp += (_, _) => EmptyBitClicked?.Invoke((ushort)cell.AbsoluteBitIndex);
        }
        else
        {
            BitLayoutCellOccupant primary = cell.Occupants[0];
            if (cell.IsConflict)
            {
                border.Background = ConflictBgBrush;
                border.BorderBrush = ConflictBorderBrush;
                border.BorderThickness = new Thickness(1.5);
            }
            else
            {
                Color[] bgPalette = IsDarkTheme ? PaletteBgDark : PaletteBg;
                int idx = Math.Abs(primary.ColorIndex) % bgPalette.Length;
                border.Background = Freeze(bgPalette[idx]);
                border.BorderBrush = Freeze(PaletteBorder[idx]);
            }

            string shortName = ShortenSignalName(primary.SignalName);
            inner.Children.Add(new TextBlock
            {
                Text = cell.Occupants.Count > 1 ? $"! {shortName}" : shortName,
                FontSize = 10,
                FontWeight = FontWeights.SemiBold,
                Foreground = cell.IsConflict ? ConflictBorderBrush : TextDarkBrush,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Left,
            });

            string cornerTag = BuildCornerTag(primary);
            if (!string.IsNullOrEmpty(cornerTag))
            {
                inner.Children.Add(new TextBlock
                {
                    Text = cornerTag,
                    FontSize = 8,
                    FontWeight = FontWeights.Bold,
                    Foreground = cell.IsConflict ? ConflictBorderBrush : TextMutedBrush,
                    VerticalAlignment = VerticalAlignment.Bottom,
                    HorizontalAlignment = HorizontalAlignment.Right,
                });
            }

            border.ToolTip = BuildOccupantToolTip(cell);
            border.MouseLeftButtonUp += (_, _) => SignalSelected?.Invoke(primary.SignalName);
        }

        border.Child = inner;
        return border;
    }

    private Border BuildLegendChip(BitLayoutSignalLegend item)
    {
        Color[] bgPalette = IsDarkTheme ? PaletteBgDark : PaletteBg;
        int idx = Math.Abs(item.ColorIndex) % bgPalette.Length;
        var chip = new Border
        {
            Background = item.IsOutOfBounds ? ConflictBgBrush : Freeze(bgPalette[idx]),
            BorderBrush = item.IsOutOfBounds ? ConflictBorderBrush : Freeze(PaletteBorder[idx]),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(7, 3, 7, 3),
            Margin = new Thickness(0, 2, 6, 2),
            Cursor = Cursors.Hand,
        };

        string orderTag = item.IsIntel ? "I" : "M";
        string muxTag = string.IsNullOrEmpty(item.Multiplexing) ? string.Empty : $" [{item.Multiplexing}]";
        string oobTag = item.IsOutOfBounds ? " (越界)" : string.Empty;
        chip.Child = new TextBlock
        {
            Text = $"{item.SignalName} ({item.StartBit}|{item.Length}{orderTag}){muxTag}{oobTag}",
            FontSize = 11,
            Foreground = item.IsOutOfBounds ? ConflictBorderBrush : TextDarkBrush,
        };
        chip.MouseLeftButtonUp += (_, _) => SignalSelected?.Invoke(item.SignalName);
        _renderedLegend.Add((chip, item.SignalName));
        return chip;
    }

    private void ApplySelectionVisuals()
    {
        bool hasHighlight = !string.IsNullOrWhiteSpace(_highlightedSignal);
        foreach ((Border border, BitLayoutCell cell) in _renderedCells)
        {
            if (cell.Occupants.Count == 0)
            {
                border.Opacity = 1.0;
                continue;
            }

            bool matches = hasHighlight && cell.Occupants.Any(occ =>
                string.Equals(occ.SignalName, _highlightedSignal, StringComparison.Ordinal));
            if (!hasHighlight)
            {
                border.Opacity = 1.0;
                border.BorderThickness = new Thickness(cell.IsConflict ? 1.5 : 1);
            }
            else if (matches)
            {
                border.Opacity = 1.0;
                border.BorderBrush = cell.IsConflict ? ConflictBorderBrush : SelectedBorderBrush;
                border.BorderThickness = new Thickness(2);
            }
            else
            {
                border.Opacity = 0.45;
                border.BorderThickness = new Thickness(1);
            }
        }

        foreach ((Border chip, string signalName) in _renderedLegend)
        {
            bool matches = hasHighlight && string.Equals(signalName, _highlightedSignal, StringComparison.Ordinal);
            chip.Opacity = !hasHighlight || matches ? 1.0 : 0.55;
            chip.BorderThickness = new Thickness(matches ? 2 : 1);
        }
    }

    private static Grid CreateRowGrid(bool showHex)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(42) });
        for (int i = 0; i < 8; i++)
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 42 });
        if (showHex)
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(50) });
        return grid;
    }

    private Border MakeHeaderCell(string text, int column)
    {
        var tb = new TextBlock
        {
            Text = text,
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            Foreground = TextMutedBrush,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var border = new Border { Height = 22, Child = tb };
        Grid.SetColumn(border, column);
        return border;
    }

    private static string ShortenSignalName(string name)
    {
        if (name.Length <= 7) return name;
        return name[..6] + "…";
    }

    private static string BuildCornerTag(BitLayoutCellOccupant occ)
    {
        if (occ.IsStartBit && occ.IsMsb && occ.IsLsb) return "S";
        if (occ.IsStartBit) return "S";
        if (occ.IsMsb) return "M";
        if (occ.IsLsb) return "L";
        return string.Empty;
    }

    private static string BuildOccupantToolTip(BitLayoutCell cell)
    {
        var lines = new List<string>
        {
            $"Byte {cell.ByteIndex} · Bit {cell.BitInByte}（全局位 {cell.AbsoluteBitIndex}）"
        };
        foreach (BitLayoutCellOccupant occ in cell.Occupants)
        {
            string order = occ.IsIntel ? "Intel" : "Motorola";
            string role = occ.IsStartBit ? " [StartBit]" : occ.IsMsb ? " [MSB]" : occ.IsLsb ? " [LSB]" : string.Empty;
            string mux = string.IsNullOrEmpty(occ.Multiplexing) ? string.Empty : $" [{occ.Multiplexing}]";
            lines.Add($"• {occ.SignalName} ({order}, {occ.SignalLength} bit, 第 {occ.BitOrderInSignal} 位){role}{mux}");
        }
        if (cell.IsConflict)
            lines.Add("⚠ 存在非互斥位重叠冲突！");
        return string.Join(Environment.NewLine, lines);
    }

    private static SolidColorBrush Freeze(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private sealed record MuxBranchOption(string Label, int? Branch)
    {
        public override string ToString() => Label;
    }
}
