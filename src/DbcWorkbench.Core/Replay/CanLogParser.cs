using System.Globalization;
using System.Text;
using DbcWorkbench.Core.Decode;

namespace DbcWorkbench.Core.Replay
{
    /// <summary>纯离线解析 Vector ASC 与通用 CSV CAN 日志。</summary>
    public static class CanLogParser
    {
        public static CanLogParseResult ParseFile(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
                throw new ArgumentException("日志文件路径不能为空", nameof(path));
            if (!File.Exists(path))
                throw new FileNotFoundException($"找不到日志文件：{path}", path);

            if (string.Equals(Path.GetExtension(path), ".blf", StringComparison.OrdinalIgnoreCase))
                return BlfLogParser.ParseFile(path);

            byte[] header = new byte[8];
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                int read = fs.Read(header, 0, header.Length);
                if (read >= 8 && BlfLogParser.LooksLikeBlf(header.AsSpan(0, read)))
                    return BlfLogParser.ParseFile(path);
            }

            string content = File.ReadAllText(path, Encoding.UTF8);
            return ParseText(content, path);
        }

        public static CanLogParseResult ParseBlf(byte[] data)
        {
            ArgumentNullException.ThrowIfNull(data);
            return BlfLogParser.ParseBytes(data);
        }

        public static CanLogParseResult ParseBlf(Stream stream) => BlfLogParser.ParseStream(stream);

        public static CanLogParseResult ParseText(string content, string? fileNameHint = null)
        {
            ArgumentNullException.ThrowIfNull(content);

            string ext = Path.GetExtension(fileNameHint ?? string.Empty);
            bool isCsv = string.Equals(ext, ".csv", StringComparison.OrdinalIgnoreCase);
            bool isAsc = string.Equals(ext, ".asc", StringComparison.OrdinalIgnoreCase);

            if (!isCsv && !isAsc)
            {
                string firstNonEmpty = content
                    .Split(new[] { "\r\n", "\n", "\r" }, StringSplitOptions.RemoveEmptyEntries)
                    .Select(l => l.Trim())
                    .FirstOrDefault(l => !string.IsNullOrEmpty(l)) ?? string.Empty;
                isCsv = firstNonEmpty.Contains(',') && !firstNonEmpty.StartsWith("date ", StringComparison.OrdinalIgnoreCase);
            }

            return isCsv ? ParseCsv(content) : ParseAsc(content);
        }

        private static CanLogParseResult ParseAsc(string content)
        {
            var frames = new List<CanLogFrame>();
            int skipped = 0;
            bool hexBase = true;
            string[] lines = content.Split(new[] { "\r\n", "\n", "\r" }, StringSplitOptions.None);

            for (int lineIdx = 0; lineIdx < lines.Length; lineIdx++)
            {
                string line = lines[lineIdx].Trim();
                if (string.IsNullOrEmpty(line)
                    || line.StartsWith("//", StringComparison.Ordinal)
                    || line.StartsWith("date ", StringComparison.OrdinalIgnoreCase)
                    || line.StartsWith("internal ", StringComparison.OrdinalIgnoreCase)
                    || line.StartsWith("Begin Triggerblock", StringComparison.OrdinalIgnoreCase)
                    || line.StartsWith("End Triggerblock", StringComparison.OrdinalIgnoreCase)
                    || line.StartsWith("no internal", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (line.StartsWith("base ", StringComparison.OrdinalIgnoreCase))
                {
                    if (line.Contains("dec", StringComparison.OrdinalIgnoreCase))
                        hexBase = false;
                    else if (line.Contains("hex", StringComparison.OrdinalIgnoreCase))
                        hexBase = true;
                    continue;
                }

                if (line.Contains("ErrorFrame", StringComparison.OrdinalIgnoreCase)
                    || line.Contains("Statistic:", StringComparison.OrdinalIgnoreCase))
                {
                    skipped++;
                    continue;
                }

                string[] tokens = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                if (tokens.Length < 6 || !double.TryParse(tokens[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double timestamp))
                {
                    skipped++;
                    continue;
                }

                if (string.Equals(tokens[1], "CANFD", StringComparison.OrdinalIgnoreCase))
                {
                    if (TryParseAscCanFd(tokens, timestamp, hexBase, lineIdx + 1, out CanLogFrame? fdFrame))
                        frames.Add(fdFrame!);
                    else
                        skipped++;
                    continue;
                }

                if (TryParseAscClassic(tokens, timestamp, hexBase, lineIdx + 1, out CanLogFrame? classicFrame))
                    frames.Add(classicFrame!);
                else
                    skipped++;
            }

            return BuildResult("ASC", frames, skipped);
        }

        private static bool TryParseAscClassic(
            string[] tokens,
            double timestamp,
            bool hexBase,
            int lineNumber,
            out CanLogFrame? frame)
        {
            frame = null;
            if (!int.TryParse(tokens[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int channel))
                return false;

            if (!TryParseCanIdToken(tokens[2], hexBase, out uint canId, out bool isExtended))
                return false;

            string dir = tokens[3];
            if (!string.Equals(dir, "Rx", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(dir, "Tx", StringComparison.OrdinalIgnoreCase))
                return false;

            bool isTx = string.Equals(dir, "Tx", StringComparison.OrdinalIgnoreCase);

            int typeIndex = 4;
            if (typeIndex >= tokens.Length || !string.Equals(tokens[typeIndex], "d", StringComparison.OrdinalIgnoreCase))
                return false;

            int lenIndex = 5;
            if (lenIndex >= tokens.Length
                || !int.TryParse(tokens[lenIndex], NumberStyles.Integer, CultureInfo.InvariantCulture, out int dlc)
                || dlc is < 0 or > 64)
                return false;

            if (tokens.Length < lenIndex + 1 + dlc)
                return false;

            var data = new byte[dlc];
            for (int i = 0; i < dlc; i++)
            {
                if (!TryParseByteToken(tokens[lenIndex + 1 + i], hexBase, out data[i]))
                    return false;
            }

            frame = new CanLogFrame(timestamp, channel, canId, isExtended, isTx, data, lineNumber);
            return true;
        }

        private static bool TryParseAscCanFd(
            string[] tokens,
            double timestamp,
            bool hexBase,
            int lineNumber,
            out CanLogFrame? frame)
        {
            frame = null;
            // Format: <ts> CANFD <ch> <Rx|Tx> <id[x]> ... <dlc> <dataLen> <b0> <b1> ...
            if (tokens.Length < 10) return false;
            if (!int.TryParse(tokens[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int channel))
                return false;

            string dir = tokens[3];
            if (!string.Equals(dir, "Rx", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(dir, "Tx", StringComparison.OrdinalIgnoreCase))
                return false;
            bool isTx = string.Equals(dir, "Tx", StringComparison.OrdinalIgnoreCase);

            if (!TryParseCanIdToken(tokens[4], hexBase, out uint canId, out bool isExtended))
                return false;

            // Find <dlc(hex 0..F)> <dataLen(dec 0..64)> followed by <dataLen> byte tokens
            for (int idx = 5; idx <= tokens.Length - 2; idx++)
            {
                if (tokens[idx].Length == 1
                    && int.TryParse(tokens[idx], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int dlc)
                    && dlc is >= 0 and <= 15
                    && int.TryParse(tokens[idx + 1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int dataLen)
                    && dataLen is >= 0 and <= 64
                    && idx + 2 + dataLen <= tokens.Length)
                {
                    if (dataLen == 0 && idx + 2 < tokens.Length && TryParseByteToken(tokens[idx + 2], hexBase, out _))
                        continue;

                    // Require payload to reach end of line or be followed by non-byte metadata
                    if (idx + 2 + dataLen < tokens.Length && TryParseByteToken(tokens[idx + 2 + dataLen], hexBase, out _))
                        continue;

                    var data = new byte[dataLen];
                    bool ok = true;
                    for (int b = 0; b < dataLen; b++)
                    {
                        if (!TryParseByteToken(tokens[idx + 2 + b], hexBase, out data[b]))
                        {
                            ok = false;
                            break;
                        }
                    }
                    if (ok)
                    {
                        frame = new CanLogFrame(timestamp, channel, canId, isExtended, isTx, data, lineNumber);
                        return true;
                    }
                }
            }
            return false;
        }

        private static CanLogParseResult ParseCsv(string content)
        {
            var frames = new List<CanLogFrame>();
            int skipped = 0;
            string[] lines = content.Split(new[] { "\r\n", "\n", "\r" }, StringSplitOptions.None);

            int headerIndex = -1;
            for (int i = 0; i < lines.Length; i++)
            {
                string trimmed = lines[i].Trim();
                if (!string.IsNullOrEmpty(trimmed) && !trimmed.StartsWith("#", StringComparison.Ordinal))
                {
                    headerIndex = i;
                    break;
                }
            }
            if (headerIndex < 0)
                throw new InvalidDataException("CSV 日志为空");

            string[] headers = SplitCsvLine(lines[headerIndex])
                .Select(h => h.Trim().ToLowerInvariant())
                .ToArray();

            int tsCol = FindColumn(headers, "timestamp", "time", "t", "timestamp_s", "time_s");
            int idCol = FindColumn(headers, "id", "can_id", "canid", "arbitration_id");
            if (tsCol < 0 || idCol < 0)
                throw new InvalidDataException("CSV 缺少必需的时间戳列（timestamp/time）或 ID 列（id/can_id）");

            int chCol = FindColumn(headers, "channel", "ch");
            int extCol = FindColumn(headers, "extended", "ext", "is_extended", "isext");
            int dirCol = FindColumn(headers, "dir", "direction");
            int dataCol = FindColumn(headers, "data", "payload", "bytes", "hex");

            var byteCols = new List<int>();
            if (dataCol < 0)
            {
                for (int b = 0; b < 64; b++)
                {
                    int col = FindColumn(headers, $"d{b}", $"b{b}", $"byte{b}");
                    if (col < 0) break;
                    byteCols.Add(col);
                }
                if (byteCols.Count == 0)
                    throw new InvalidDataException("CSV 缺少数据列（data/payload 或 d0..d7）");
            }

            for (int i = headerIndex + 1; i < lines.Length; i++)
            {
                string rawLine = lines[i].Trim();
                if (string.IsNullOrEmpty(rawLine) || rawLine.StartsWith("#", StringComparison.Ordinal))
                    continue;

                string[] cols = SplitCsvLine(rawLine);
                if (cols.Length <= Math.Max(tsCol, idCol))
                {
                    skipped++;
                    continue;
                }

                if (!double.TryParse(cols[tsCol].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double timestamp))
                {
                    skipped++;
                    continue;
                }

                if (!TryParseCanIdToken(cols[idCol].Trim(), hexBase: true, out uint canId, out bool isExtended))
                {
                    skipped++;
                    continue;
                }

                if (extCol >= 0 && extCol < cols.Length && TryParseBoolToken(cols[extCol], out bool parsedExt))
                    isExtended = parsedExt;
                else if (canId > 0x7FFu)
                    isExtended = true;

                int channel = 1;
                if (chCol >= 0 && chCol < cols.Length)
                    int.TryParse(cols[chCol].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out channel);

                bool isTx = false;
                if (dirCol >= 0 && dirCol < cols.Length)
                    isTx = string.Equals(cols[dirCol].Trim(), "tx", StringComparison.OrdinalIgnoreCase);

                byte[] data;
                try
                {
                    if (dataCol >= 0 && dataCol < cols.Length)
                    {
                        data = FrameDecoder.ParseHexData(cols[dataCol]);
                    }
                    else
                    {
                        var byteList = new List<byte>();
                        foreach (int bCol in byteCols)
                        {
                            if (bCol >= cols.Length || string.IsNullOrWhiteSpace(cols[bCol])) break;
                            if (!TryParseByteToken(cols[bCol].Trim(), hexBase: true, out byte val))
                                throw new FormatException();
                            byteList.Add(val);
                        }
                        if (byteList.Count == 0)
                        {
                            skipped++;
                            continue;
                        }
                        data = byteList.ToArray();
                    }
                }
                catch
                {
                    skipped++;
                    continue;
                }

                frames.Add(new CanLogFrame(timestamp, channel, canId, isExtended, isTx, data, i + 1));
            }

            return BuildResult("CSV", frames, skipped);
        }

        internal static CanLogParseResult BuildResultFromFrames(string format, List<CanLogFrame> frames, int skipped)
            => BuildResult(format, frames, skipped);

        private static CanLogParseResult BuildResult(string format, List<CanLogFrame> frames, int skipped)
        {
            double start = frames.Count > 0 ? frames.Min(f => f.TimestampSeconds) : 0;
            double end = frames.Count > 0 ? frames.Max(f => f.TimestampSeconds) : 0;
            return new CanLogParseResult(format, frames, skipped, start, end);
        }

        private static bool TryParseCanIdToken(string token, bool hexBase, out uint canId, out bool isExtended)
        {
            isExtended = false;
            canId = 0;
            string s = token.Trim();
            if (s.EndsWith("x", StringComparison.OrdinalIgnoreCase))
            {
                isExtended = true;
                s = s[..^1];
            }

            bool explicitHex = s.StartsWith("0x", StringComparison.OrdinalIgnoreCase);
            if (explicitHex) s = s[2..];

            NumberStyles style = (hexBase || explicitHex) ? NumberStyles.AllowHexSpecifier : NumberStyles.Integer;
            if (!uint.TryParse(s, style, CultureInfo.InvariantCulture, out canId))
                return false;

            if (canId > 0x7FFu) isExtended = true;
            return canId <= 0x1FFFFFFFu;
        }

        private static bool TryParseByteToken(string token, bool hexBase, out byte value)
        {
            string s = token.Trim();
            bool explicitHex = s.StartsWith("0x", StringComparison.OrdinalIgnoreCase);
            if (explicitHex) s = s[2..];
            NumberStyles style = (hexBase || explicitHex) ? NumberStyles.AllowHexSpecifier : NumberStyles.Integer;
            return byte.TryParse(s, style, CultureInfo.InvariantCulture, out value);
        }

        private static bool TryParseBoolToken(string token, out bool value)
        {
            string s = token.Trim();
            if (s is "1" or "true" or "TRUE" or "True" or "ext" or "EXT")
            {
                value = true;
                return true;
            }
            if (s is "0" or "false" or "FALSE" or "False" or "std" or "STD")
            {
                value = false;
                return true;
            }
            value = false;
            return false;
        }

        private static int FindColumn(string[] headers, params string[] candidates)
        {
            for (int i = 0; i < headers.Length; i++)
            {
                if (candidates.Contains(headers[i], StringComparer.OrdinalIgnoreCase))
                    return i;
            }
            return -1;
        }

        private static string[] SplitCsvLine(string line)
        {
            var result = new List<string>();
            var current = new StringBuilder();
            bool inQuotes = false;
            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];
                if (c == '"')
                {
                    if (inQuotes && i + 1 < line.Length && line[i + 1] == '"')
                    {
                        current.Append('"');
                        i++;
                    }
                    else
                    {
                        inQuotes = !inQuotes;
                    }
                }
                else if (c == ',' && !inQuotes)
                {
                    result.Add(current.ToString());
                    current.Clear();
                }
                else
                {
                    current.Append(c);
                }
            }
            result.Add(current.ToString());
            return result.ToArray();
        }
    }
}
