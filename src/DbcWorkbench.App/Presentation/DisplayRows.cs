using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using DbcWorkbench.Core.Editing;
using EasyDbc.Models;

namespace DbcWorkbench.App.Presentation;

public sealed record MessageListItem(Message Model)
{
    public string Name => Model.Name;
    public string IdText => $"0x{Model.ID:X}";
    public string FrameText => Model.IsExtID ? "扩展" : "标准";
    public string Detail
    {
        get
        {
            var parts = new List<string>();
            if (DbcPropertyHelper.TryGetFrameFormat(Model, out string format)
                && format.Contains("FD", StringComparison.OrdinalIgnoreCase))
            {
                parts.Add("CAN FD");
            }
            else
            {
                parts.Add(FrameText);
            }

            parts.Add($"DLC {Model.DLC}");

            if (DbcPropertyHelper.TryGetCycleTimeMs(Model, out int cycleMs) && cycleMs > 0)
                parts.Add($"{cycleMs} ms");

            return string.Join(" · ", parts);
        }
    }
}

public sealed record SignalDisplayRow(Signal Model)
{
    public string Name => Model.Name;
    public ushort StartBit => Model.StartBit;
    public ushort Length => Model.Length;
    public string ByteOrder => Model.ByteOrder == 1 ? "Intel" : "Motorola";
    public string ValueType => Model.ValueType.ToString();
    public string Factor => Model.Factor.ToString("G17", CultureInfo.InvariantCulture);
    public string Offset => Model.Offset.ToString("G17", CultureInfo.InvariantCulture);
    public string Unit => Model.Unit ?? string.Empty;
    public string Multiplexing => Model.Multiplexing ?? string.Empty;
    public string ValueTableSummary => Model.ValueTableMap is { Count: > 0 }
        ? $"{Model.ValueTableMap.Count} 项"
        : string.Empty;
    public string InitialValueText => DbcPropertyHelper.TryGetStartValueRaw(Model, out double raw)
        ? raw.ToString("G10", CultureInfo.InvariantCulture)
        : string.Empty;
}

public sealed record NodeListItem(Node Model)
{
    public string Name => Model.Name;
    public string Comment => Model.Comment ?? string.Empty;
}

public sealed record EnumChoiceOption(int RawKey, string DisplayText)
{
    public double PhysicalValue(Signal signal) => RawKey * signal.Factor + signal.Offset;
    public override string ToString() => DisplayText;
}

public sealed class EncodeSignalRow : INotifyPropertyChanged
{
    private string _physicalValueText;
    private EnumChoiceOption? _selectedEnumChoice;
    private string _rawPreviewText = string.Empty;
    private bool _syncing;

    public EncodeSignalRow(Signal signal)
    {
        Model = signal;
        double initial = signal.InitialValue;
        _physicalValueText = initial.ToString("G10", CultureInfo.InvariantCulture);

        if (signal.ValueTableMap is { Count: > 0 })
        {
            ValueTableChoices = signal.ValueTableMap
                .OrderBy(pair => pair.Key)
                .Select(pair => new EnumChoiceOption(pair.Key, $"{pair.Key}: {pair.Value}"))
                .ToArray();
            _selectedEnumChoice = ValueTableChoices.FirstOrDefault(choice =>
                Math.Abs(choice.PhysicalValue(signal) - initial) < 1e-9);
        }
        else
        {
            ValueTableChoices = Array.Empty<EnumChoiceOption>();
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public Signal Model { get; }
    public string Name => Model.Name;
    public string Multiplexing => Model.Multiplexing ?? string.Empty;
    public string RangeAndUnit => string.IsNullOrWhiteSpace(Model.Unit)
        ? $"[{Model.Minimum:G6}..{Model.Maximum:G6}]"
        : $"[{Model.Minimum:G6}..{Model.Maximum:G6}] {Model.Unit}";
    public IReadOnlyList<EnumChoiceOption> ValueTableChoices { get; }
    public bool HasValueTable => ValueTableChoices.Count > 0;

    public string PhysicalValueText
    {
        get => _physicalValueText;
        set
        {
            if (string.Equals(_physicalValueText, value, StringComparison.Ordinal)) return;
            _physicalValueText = value;
            OnPropertyChanged();

            if (!_syncing && HasValueTable
                && double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double numeric))
            {
                _syncing = true;
                _selectedEnumChoice = ValueTableChoices.FirstOrDefault(choice =>
                    Math.Abs(choice.PhysicalValue(Model) - numeric) < 1e-6);
                OnPropertyChanged(nameof(SelectedEnumChoice));
                _syncing = false;
            }
        }
    }

    public EnumChoiceOption? SelectedEnumChoice
    {
        get => _selectedEnumChoice;
        set
        {
            if (Equals(_selectedEnumChoice, value)) return;
            _selectedEnumChoice = value;
            OnPropertyChanged();

            if (!_syncing && value != null)
            {
                _syncing = true;
                _physicalValueText = value.PhysicalValue(Model).ToString("G10", CultureInfo.InvariantCulture);
                OnPropertyChanged(nameof(PhysicalValueText));
                _syncing = false;
            }
        }
    }

    public string RawPreviewText
    {
        get => _rawPreviewText;
        set
        {
            if (string.Equals(_rawPreviewText, value, StringComparison.Ordinal)) return;
            _rawPreviewText = value;
            OnPropertyChanged();
        }
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}

public sealed record SignalGroupListItem(SignalGroup Model)
{
    public string Name => Model.Name;
    public int Repetitions => Model.Repetitions;
    public string SignalsSummary => Model.SignalNames == null || Model.SignalNames.Length == 0
        ? "无信号"
        : string.Join(", ", Model.SignalNames);
    public string Detail => $"Rep {Model.Repetitions} · {SignalsSummary}";
}

public sealed record CustomPropertyRow(
    string Name,
    string DataTypeText,
    string ValueText,
    string DefaultText,
    string ConstraintSummary,
    DbcCustomPropertyItem Source);

public sealed record QuickSearchResultItem(
    string KindTag,
    string Title,
    string Subtitle,
    string TargetPageId,
    uint? MessageId = null,
    bool IsExtended = false,
    string? SignalName = null);
