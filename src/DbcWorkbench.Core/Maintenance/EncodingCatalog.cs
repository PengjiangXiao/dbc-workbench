using System.Text;
using EasyUDE;

namespace DbcWorkbench.Core.Maintenance;

public sealed record EncodingOption(
    TargetEncoding Value,
    string DisplayName,
    bool IsSupported,
    string? UnsupportedReason);

public static class EncodingCatalog
{
    private static readonly string[] PreferredNames =
    {
        "UTF_8",
        "GB18030",
        "GBK",
        "GB2312",
        "UTF_16LE",
        "UTF_16BE",
        "Big5",
        "Shift_JIS",
        "EUC_KR",
    };

    private static readonly IReadOnlyDictionary<string, string> DisplayNames =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["UTF_8"] = "UTF-8",
            ["GB18030"] = "GB18030",
            ["GBK"] = "GBK",
            ["GB2312"] = "GB2312",
            ["UTF_16LE"] = "UTF-16 LE",
            ["UTF_16BE"] = "UTF-16 BE",
            ["Big5"] = "Big5",
            ["Shift_JIS"] = "Shift-JIS",
            ["EUC_KR"] = "EUC-KR",
        };

    public static IReadOnlyList<EncodingOption> Options { get; } = CreateOptions();

    public static bool TryResolve(string? name, out TargetEncoding targetEncoding)
    {
        string normalized = (name ?? string.Empty)
            .Trim()
            .Replace('-', '_')
            .Replace(" ", string.Empty)
            .ToUpperInvariant();
        normalized = normalized switch
        {
            "UTF8" => "UTF_8",
            "UTF16LE" => "UTF_16LE",
            "UTF16BE" => "UTF_16BE",
            "UTF32LE" => "UTF_32LE",
            "UTF32BE" => "UTF_32BE",
            _ => normalized,
        };

        foreach (TargetEncoding candidate in Enum.GetValues<TargetEncoding>())
        {
            if (string.Equals(candidate.ToString(), normalized, StringComparison.OrdinalIgnoreCase))
            {
                targetEncoding = candidate;
                return true;
            }
        }

        targetEncoding = default;
        return false;
    }

    public static string GetDisplayName(TargetEncoding value)
    {
        string name = value.ToString();
        return DisplayNames.TryGetValue(name, out string? displayName)
            ? displayName
            : name.Replace('_', '-');
    }

    public static Encoding GetStrictEncoding(TargetEncoding targetEncoding)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        if (targetEncoding.ToString() == "UTF_8")
        {
            return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
        }
        string name = targetEncoding.ToString();
        string? webName = name switch
        {
            "ASCII" => "us-ascii",
            "Big5" => "big5",
            "EUC_JP" => "euc-jp",
            "EUC_KR" => "euc-kr",
            "GB18030" => "gb18030",
            "GB2312" => "gb2312",
            "GBK" => "gbk",
            "HZ_GB_2312" => "hz-gb-2312",
            "IBM855" => "ibm855",
            "IBM866" => "ibm866",
            "ISO_2022_CN" => "x-cp50227",
            "ISO_2022_JP" => "iso-2022-jp",
            "ISO_2022_KR" => "iso-2022-kr",
            "ISO_8859_2" => "iso-8859-2",
            "ISO_8859_5" => "iso-8859-5",
            "ISO_8859_7" => "iso-8859-7",
            "ISO_8859_8" => "iso-8859-8",
            "KOI8_R" => "koi8-r",
            "MAC_CYRILLIC" => "x-mac-cyrillic",
            "Shift_JIS" => "shift_jis",
            "TIS620" => "windows-874",
            "UTF_16BE" => "utf-16BE",
            "UTF_16LE" => "utf-16",
            "UTF_32BE" => "utf-32BE",
            "UTF_32LE" => "utf-32",
            "windows_1251" => "windows-1251",
            "windows_1252" => "windows-1252",
            "windows_1253" => "windows-1253",
            "windows_1255" => "windows-1255",
            "x_mac_cyrillic" => "x-mac-cyrillic",
            _ => null,
        };

        if (webName is null)
        {
            throw new NotSupportedException(
                $"目标编码 {targetEncoding} 没有可用的严格 .NET 编码映射。");
        }

        try
        {
            return Encoding.GetEncoding(
                webName,
                EncoderFallback.ExceptionFallback,
                DecoderFallback.ExceptionFallback);
        }
        catch (Exception exception) when (
            exception is ArgumentException or NotSupportedException)
        {
            throw new NotSupportedException(
                $"当前运行环境不支持目标编码 {targetEncoding}。",
                exception);
        }
    }

    private static IReadOnlyList<EncodingOption> CreateOptions()
    {
        var priority = PreferredNames
            .Select((name, index) => new { name, index })
            .ToDictionary(item => item.name, item => item.index, StringComparer.Ordinal);

        EncodingOption[] options = Enum.GetValues<TargetEncoding>()
            .OrderBy(value => priority.TryGetValue(value.ToString(), out int index) ? index : int.MaxValue)
            .ThenBy(value => value.ToString(), StringComparer.Ordinal)
            .Select(CreateOption)
            .ToArray();
        return Array.AsReadOnly(options);
    }

    private static EncodingOption CreateOption(TargetEncoding value)
    {
        if (value.ToString() == "ISO_2022_CN")
        {
            return new EncodingOption(
                value,
                GetDisplayName(value),
                false,
                "当前 EasyUDE 编码转换器不支持 ISO_2022_CN。");
        }

        try
        {
            GetStrictEncoding(value).GetBytes("ASCII DBC");
            return new EncodingOption(value, GetDisplayName(value), true, null);
        }
        catch (NotSupportedException exception)
        {
            return new EncodingOption(value, GetDisplayName(value), false, exception.Message);
        }
    }

}
