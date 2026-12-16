namespace DbcWorkbench.Core.Editing;

public sealed record J1939IdInfo(
    byte Priority,
    byte ExtendedDataPage,
    byte DataPage,
    byte PduFormat,
    byte PduSpecific,
    uint Pgn,
    byte SourceAddress,
    bool IsPdu1,
    string Summary);

/// <summary>
/// 解析 SAE J1939 29 位扩展 CAN ID 中的 Priority / PGN / DA / SA 字段。
/// </summary>
public static class J1939IdDecoder
{
    public static bool TryDecode(uint canId, bool isExtended, out J1939IdInfo? info)
    {
        info = null;
        if (!isExtended || canId > 0x1FFFFFFF)
            return false;

        byte priority = (byte)((canId >> 26) & 0x07);
        byte edp = (byte)((canId >> 25) & 0x01);
        byte dp = (byte)((canId >> 24) & 0x01);
        byte pf = (byte)((canId >> 16) & 0xFF);
        byte ps = (byte)((canId >> 8) & 0xFF);
        byte sa = (byte)(canId & 0xFF);
        bool isPdu1 = pf < 240;
        uint pgn = ((uint)edp << 17) | ((uint)dp << 16) | ((uint)pf << 8) | (isPdu1 ? 0u : ps);

        string summary = isPdu1
            ? $"Pri {priority} · PGN 0x{pgn:X4} ({pgn}) · DA 0x{ps:X2} · SA 0x{sa:X2}"
            : $"Pri {priority} · PGN 0x{pgn:X4} ({pgn}) · SA 0x{sa:X2}";

        info = new J1939IdInfo(priority, edp, dp, pf, ps, pgn, sa, isPdu1, summary);
        return true;
    }
}
