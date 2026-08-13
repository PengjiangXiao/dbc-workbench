using System.Globalization;
using EasyDbc.Models;

namespace DbcWorkbench.App.Presentation;

public sealed record MessageListItem(Message Model)
{
    public string Name => Model.Name;
    public string IdText => $"0x{Model.ID:X}";
    public string FrameText => Model.IsExtID ? "扩展" : "标准";
    public string Detail => $"{FrameText} · DLC {Model.DLC}";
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
}
