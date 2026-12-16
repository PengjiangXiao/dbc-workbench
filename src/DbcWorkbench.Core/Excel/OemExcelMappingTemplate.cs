using System.Text.Json;
using System.Text.Json.Serialization;

namespace DbcWorkbench.Core.Excel;

public sealed record OemExcelMappingTemplate
{
    public string Id { get; init; } = "custom-template";
    public string Name { get; init; } = "自定义 OEM 矩阵模板";
    public string Description { get; init; } = string.Empty;
    public bool IsStandardWorkbench { get; init; }
    public string? SheetName { get; init; }
    public int HeaderRowIndex { get; init; }
    public string LayoutMode { get; init; } = "Flat"; // "Flat" | "Grouped"
    public string TransmitterMode { get; init; } = "ExplicitColumns"; // "ExplicitColumns" | "NodeMatrix"
    public string? NodeMatrixStartColumn { get; init; }
    public Dictionary<string, string> Columns { get; init; } = new(StringComparer.OrdinalIgnoreCase);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static string ToJson(OemExcelMappingTemplate template)
    {
        ArgumentNullException.ThrowIfNull(template);
        return JsonSerializer.Serialize(template, JsonOptions);
    }

    public static OemExcelMappingTemplate FromJson(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            throw new ArgumentException("模板 JSON 不能为空", nameof(json));

        OemExcelMappingTemplate? parsed = JsonSerializer.Deserialize<OemExcelMappingTemplate>(json, JsonOptions);
        return parsed ?? throw new InvalidDataException("无法反序列化 OEM Excel 映射模板 JSON。");
    }

    public static OemExcelMappingTemplate LoadFromFile(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            throw new ArgumentException("模板文件路径不能为空", nameof(path));
        return FromJson(File.ReadAllText(path));
    }

    public static void SaveToFile(string path, OemExcelMappingTemplate template)
    {
        if (string.IsNullOrWhiteSpace(path))
            throw new ArgumentException("模板文件路径不能为空", nameof(path));
        File.WriteAllText(path, ToJson(template));
    }
}

public static class OemExcelMappingCatalog
{
    public static OemExcelMappingTemplate StandardWorkbench { get; } = new()
    {
        Id = "standard-workbench",
        Name = "DBC Workbench 标准编辑工作簿（严格往返）",
        Description = "要求使用由本软件导出的标准编辑工作簿，严格校验格式与元数据。",
        IsStandardWorkbench = true,
    };

    public static OemExcelMappingTemplate ChineseOemFlat { get; } = new()
    {
        Id = "oem-cn-flat",
        Name = "中文 OEM 通信矩阵（单表平铺 / 合并报文单元格）",
        Description = "兼容常见车厂单表通信矩阵（支持合并单元格或省略重复报文列），自动匹配中文/英文表头别名。",
        IsStandardWorkbench = false,
        HeaderRowIndex = 0,
        LayoutMode = "Flat",
        TransmitterMode = "ExplicitColumns",
        Columns = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["MessageName"] = "报文名称|报文名|帧名称|Msg Name|Message Name",
            ["MessageId"] = "报文ID|帧ID|CAN ID|ID|Msg ID|Message ID",
            ["FrameFormat"] = "帧格式|Frame Format|CAN Type",
            ["DataLength"] = "长度|DLC|字节数|报文长度|Data Length",
            ["CycleTime"] = "周期|报文周期|周期(ms)|Cycle Time|GenMsgCycleTime",
            ["Transmitter"] = "发送节点|发送ECU|发送方|Transmitter|Tx|Sender",
            ["SignalName"] = "信号名称|信号名|Signal Name",
            ["Description"] = "描述|注释|信号描述|报文描述|Description|Comment",
            ["ByteOrder"] = "字节序|编码格式|Byte Order",
            ["StartBit"] = "起始位|Start Bit|StartBit",
            ["BitLength"] = "位长|信号长度|Bit Length|Length",
            ["DataType"] = "数据类型|符号|Data Type|Sign",
            ["Factor"] = "精度|分辨率|比例因子|Factor|Resolution",
            ["Offset"] = "偏移量|偏移|Offset",
            ["Minimum"] = "最小值|物理最小值|Min|Minimum|Minimum Physical",
            ["Maximum"] = "最大值|物理最大值|Max|Maximum|Maximum Physical",
            ["InitialValue"] = "初始值|默认值|Initial Value|Default Value",
            ["Unit"] = "单位|Unit",
            ["ValueTable"] = "值描述|值表|编码表|Value Table",
            ["Receiver"] = "接收节点|接收ECU|接收方|Receiver|Rx",
            ["Multiplexing"] = "复用|多路复用|Multiplexing",
        },
    };

    public static OemExcelMappingTemplate GenericEnglishMatrix { get; } = new()
    {
        Id = "oem-en-matrix",
        Name = "通用英文 OEM 矩阵（列映射 + 节点 S/R 矩阵）",
        Description = "支持英文表头及右侧节点列（S/Tx 表示发送节点，R/Rx 表示接收节点），无需隐藏元数据页。",
        IsStandardWorkbench = false,
        HeaderRowIndex = 0,
        LayoutMode = "Grouped",
        TransmitterMode = "NodeMatrix",
        Columns = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["MessageName"] = "Message Name|Msg Name|Message",
            ["MessageId"] = "Message ID|Msg ID|CAN ID|ID",
            ["FrameFormat"] = "Frame Format|Format",
            ["DataLength"] = "Data Length|DLC|Length",
            ["CycleTime"] = "Cycle Time|Cycle|GenMsgCycleTime",
            ["SignalName"] = "Signal Name|Signal",
            ["Description"] = "Description|Comment",
            ["ByteOrder"] = "Byte Order|ByteOrder",
            ["StartBit"] = "Start Bit|StartBit",
            ["BitLength"] = "Bit Length|Length|BitLength",
            ["DataType"] = "Data Type|Sign|Value Type",
            ["Factor"] = "Factor|Resolution",
            ["Offset"] = "Offset",
            ["Minimum"] = "Minimum Physical|Minimum|Min",
            ["Maximum"] = "Maximum Physical|Maximum|Max",
            ["InitialValue"] = "Default Value|Initial Value|Init",
            ["Unit"] = "Unit",
            ["ValueTable"] = "Value Table|Value Description",
            ["Multiplexing"] = "Multiplexing|Mux",
        },
    };

    public static IReadOnlyList<OemExcelMappingTemplate> BuiltIn { get; } = new[]
    {
        StandardWorkbench,
        ChineseOemFlat,
        GenericEnglishMatrix,
    };
}
