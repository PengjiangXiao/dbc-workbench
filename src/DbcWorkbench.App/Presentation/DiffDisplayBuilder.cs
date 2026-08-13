using System.Globalization;
using DbcWorkbench.Core;

namespace DbcWorkbench.App.Presentation;

public sealed record DiffDisplayRow(
    ChangeKind Kind,
    string Scope,
    string Message,
    string Signal,
    string Field,
    string OldValue,
    string NewValue,
    bool IsBreaking)
{
    public string KindName => Kind.ToString();
    public string Change => Kind switch
    {
        ChangeKind.Added => "新增",
        ChangeKind.Removed => "删除",
        ChangeKind.Modified => "修改",
        ChangeKind.Renamed => "疑似重命名",
        _ => Kind.ToString(),
    };
    public string Breaking => IsBreaking ? "是" : string.Empty;
}

public static class DiffDisplayBuilder
{
    public static IReadOnlyList<DiffDisplayRow> Build(DbcDiff diff)
    {
        ArgumentNullException.ThrowIfNull(diff);
        var rows = new List<DiffDisplayRow>();

        foreach (var node in diff.NodeDiffs)
            rows.Add(new DiffDisplayRow(node.Kind, "节点", string.Empty, node.Name,
                string.Empty, string.Empty, string.Empty, node.Kind == ChangeKind.Removed));

        foreach (var message in diff.MessageDiffs)
        {
            if (message.FieldChanges.Count == 0
                && message.Kind is ChangeKind.Added or ChangeKind.Removed)
            {
                string definition = DescribeMessage(message.Snapshot);
                rows.Add(new DiffDisplayRow(message.Kind, "报文", message.Name, string.Empty,
                    "定义",
                    message.Kind == ChangeKind.Removed ? definition : string.Empty,
                    message.Kind == ChangeKind.Added ? definition : string.Empty,
                    message.IsBreaking));
            }

            foreach (var field in message.FieldChanges)
                rows.Add(new DiffDisplayRow(message.Kind, "报文", message.Name, string.Empty,
                    field.Field, field.OldValue, field.NewValue, field.Breaking));

            foreach (var signal in message.SignalDiffs)
            {
                if (signal.FieldChanges.Count == 0)
                {
                    string definition = DescribeSignal(signal.Snapshot);
                    rows.Add(new DiffDisplayRow(signal.Kind, "信号", message.Name, signal.SignalName,
                        "定义",
                        signal.Kind == ChangeKind.Removed ? definition : string.Empty,
                        signal.Kind == ChangeKind.Added ? definition : string.Empty,
                        signal.IsBreaking));
                }

                foreach (var field in signal.FieldChanges)
                    rows.Add(new DiffDisplayRow(signal.Kind, "信号", message.Name, signal.SignalName,
                        field.Field, field.OldValue, field.NewValue, field.Breaking));
            }
        }

        return rows;
    }

    private static string DescribeMessage(MessageSnapshot? snapshot) => snapshot == null
        ? string.Empty
        : $"0x{snapshot.Id:X} · {(snapshot.IsExtId ? "扩展" : "标准")} · DLC {snapshot.Dlc}";

    private static string DescribeSignal(SignalSnapshot? snapshot) => snapshot == null
        ? string.Empty
        : $"{snapshot.StartBit}|{snapshot.Length}@{snapshot.ByteOrder} · factor {snapshot.Factor.ToString("G17", CultureInfo.InvariantCulture)}";
}
