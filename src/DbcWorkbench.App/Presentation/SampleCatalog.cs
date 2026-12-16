using System.IO;

namespace DbcWorkbench.App.Presentation;

public sealed record SampleDbcEntry(string FileName, string Title, string Description);

public static class SampleCatalog
{
    public static IReadOnlyList<SampleDbcEntry> All { get; } = new[]
    {
        new SampleDbcEntry(
            "ev_powertrain_classic.dbc",
            "新能源动力网 (经典 CAN)",
            "5 节点 / Intel+Motorola / 值表枚举 / 周期与初始值"),
        new SampleDbcEntry(
            "adas_canfd_64b.dbc",
            "智驾域控 (CAN FD 64B)",
            "DLC 16/32/64 / VFrameFormat / IEEEFloat / 信号组"),
        new SampleDbcEntry(
            "j1939_heavy_truck.dbc",
            "商用车 J1939 (扩展帧+复用)",
            "29 位扩展 ID / 经典多路复用 M/m0/m1"),
        new SampleDbcEntry(
            "ev_powertrain_v2.dbc",
            "新能源动力网 v2 (Diff 对比)",
            "与经典版对比可演示破坏性变更、新增报文和枚举扩展"),
        new SampleDbcEntry(
            "broken_drc_playground.dbc",
            "DRC 体检排雷样本",
            "故意包含位重叠、越界与未声明节点，用于演示标红"),
    };

    public static IReadOnlyList<string> SampleLogs { get; } = new[]
    {
        "ev_drive_cycle.asc",
        "ev_drive_cycle.csv",
    };

    public static string ResolveSamplePath(string fileName)
    {
        string baseDirCandidate = Path.Combine(AppContext.BaseDirectory, "samples", fileName);
        if (File.Exists(baseDirCandidate))
            return baseDirCandidate;

        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir != null)
        {
            string repoCandidate = Path.Combine(dir.FullName, "samples", fileName);
            if (File.Exists(repoCandidate))
                return repoCandidate;
            dir = dir.Parent;
        }

        throw new FileNotFoundException($"找不到内置示例文件：{fileName}", baseDirCandidate);
    }
}
