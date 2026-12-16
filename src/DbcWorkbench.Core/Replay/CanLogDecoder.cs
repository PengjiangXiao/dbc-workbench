using System.Globalization;
using System.Text;
using DbcWorkbench.Core.Decode;
using EasyDbc.Models;

namespace DbcWorkbench.Core.Replay
{
    /// <summary>按 DBC 定义批量解码离线 CAN 日志并聚合信号时间序列。</summary>
    public static class CanLogDecoder
    {
        public static CanLogReplaySession Decode(Dbc dbc, CanLogParseResult log)
        {
            ArgumentNullException.ThrowIfNull(dbc);
            ArgumentNullException.ThrowIfNull(log);

            var messageLookup = dbc.Messages
                .Where(m => m.DLC > 0 && !string.Equals(m.Name, "VECTOR__INDEPENDENT_SIG_MSG", StringComparison.Ordinal))
                .GroupBy(m => (m.ID, m.IsExtID))
                .Where(g => g.Count() == 1)
                .ToDictionary(g => g.Key, g => g.First());

            var replayedFrames = new List<ReplayedFrameRow>();
            var seriesAccumulators = new Dictionary<string, SeriesAccumulator>(StringComparer.Ordinal);
            var unknownIds = new HashSet<uint>();
            int matchedCount = 0;
            int unmatchedCount = 0;

            for (int i = 0; i < log.Frames.Count; i++)
            {
                CanLogFrame frame = log.Frames[i];
                string hex = string.Join(" ", frame.Data.Select(b => b.ToString("X2", CultureInfo.InvariantCulture)));

                if (!messageLookup.TryGetValue((frame.CanId, frame.IsExtended), out Message? msg)
                    || frame.Data.Length != msg.DLC)
                {
                    unmatchedCount++;
                    unknownIds.Add(frame.CanId);
                    continue;
                }

                DecodedFrame decoded;
                try
                {
                    decoded = FrameDecoder.Decode(dbc, frame.CanId, frame.IsExtended, hex);
                }
                catch
                {
                    unmatchedCount++;
                    continue;
                }

                matchedCount++;
                string summary = string.Join(", ", decoded.Signals.Take(4).Select(s =>
                {
                    string val = string.IsNullOrEmpty(s.ValueDescription)
                        ? s.PhysicalValue.ToString("G6", CultureInfo.InvariantCulture)
                        : $"{s.PhysicalValue:G6}({s.ValueDescription})";
                    return string.IsNullOrEmpty(s.Unit) ? $"{s.Name}={val}" : $"{s.Name}={val} {s.Unit}";
                }));
                if (decoded.Signals.Count > 4)
                    summary += $" …(+{decoded.Signals.Count - 4})";

                replayedFrames.Add(new ReplayedFrameRow(
                    i + 1,
                    frame.TimestampSeconds,
                    frame.CanId,
                    frame.IsExtended,
                    decoded.MessageName,
                    hex,
                    summary));

                foreach (DecodedSignal sig in decoded.Signals)
                {
                    string key = $"{decoded.MessageName}.{sig.Name}";
                    if (!seriesAccumulators.TryGetValue(key, out SeriesAccumulator? acc))
                    {
                        acc = new SeriesAccumulator(key, decoded.MessageName, sig.Name, sig.Unit);
                        seriesAccumulators[key] = acc;
                    }
                    acc.Add(frame.TimestampSeconds, sig.PhysicalValue, sig.ValueDescription);
                }
            }

            var series = seriesAccumulators.Values
                .Select(acc => acc.Build())
                .OrderBy(s => s.MessageName, StringComparer.Ordinal)
                .ThenBy(s => s.SignalName, StringComparer.Ordinal)
                .ToList();

            double duration = log.Frames.Count > 1
                ? Math.Max(0, log.EndTimestamp - log.StartTimestamp)
                : 0;

            return new CanLogReplaySession
            {
                SourceFormat = log.FormatName,
                TotalFrames = log.Frames.Count,
                MatchedFrames = matchedCount,
                UnmatchedFrames = unmatchedCount,
                DurationSeconds = duration,
                Frames = replayedFrames,
                Series = series,
                UnknownCanIds = unknownIds.OrderBy(id => id).ToList(),
            };
        }

        public static string ExportSeriesToCsv(IEnumerable<SignalTimeSeries> selectedSeries)
        {
            ArgumentNullException.ThrowIfNull(selectedSeries);
            var sb = new StringBuilder();
            sb.AppendLine("timestamp_s,signal_key,message,signal,physical_value,unit,value_description");

            var rows = selectedSeries
                .SelectMany(s => s.Points.Select(p => (s.Key, s.MessageName, s.SignalName, s.Unit, Point: p)))
                .OrderBy(item => item.Point.TimestampSeconds)
                .ThenBy(item => item.Key, StringComparer.Ordinal);

            foreach (var item in rows)
            {
                string desc = item.Point.ValueDescription.Replace("\"", "\"\"");
                sb.AppendLine(string.Create(
                    CultureInfo.InvariantCulture,
                    $"{item.Point.TimestampSeconds:F6},{item.Key},{item.MessageName},{item.SignalName},{item.Point.PhysicalValue:G17},{item.Unit},\"{desc}\""));
            }

            return sb.ToString();
        }

        private sealed class SeriesAccumulator
        {
            private readonly string _key;
            private readonly string _messageName;
            private readonly string _signalName;
            private readonly string _unit;
            private readonly List<SignalSamplePoint> _points = new();
            private double _min = double.PositiveInfinity;
            private double _max = double.NegativeInfinity;
            private double _sum;

            public SeriesAccumulator(string key, string messageName, string signalName, string unit)
            {
                _key = key;
                _messageName = messageName;
                _signalName = signalName;
                _unit = unit;
            }

            public void Add(double timestamp, double value, string valueDesc)
            {
                _points.Add(new SignalSamplePoint(timestamp, value, valueDesc));
                if (value < _min) _min = value;
                if (value > _max) _max = value;
                _sum += value;
            }

            public SignalTimeSeries Build()
            {
                double min = _points.Count > 0 ? _min : 0;
                double max = _points.Count > 0 ? _max : 0;
                double avg = _points.Count > 0 ? _sum / _points.Count : 0;
                return new SignalTimeSeries(_key, _messageName, _signalName, _unit, _points, min, max, avg);
            }
        }
    }
}
