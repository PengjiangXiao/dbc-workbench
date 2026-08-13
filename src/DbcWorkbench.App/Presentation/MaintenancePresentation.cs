using System.Collections.ObjectModel;
using System.IO;
using DbcWorkbench.Core.Maintenance;
using EasyUDE;

namespace DbcWorkbench.App.Presentation;

public sealed record MergeFileItem(string FullPath)
{
    public string FileName => Path.GetFileName(FullPath);
}

public sealed record MergeConflictSummary(
    string Text,
    bool CanExecute,
    bool RequiresConfirmation);

public sealed record MergeConflictRow(
    string Status,
    string Type,
    string Identity,
    string FirstSource,
    string ConflictingSource,
    string Detail);

public sealed record EncodingChoice(
    TargetEncoding Value,
    string DisplayText,
    bool IsEnabled,
    string? UnsupportedReason);

public sealed record DbcOutputEncodingChoice(
    TargetEncoding? Value,
    string DisplayText);

public sealed class MaintenancePresentation
{
    private readonly ObservableCollection<MergeFileItem> _mergeFiles = new();

    public static IReadOnlyList<EncodingChoice> EncodingChoices { get; } =
        Array.AsReadOnly(EncodingCatalog.Options.Select(option => new EncodingChoice(
            option.Value,
            option.IsSupported ? option.DisplayName : $"{option.DisplayName}（不支持）",
            option.IsSupported,
            option.UnsupportedReason)).ToArray());

    public static IReadOnlyList<DbcOutputEncodingChoice> DbcOutputEncodingChoices { get; } =
        Array.AsReadOnly(new[]
        {
            new DbcOutputEncodingChoice(TargetEncoding.GBK, "GBK（Vector CANdb++ 3.1 / 中文 Windows，推荐）"),
            new DbcOutputEncodingChoice(null, "自动（有源编码记录时恢复；旧 Excel 中文需手动选择）"),
            new DbcOutputEncodingChoice(TargetEncoding.UTF_8, "UTF-8"),
            new DbcOutputEncodingChoice(TargetEncoding.GB18030, "GB18030（兼容 GBK）"),
        });

    public ReadOnlyObservableCollection<MergeFileItem> MergeFiles { get; }

    public MaintenancePresentation()
    {
        MergeFiles = new ReadOnlyObservableCollection<MergeFileItem>(_mergeFiles);
    }

    public int AddMergeFiles(IEnumerable<string> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        int added = 0;
        foreach (string path in paths)
        {
            if (!string.Equals(Path.GetExtension(path), ".dbc", StringComparison.OrdinalIgnoreCase))
                continue;

            string fullPath = Path.GetFullPath(path);
            if (_mergeFiles.Any(item => string.Equals(
                    item.FullPath,
                    fullPath,
                    StringComparison.OrdinalIgnoreCase)))
                continue;

            _mergeFiles.Add(new MergeFileItem(fullPath));
            added++;
        }
        return added;
    }

    public bool RemoveMergeFileAt(int index)
    {
        if (index < 0 || index >= _mergeFiles.Count) return false;
        _mergeFiles.RemoveAt(index);
        return true;
    }

    public bool MoveMergeFile(int index, int offset)
    {
        int target = index + offset;
        if (index < 0 || index >= _mergeFiles.Count || target < 0 || target >= _mergeFiles.Count)
            return false;
        _mergeFiles.Move(index, target);
        return true;
    }

    public static MergeConflictSummary Summarize(MergeAnalysis analysis)
    {
        ArgumentNullException.ThrowIfNull(analysis);
        int count = analysis.Conflicts.Count;
        string details = string.Join("、", analysis.Conflicts
            .GroupBy(conflict => conflict.Kind)
            .Select(group => $"{ConflictKindText(group.Key)} {group.Count()}"));
        if (analysis.HasBlockingConflicts)
        {
            int blocking = analysis.Conflicts.Count(conflict => conflict.IsBlocking);
            return new MergeConflictSummary(
                $"检测到共 {count} 项冲突，其中 {blocking} 项阻塞（{details}），已阻止执行合并。",
                CanExecute: false,
                RequiresConfirmation: false);
        }
        if (count > 0)
        {
            return new MergeConflictSummary(
                $"检测到 {count} 项非阻塞冲突（{details}），执行前需要明确确认。",
                CanExecute: true,
                RequiresConfirmation: true);
        }
        return new MergeConflictSummary("未检测到冲突，可以执行合并。", true, false);
    }

    public static IReadOnlyList<MergeConflictRow> BuildConflictRows(MergeAnalysis analysis)
    {
        ArgumentNullException.ThrowIfNull(analysis);
        return analysis.Conflicts.Select(conflict => new MergeConflictRow(
            conflict.IsBlocking ? "阻塞" : "非阻塞",
            ConflictKindText(conflict.Kind),
            LocalizeIdentity(conflict.Identity),
            $"{conflict.FirstSourceOrder}. {conflict.FirstSourceName}",
            $"{conflict.ConflictingSourceOrder}. {conflict.ConflictingSourceName}",
            ConflictDetailText(conflict))).ToArray();
    }

    public static bool CanProceed(MergeConflictSummary summary, bool confirmed)
    {
        ArgumentNullException.ThrowIfNull(summary);
        return summary.CanExecute && (!summary.RequiresConfirmation || confirmed);
    }

    public static void EnsureDistinctPaths(string sourcePath, string targetPath)
    {
        if (string.IsNullOrWhiteSpace(sourcePath) || string.IsNullOrWhiteSpace(targetPath)) return;
        if (string.Equals(
                Path.GetFullPath(sourcePath),
                Path.GetFullPath(targetPath),
                StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("目标文件不能覆盖源文件，请选择其他保存路径。");
    }

    private static string ConflictKindText(MergeConflictKind kind) => kind switch
    {
        MergeConflictKind.DuplicateNodeName => "同名节点",
        MergeConflictKind.DuplicateMessageName => "同名报文",
        MergeConflictKind.DuplicateFrameIdentity => "重复帧标识",
        MergeConflictKind.GlobalPropertyDefinition => "全局属性定义",
        MergeConflictKind.GlobalPropertyValue => "全局属性值",
        _ => kind.ToString(),
    };

    private static string LocalizeIdentity(string identity) => identity
        .Replace("(standard)", "(标准帧)", StringComparison.Ordinal)
        .Replace("(extended)", "(扩展帧)", StringComparison.Ordinal);

    private static string ConflictDetailText(MergeConflict conflict) => conflict.Kind switch
    {
        MergeConflictKind.GlobalPropertyDefinition => "属性定义不同，无法安全自动合并",
        MergeConflictKind.GlobalPropertyValue => "属性值不同，无法安全自动合并",
        _ => "前面的文件优先，后续同项将被忽略",
    };
}
