namespace DbcWorkbench.Core.Replay
{
    public sealed record CanLogFrame(
        double TimestampSeconds,
        int Channel,
        uint CanId,
        bool IsExtended,
        bool IsTx,
        byte[] Data,
        int SourceLineNumber);

    public sealed record CanLogParseResult(
        string FormatName,
        IReadOnlyList<CanLogFrame> Frames,
        int SkippedLineCount,
        double StartTimestamp,
        double EndTimestamp);

    public sealed record ReplayedFrameRow(
        int FrameIndex,
        double TimestampSeconds,
        uint CanId,
        bool IsExtended,
        string MessageName,
        string HexData,
        string Summary);

    public sealed record SignalSamplePoint(
        double TimestampSeconds,
        double PhysicalValue,
        string ValueDescription);

    public sealed record SignalTimeSeries(
        string Key,
        string MessageName,
        string SignalName,
        string Unit,
        IReadOnlyList<SignalSamplePoint> Points,
        double MinValue,
        double MaxValue,
        double AvgValue);

    public sealed class CanLogReplaySession
    {
        public string SourceFormat { get; init; } = string.Empty;
        public int TotalFrames { get; init; }
        public int MatchedFrames { get; init; }
        public int UnmatchedFrames { get; init; }
        public double DurationSeconds { get; init; }
        public IReadOnlyList<ReplayedFrameRow> Frames { get; init; } = Array.Empty<ReplayedFrameRow>();
        public IReadOnlyList<SignalTimeSeries> Series { get; init; } = Array.Empty<SignalTimeSeries>();
        public IReadOnlyList<uint> UnknownCanIds { get; init; } = Array.Empty<uint>();
    }
}
