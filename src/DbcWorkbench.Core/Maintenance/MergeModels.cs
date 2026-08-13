using EasyDbc.Models;

namespace DbcWorkbench.Core.Maintenance;

public sealed record MergeInput(string SourceName, Dbc Dbc);

public enum MergeConflictKind
{
    DuplicateNodeName,
    DuplicateMessageName,
    DuplicateFrameIdentity,
    GlobalPropertyDefinition,
    GlobalPropertyValue,
}

public sealed record MergeConflict(
    MergeConflictKind Kind,
    string Identity,
    int FirstSourceOrder,
    string FirstSourceName,
    int ConflictingSourceOrder,
    string ConflictingSourceName,
    bool IsBlocking = false,
    string? Detail = null);

public sealed class MergeAnalysis
{
    public MergeAnalysis(IEnumerable<MergeConflict> conflicts)
    {
        ArgumentNullException.ThrowIfNull(conflicts);
        Conflicts = Array.AsReadOnly(conflicts.ToArray());
    }

    public IReadOnlyList<MergeConflict> Conflicts { get; }
    public bool HasBlockingConflicts => Conflicts.Any(conflict => conflict.IsBlocking);
}

public sealed class MergeResult
{
    public MergeResult(Dbc dbc, IEnumerable<MergeConflict> conflicts)
    {
        Dbc = dbc ?? throw new ArgumentNullException(nameof(dbc));
        ArgumentNullException.ThrowIfNull(conflicts);
        Conflicts = Array.AsReadOnly(conflicts.ToArray());
    }

    public Dbc Dbc { get; }
    public IReadOnlyList<MergeConflict> Conflicts { get; }
}
