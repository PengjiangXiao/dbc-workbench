using System.Globalization;

namespace DbcWorkbench.Core.Editing
{
    /// <summary>在信号值表字典与多行可读文本（如 "0 = Off"）之间双向转换。</summary>
    public static class ValueTableText
    {
        public static string Format(IReadOnlyDictionary<int, string>? valueTable)
        {
            if (valueTable == null || valueTable.Count == 0)
                return string.Empty;

            return string.Join(
                Environment.NewLine,
                valueTable
                    .OrderBy(pair => pair.Key)
                    .Select(pair => $"{pair.Key} = {pair.Value}"));
        }

        public static IReadOnlyDictionary<int, string> Parse(string? text)
        {
            var result = new Dictionary<int, string>();
            if (string.IsNullOrWhiteSpace(text))
                return result;

            string[] lines = text.Split(new[] { "\r\n", "\n", "\r" }, StringSplitOptions.None);
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (string.IsNullOrEmpty(line)) continue;

                int lineNumber = i + 1;
                string keyPart;
                string labelPart;

                int eqIndex = line.IndexOf('=');
                int colonIndex = line.IndexOf(':');
                int sepIndex = eqIndex >= 0 ? eqIndex : colonIndex;
                if (sepIndex > 0)
                {
                    keyPart = line[..sepIndex].Trim();
                    labelPart = line[(sepIndex + 1)..].Trim();
                }
                else
                {
                    int spaceIndex = line.IndexOfAny(new[] { ' ', '\t' });
                    if (spaceIndex <= 0)
                        throw new FormatException($"值表第 {lineNumber} 行格式无效，请使用 \"数值 = 描述\"（例如：0 = Off）");
                    keyPart = line[..spaceIndex].Trim();
                    labelPart = line[(spaceIndex + 1)..].Trim();
                }

                if (!int.TryParse(keyPart, NumberStyles.Integer, CultureInfo.InvariantCulture, out int key))
                    throw new FormatException($"值表第 {lineNumber} 行的键值 \"{keyPart}\" 不是有效整数");

                labelPart = Unquote(labelPart);
                if (string.IsNullOrWhiteSpace(labelPart))
                    throw new FormatException($"值表第 {lineNumber} 行缺少描述文本");

                if (!result.TryAdd(key, labelPart))
                    throw new FormatException($"值表第 {lineNumber} 行存在重复键值 {key}");
            }

            return result;
        }

        private static string Unquote(string value)
        {
            if (value.Length >= 2 && value[0] == '"' && value[^1] == '"')
                return value[1..^1].Replace("\\\"", "\"");
            return value;
        }
    }
}
