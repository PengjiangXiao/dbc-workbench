using EasyDbc.Generators;
using EasyDbc.Models;
using EasyDbc.Parsers;
using EasyUDE;
using DbcWorkbench.Core.Excel;
using System.Globalization;
using System.Text;

namespace DbcWorkbench.Core.Maintenance;

public sealed class MaintenanceService
{
    private const double MaximumExcelCycleTimeMilliseconds = 3_600_000;

    public Dbc ImportExcel(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        int sheetIndex = ExcelWorkbookValidator.ValidateFirstSheet(path);

        var parser = new ExcelParser
        {
            ParseSignalGroupColumns = true,
        };
        ExcelParserState state = parser.ParseSheetIndexFromPath(path, sheetIndex, out Dbc dbc);
        if (state != ExcelParserState.Success || dbc is null)
        {
            throw new InvalidOperationException(
                $"无法从工作簿 '{path}' 导入 DBC。Excel 解析器状态：{ExcelParserStateText(state)}。");
        }

        return dbc;
    }

    public void ExportExcel(Dbc dbc, string path, string? sourceDbcEncoding = null)
    {
        ArgumentNullException.ThrowIfNull(dbc);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        string targetPath = Path.GetFullPath(path);
        string extension = Path.GetExtension(targetPath);
        string? directory = Path.GetDirectoryName(targetPath);
        if (directory is null)
        {
            throw new ArgumentException("目标文件路径必须包含目录。", nameof(path));
        }

        string temporaryPath = Path.Combine(
            directory,
            $".{Path.GetFileNameWithoutExtension(targetPath)}.{Guid.NewGuid():N}.tmp{extension}");
        Exception? primaryException = null;
        try
        {
            ValidateExcelCycleTimes(dbc);
            var generator = new ExcelGenerator
            {
                IncludeSignalGroupColumns = true,
            };
            WriteStatus status = generator.WriteToFile(DbcDeepCloner.Clone(dbc), temporaryPath);
            if (status != WriteStatus.Success)
            {
                throw new InvalidOperationException(
                    $"无法导出 Excel 工作簿到 '{targetPath}'。Excel 生成器状态：{WriteStatusText(status)}。",
                    generator.LastException);
            }

            WorkbookMetadata.WriteToFile(
                temporaryPath,
                DbcWorkbookType.DbcEditableMatrix,
                sourceDbcEncoding);
            ExcelColumnSizer.ApplyEditableWorkbookToFile(temporaryPath);
            WorkbookArtifactValidator.ValidateEditableMatrix(temporaryPath);

            File.Move(temporaryPath, targetPath, overwrite: true);
        }
        catch (Exception exception)
        {
            primaryException = exception;
            throw;
        }
        finally
        {
            TryDeleteTemporaryFile(temporaryPath, primaryException is not null);
        }
    }

    internal static string ExcelParserStateText(ExcelParserState state) => state switch
    {
        ExcelParserState.Success => "成功",
        ExcelParserState.ReadNullError => "未读取到工作表内容",
        ExcelParserState.FormatError => "格式错误",
        ExcelParserState.PathError => "路径错误",
        ExcelParserState.ReadPermissionError => "无读取权限",
        ExcelParserState.UnknownError => "未知错误",
        _ => "未知状态",
    };

    internal static string WriteStatusText(WriteStatus status) => status switch
    {
        WriteStatus.Success => "成功",
        WriteStatus.FormatError => "格式错误",
        WriteStatus.PathError => "路径错误",
        WriteStatus.WritePermissionError => "无写入权限",
        WriteStatus.UnknownError => "未知错误",
        _ => "未知状态",
    };

    private static void ValidateExcelCycleTimes(Dbc dbc)
    {
        foreach (Message message in dbc.Messages)
        {
            if (!message.CustomProperties.TryGetValue("GenMsgCycleTime", out CustomProperty? property))
            {
                continue;
            }

            double value = property.CustomPropertyDefinition.DataType switch
            {
                CustomPropertyDataType.Integer => property.IntegerCustomProperty?.Value ?? 0,
                CustomPropertyDataType.Hex => property.HexCustomProperty?.Value ?? 0,
                CustomPropertyDataType.Float => property.FloatCustomProperty?.Value ?? 0,
                _ => double.NaN,
            };
            if (!double.IsFinite(value)
                || value < 0
                || value > MaximumExcelCycleTimeMilliseconds
                || value != Math.Truncate(value))
            {
                throw new InvalidOperationException(
                    $"报文 '{message.Name}' 的 GenMsgCycleTime=" +
                    $"{FormatCycleTimeValue(property, value)}。" +
                    $"Excel 编辑工作簿仅支持 0..{MaximumExcelCycleTimeMilliseconds:0} " +
                    "范围内的非负整数毫秒周期。");
            }
        }
    }

    private static string FormatCycleTimeValue(CustomProperty property, double value)
    {
        if (double.IsFinite(value))
        {
            return value.ToString(CultureInfo.InvariantCulture);
        }

        return $"不支持的属性类型 {property.CustomPropertyDefinition.DataType}";
    }

    public MergeAnalysis AnalyzeMerge(IReadOnlyList<MergeInput> inputs)
    {
        ArgumentNullException.ThrowIfNull(inputs);

        var conflicts = new List<MergeConflict>();
        var nodesByName = new Dictionary<string, SourceReference>(StringComparer.Ordinal);
        var messagesByName = new Dictionary<string, SourceReference>(StringComparer.Ordinal);
        var messagesByFrame = new Dictionary<(uint Id, bool IsExtended), SourceReference>();
        var globalPropertiesByName = new Dictionary<string, GlobalPropertyReference>(StringComparer.Ordinal);

        for (int inputIndex = 0; inputIndex < inputs.Count; inputIndex++)
        {
            MergeInput input = inputs[inputIndex]
                ?? throw new ArgumentException($"第 {inputIndex + 1} 个合并输入为空。", nameof(inputs));
            ArgumentNullException.ThrowIfNull(input.Dbc);
            if (string.IsNullOrWhiteSpace(input.SourceName))
            {
                throw new ArgumentException($"第 {inputIndex + 1} 个合并输入的来源名称不能为空。", nameof(inputs));
            }
            int sourceOrder = inputIndex + 1;

            foreach (Node node in input.Dbc.Nodes ?? Array.Empty<Node>())
            {
                AddConflictOrRemember(
                    nodesByName,
                    node.Name,
                    MergeConflictKind.DuplicateNodeName,
                    node.Name,
                    sourceOrder,
                    input.SourceName,
                    conflicts);
            }

            foreach (Message message in input.Dbc.Messages ?? Array.Empty<Message>())
            {
                AddConflictOrRemember(
                    messagesByName,
                    message.Name,
                    MergeConflictKind.DuplicateMessageName,
                    message.Name,
                    sourceOrder,
                    input.SourceName,
                    conflicts);
                AddConflictOrRemember(
                    messagesByFrame,
                    (message.ID, message.IsExtID),
                    MergeConflictKind.DuplicateFrameIdentity,
                    FormatFrameIdentity(message.ID, message.IsExtID),
                    sourceOrder,
                    input.SourceName,
                    conflicts);
            }

            foreach (CustomProperty property in input.Dbc.GlobalProperties ?? Array.Empty<CustomProperty>())
            {
                string propertyName = property.CustomPropertyDefinition?.Name ?? string.Empty;
                if (!globalPropertiesByName.TryGetValue(propertyName, out GlobalPropertyReference? first))
                {
                    globalPropertiesByName.Add(
                        propertyName,
                        new GlobalPropertyReference(sourceOrder, input.SourceName, property));
                    continue;
                }

                if (!GlobalPropertyDefinitionsEqual(first.Property, property))
                {
                    conflicts.Add(CreateGlobalPropertyConflict(
                        MergeConflictKind.GlobalPropertyDefinition,
                        propertyName,
                        first,
                        sourceOrder,
                        input.SourceName,
                        "不同输入中的全局属性定义不一致。"));
                }
                else if (!GlobalPropertyValuesEqual(first.Property, property))
                {
                    conflicts.Add(CreateGlobalPropertyConflict(
                        MergeConflictKind.GlobalPropertyValue,
                        propertyName,
                        first,
                        sourceOrder,
                        input.SourceName,
                        "不同输入中的全局属性值不一致。"));
                }
            }
        }

        return new MergeAnalysis(conflicts);
    }

    public MergeResult Merge(IReadOnlyList<MergeInput> inputs)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        if (inputs.Count < 2)
        {
            throw new ArgumentException("DBC 合并至少需要两个输入文件。", nameof(inputs));
        }

        MergeAnalysis analysis = AnalyzeMerge(inputs);
        if (analysis.HasBlockingConflicts)
        {
            string identities = string.Join(", ", analysis.Conflicts
                .Where(conflict => conflict.IsBlocking)
                .Select(conflict => conflict.Identity)
                .Distinct(StringComparer.Ordinal));
            throw new InvalidOperationException(
                $"DBC 合并已拒绝，因为全局属性存在阻塞冲突：{identities}。");
        }

        var dbcs = inputs.Select(input => input.Dbc).ToList();
        bool succeeded = DbcGenerator.MergeDbc(dbcs, out Dbc merged);
        if (!succeeded || merged is null || !merged.Messages.Any())
        {
            throw new InvalidOperationException(
                "DBC 合并失败：底层生成器没有返回任何报文。");
        }

        var normalizedGlobalProperties = inputs
            .SelectMany(input => input.Dbc.GlobalProperties ?? Array.Empty<CustomProperty>())
            .GroupBy(property => property.CustomPropertyDefinition?.Name ?? string.Empty, StringComparer.Ordinal)
            .Select(group => group.First())
            .ToList();
        return new MergeResult(
            DbcDeepCloner.Clone(merged, normalizedGlobalProperties),
            analysis.Conflicts);
    }

    public void ConvertEncoding(
        string sourcePath,
        string targetPath,
        TargetEncoding targetEncoding)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetPath);

        string fullSourcePath = Path.GetFullPath(sourcePath);
        string fullTargetPath = Path.GetFullPath(targetPath);
        EncodingOption option = EncodingCatalog.Options.Single(item => EqualityComparer<TargetEncoding>.Default.Equals(item.Value, targetEncoding));
        if (!option.IsSupported)
        {
            throw new NotSupportedException(
                $"当前运行环境不支持目标编码 {EncodingCatalog.GetDisplayName(targetEncoding)}。" +
                (string.IsNullOrWhiteSpace(option.UnsupportedReason)
                    ? string.Empty
                    : $" 原因：{option.UnsupportedReason}"));
        }
        if (string.Equals(fullSourcePath, fullTargetPath, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException(
                "源文件与目标文件不能是同一路径，禁止覆盖源文件。",
                nameof(targetPath));
        }

        string? directory = Path.GetDirectoryName(fullTargetPath);
        if (directory is null)
        {
            throw new ArgumentException("目标文件路径必须包含目录。", nameof(targetPath));
        }

        string temporaryPath = Path.Combine(
            directory,
            $".{Path.GetFileNameWithoutExtension(fullTargetPath)}.{Guid.NewGuid():N}.tmp.dbc");
        Exception? primaryException = null;
        try
        {
            Dbc sourceDbc = StrictDbcParser.ParsePath(fullSourcePath);
            string sourceText = ReadDetectedSourceText(fullSourcePath);
            System.Text.Encoding strictTargetEncoding = EncodingCatalog.GetStrictEncoding(targetEncoding);
            try
            {
                strictTargetEncoding.GetBytes(sourceText);
            }
            catch (System.Text.EncoderFallbackException exception)
            {
                throw new InvalidOperationException(
                    $"目标编码 {EncodingCatalog.GetDisplayName(targetEncoding)} 无法表示源文件 '{fullSourcePath}' 中的全部字符。",
                    exception);
            }

            Parser.ConvertEncodingFromPath(fullSourcePath, temporaryPath, targetEncoding);

            string convertedText = strictTargetEncoding.GetString(File.ReadAllBytes(temporaryPath));
            if (!string.Equals(RemoveLeadingBom(sourceText), RemoveLeadingBom(convertedText), StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"转换为 {EncodingCatalog.GetDisplayName(targetEncoding)} 后，DBC 解码文本发生变化，已取消覆盖目标文件：'{fullSourcePath}'。");
            }
            Dbc convertedDbc = StrictDbcParser.ParseText(convertedText, fullTargetPath);
            if (!DbcModelEquivalence.AreEquivalent(sourceDbc, convertedDbc))
            {
                throw new InvalidOperationException(
                    $"转换为 {EncodingCatalog.GetDisplayName(targetEncoding)} 后，DBC 语义发生变化，已取消覆盖目标文件：'{fullSourcePath}'。");
            }

            File.Move(temporaryPath, fullTargetPath, overwrite: true);
        }
        catch (Exception exception)
        {
            primaryException = exception;
            throw;
        }
        finally
        {
            TryDeleteTemporaryFile(temporaryPath, primaryException is not null);
        }
    }

    private static string ReadDetectedSourceText(string path)
    {
        using FileStream source = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        var handler = new CharsetHandler();
        using Stream utf8 = handler.DetectAndConvert(source, TargetEncoding.UTF_8);
        using var reader = new StreamReader(
            utf8,
            new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true),
            detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }

    private static string RemoveLeadingBom(string text)
        => text.Length > 0 && text[0] == '\uFEFF' ? text[1..] : text;

    private static void TryDeleteTemporaryFile(string path, bool suppressFailure)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch when (suppressFailure)
        {
        }
    }

    private static void AddConflictOrRemember<TKey>(
        IDictionary<TKey, SourceReference> seen,
        TKey key,
        MergeConflictKind kind,
        string identity,
        int sourceOrder,
        string sourceName,
        ICollection<MergeConflict> conflicts)
        where TKey : notnull
    {
        if (seen.TryGetValue(key, out SourceReference? first))
        {
            conflicts.Add(new MergeConflict(
                kind,
                identity,
                first.SourceOrder,
                first.SourceName,
                sourceOrder,
                sourceName));
            return;
        }

        seen.Add(key, new SourceReference(sourceOrder, sourceName));
    }

    private static string FormatFrameIdentity(uint id, bool isExtended)
    {
        return $"0x{id:X} ({(isExtended ? "extended" : "standard")})";
    }

    private static MergeConflict CreateGlobalPropertyConflict(
        MergeConflictKind kind,
        string identity,
        GlobalPropertyReference first,
        int conflictingSourceOrder,
        string conflictingSourceName,
        string detail)
        => new(
            kind,
            identity,
            first.SourceOrder,
            first.SourceName,
            conflictingSourceOrder,
            conflictingSourceName,
            IsBlocking: true,
            Detail: detail);

    private static bool GlobalPropertyDefinitionsEqual(CustomProperty first, CustomProperty second)
    {
        CustomPropertyDefinition firstDefinition = first.CustomPropertyDefinition;
        CustomPropertyDefinition secondDefinition = second.CustomPropertyDefinition;
        return firstDefinition.Name == secondDefinition.Name
               && firstDefinition.DataType == secondDefinition.DataType
               && NumericDefinitionEqual(firstDefinition.IntegerCustomProperty, secondDefinition.IntegerCustomProperty)
               && NumericDefinitionEqual(firstDefinition.HexCustomProperty, secondDefinition.HexCustomProperty)
               && NumericDefinitionEqual(firstDefinition.FloatCustomProperty, secondDefinition.FloatCustomProperty)
               && firstDefinition.StringCustomProperty?.Default == secondDefinition.StringCustomProperty?.Default
               && firstDefinition.EnumCustomProperty?.Default == secondDefinition.EnumCustomProperty?.Default
               && (firstDefinition.EnumCustomProperty?.Values ?? Array.Empty<string>())
                   .SequenceEqual(secondDefinition.EnumCustomProperty?.Values ?? Array.Empty<string>(), StringComparer.Ordinal);
    }

    private static bool NumericDefinitionEqual<T>(
        NumericCustomPropertyDefinition<T>? first,
        NumericCustomPropertyDefinition<T>? second)
    {
        return first is null
            ? second is null
            : second is not null
              && EqualityComparer<T>.Default.Equals(first.Minimum, second.Minimum)
              && EqualityComparer<T>.Default.Equals(first.Maximum, second.Maximum)
              && EqualityComparer<T>.Default.Equals(first.Default, second.Default);
    }

    private static bool GlobalPropertyValuesEqual(CustomProperty first, CustomProperty second)
        => first.IntegerCustomProperty?.Value == second.IntegerCustomProperty?.Value
           && first.HexCustomProperty?.Value == second.HexCustomProperty?.Value
           && Nullable.Equals(first.FloatCustomProperty?.Value, second.FloatCustomProperty?.Value)
           && first.StringCustomProperty?.Value == second.StringCustomProperty?.Value
           && first.EnumCustomProperty?.Value == second.EnumCustomProperty?.Value;

    private sealed record SourceReference(int SourceOrder, string SourceName);
    private sealed record GlobalPropertyReference(
        int SourceOrder,
        string SourceName,
        CustomProperty Property);
}

public static class DbcModelEquivalence
{
    public static bool AreEquivalent(Dbc first, Dbc second)
    {
        ArgumentNullException.ThrowIfNull(first);
        ArgumentNullException.ThrowIfNull(second);
        return CreateSignature(first) == CreateSignature(second);
    }

    private static string CreateSignature(Dbc dbc)
    {
        var signature = new SignatureBuilder();
        foreach (Node node in (dbc.Nodes ?? Array.Empty<Node>()).OrderBy(item => item.Name, StringComparer.Ordinal))
        {
            signature.Add("node").Add(node.Name).Add(node.Comment);
            AddProperties(signature, node.CustomProperties?.Values);
            foreach (KeyValuePair<string, EnvironmentVariable> association in
                     node.EnvironmentVariables.OrderBy(item => item.Key, StringComparer.Ordinal))
            {
                signature.Add("node-env").Add(association.Key).Add(association.Value?.Name);
            }
        }

        foreach (Message message in (dbc.Messages ?? Array.Empty<Message>())
                     .OrderBy(item => item.ID)
                     .ThenBy(item => item.IsExtID)
                     .ThenBy(item => item.Name, StringComparer.Ordinal))
        {
            signature.Add("message")
                .Add(message.ID).Add(message.IsExtID).Add(message.Name).Add(message.DLC)
                .Add(message.Transmitter).Add(message.Comment);
            AddStrings(signature, message.AdditionalTransmitters);
            AddProperties(signature, message.CustomProperties?.Values);

            foreach (Signal signal in message.Signals.OrderBy(item => item.Name, StringComparer.Ordinal))
            {
                signature.Add("signal")
                    .Add(signal.Name).Add(signal.StartBit).Add(signal.Length).Add(signal.ByteOrder)
                    .Add(signal.ValueType.ToString()).Add(signal.Factor)
                    .Add(signal.Offset).Add(signal.Minimum).Add(signal.Maximum).Add(signal.Unit)
                    .Add(signal.Comment).Add(signal.Multiplexing).Add(DiffFormat.SafeInitialValue(signal));
                AddStrings(signature, signal.Receiver);
                foreach (KeyValuePair<int, string> value in signal.ValueTableMap.OrderBy(item => item.Key))
                {
                    signature.Add("signal-value").Add(value.Key).Add(value.Value);
                }
                foreach (SignalMultiplexRange range in signal.MultiplexRanges
                             .OrderBy(item => item.MultiplexorSignalName, StringComparer.Ordinal))
                {
                    signature.Add("mux-range").Add(range.MultiplexorSignalName);
                    foreach (MultiplexRange item in range.Ranges.OrderBy(item => item.From).ThenBy(item => item.To))
                    {
                        signature.Add(item.From).Add(item.To);
                    }
                }
                AddProperties(signature, signal.CustomProperties?.Values);
            }

            foreach (SignalGroup group in message.SignalGroups.OrderBy(item => item.Name, StringComparer.Ordinal))
            {
                signature.Add("signal-group").Add(group.Name).Add(group.Repetitions);
                AddStrings(signature, group.SignalNames);
            }
        }

        foreach (EnvironmentVariable environment in (dbc.EnvironmentVariables ?? Array.Empty<EnvironmentVariable>())
                     .OrderBy(item => item.Name, StringComparer.Ordinal))
        {
            signature.Add("environment")
                .Add(environment.Name).Add(environment.Type.ToString()).Add(environment.Unit)
                .Add(environment.Comment).Add(environment.Access.ToString()).Add(environment.ID);
            AddStrings(signature, environment.AccessNodes);
            foreach (KeyValuePair<int, string> value in
                     (environment.ValueTableMap ?? new Dictionary<int, string>()).OrderBy(item => item.Key))
            {
                signature.Add("environment-value").Add(value.Key).Add(value.Value);
            }
            signature.Add(environment.IntegerEnvironmentVariable?.Minimum)
                .Add(environment.IntegerEnvironmentVariable?.Maximum)
                .Add(environment.IntegerEnvironmentVariable?.Default)
                .Add(environment.FloatEnvironmentVariable?.Minimum)
                .Add(environment.FloatEnvironmentVariable?.Maximum)
                .Add(environment.FloatEnvironmentVariable?.Default)
                .Add(environment.DataEnvironmentVariable?.Length);
            AddProperties(signature, environment.CustomProperties?.Values);
        }

        AddProperties(signature, dbc.GlobalProperties);
        return signature.ToString();
    }

    private static void AddProperties(SignatureBuilder signature, IEnumerable<CustomProperty>? properties)
    {
        foreach (CustomProperty property in (properties ?? Array.Empty<CustomProperty>())
                     .OrderBy(item => item.CustomPropertyDefinition?.Name, StringComparer.Ordinal))
        {
            CustomPropertyDefinition? definition = property.CustomPropertyDefinition;
            signature.Add("property").Add(definition?.Name).Add(definition?.DataType.ToString())
                .Add(definition?.IntegerCustomProperty?.Minimum).Add(definition?.IntegerCustomProperty?.Maximum)
                .Add(definition?.IntegerCustomProperty?.Default).Add(definition?.HexCustomProperty?.Minimum)
                .Add(definition?.HexCustomProperty?.Maximum).Add(definition?.HexCustomProperty?.Default)
                .Add(definition?.FloatCustomProperty?.Minimum).Add(definition?.FloatCustomProperty?.Maximum)
                .Add(definition?.FloatCustomProperty?.Default).Add(definition?.StringCustomProperty?.Default)
                .Add(definition?.EnumCustomProperty?.Default);
            AddStrings(signature, definition?.EnumCustomProperty?.Values);
            signature.Add(property.IntegerCustomProperty?.Value).Add(property.HexCustomProperty?.Value)
                .Add(property.FloatCustomProperty?.Value).Add(property.StringCustomProperty?.Value)
                .Add(property.EnumCustomProperty?.Value);
        }
    }

    private static void AddStrings(SignatureBuilder signature, IEnumerable<string>? values)
    {
        string[] items = values?.ToArray() ?? Array.Empty<string>();
        signature.Add(items.Length);
        foreach (string item in items)
        {
            signature.Add(item);
        }
    }

    private sealed class SignatureBuilder
    {
        private readonly StringBuilder _builder = new();

        public SignatureBuilder Add(object? value)
        {
            string text = value switch
            {
                null => "<null>",
                IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
                _ => value.ToString() ?? string.Empty,
            };
            _builder.Append(text.Length).Append(':').Append(text);
            return this;
        }

        public override string ToString() => _builder.ToString();
    }
}
