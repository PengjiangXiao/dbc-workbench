using DbcWorkbench.Core.Checks;
using DbcWorkbench.Core.Excel;
using EasyDbc.Generators;
using EasyDbc.Models;
using EasyUDE;

namespace DbcWorkbench.Core.Maintenance;

public sealed record FileConversionResult(
    string SourcePath,
    string OutputPath,
    int MessageCount,
    int SignalCount,
    IReadOnlyList<CheckIssue> Issues,
    string? SourceEncoding = null,
    string? OutputEncoding = null);

public sealed class FileConversionService
{
    private readonly MaintenanceService _maintenanceService = new();

    public FileConversionResult ConvertDbcToExcel(string sourceDbcPath, string targetExcelPath)
    {
        (string sourcePath, string targetPath) = ValidatePaths(
            sourceDbcPath,
            targetExcelPath,
            new[] { ".dbc" },
            new[] { ".xlsx", ".xls" });

        Dbc dbc = StrictDbcParser.ParsePath(sourcePath);
        string? sourceEncoding = DetectSourceEncoding(sourcePath);
        _maintenanceService.ExportExcel(dbc, targetPath, sourceEncoding);
        return CreateResult(sourcePath, targetPath, dbc, sourceEncoding, null);
    }

    public FileConversionResult ConvertExcelToDbc(
        string sourceExcelPath,
        string targetDbcPath,
        TargetEncoding? outputEncoding = null) =>
        ConvertExcelToDbc(sourceExcelPath, targetDbcPath, outputEncoding, template: null);

    public FileConversionResult ConvertExcelToDbc(
        string sourceExcelPath,
        string targetDbcPath,
        TargetEncoding? outputEncoding,
        OemExcelMappingTemplate? template)
    {
        (string sourcePath, string targetPath) = ValidatePaths(
            sourceExcelPath,
            targetDbcPath,
            new[] { ".xlsx", ".xls" },
            new[] { ".dbc" });

        bool useOemTemplate = template is { IsStandardWorkbench: false };
        Dbc dbc = useOemTemplate
            ? OemExcelImporter.Import(sourcePath, template!)
            : _maintenanceService.ImportExcel(sourcePath);
        string? sourceEncoding = useOemTemplate ? null : WorkbookMetadata.ReadSourceDbcEncodingFromFile(sourcePath);
        TargetEncoding resolvedEncoding = useOemTemplate && !outputEncoding.HasValue && ContainsNonAsciiText(dbc)
            ? TargetEncoding.GBK
            : ResolveOutputEncoding(sourceEncoding, outputEncoding, dbc);
        Dbc validated = WriteDbcAtomically(dbc, targetPath, resolvedEncoding);
        return CreateResult(
            sourcePath,
            targetPath,
            validated,
            sourceEncoding,
            EncodingCatalog.GetDisplayName(resolvedEncoding));
    }

    private static FileConversionResult CreateResult(
        string sourcePath,
        string outputPath,
        Dbc dbc,
        string? sourceEncoding,
        string? outputEncoding)
    {
        CheckReport report = DbcChecker.Check(dbc);
        return new FileConversionResult(
            sourcePath,
            outputPath,
            dbc.Messages.Count(),
            dbc.Messages.Sum(message => message.Signals.Count()),
            Array.AsReadOnly(report.Issues.ToArray()),
            sourceEncoding,
            outputEncoding);
    }

    private static (string SourcePath, string TargetPath) ValidatePaths(
        string sourcePath,
        string targetPath,
        IReadOnlyCollection<string> sourceExtensions,
        IReadOnlyCollection<string> targetExtensions)
    {
        if (string.IsNullOrWhiteSpace(sourcePath))
        {
            throw new ArgumentException("请选择源文件。", nameof(sourcePath));
        }
        if (string.IsNullOrWhiteSpace(targetPath))
        {
            throw new ArgumentException("请选择目标文件。", nameof(targetPath));
        }

        string fullSourcePath = Path.GetFullPath(sourcePath);
        string fullTargetPath = Path.GetFullPath(targetPath);
        if (string.Equals(fullSourcePath, fullTargetPath, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException(
                "源文件与目标文件不能是同一路径，禁止覆盖源文件。",
                nameof(targetPath));
        }
        if (!HasExtension(fullSourcePath, sourceExtensions))
        {
            throw new ArgumentException(
                $"不支持源文件扩展名 '{Path.GetExtension(fullSourcePath)}'。支持：{string.Join(", ", sourceExtensions)}。",
                nameof(sourcePath));
        }
        if (!HasExtension(fullTargetPath, targetExtensions))
        {
            throw new ArgumentException(
                $"不支持目标文件扩展名 '{Path.GetExtension(fullTargetPath)}'。支持：{string.Join(", ", targetExtensions)}。",
                nameof(targetPath));
        }

        return (fullSourcePath, fullTargetPath);
    }

    private static bool HasExtension(string path, IReadOnlyCollection<string> extensions)
        => extensions.Any(extension => string.Equals(
            Path.GetExtension(path), extension, StringComparison.OrdinalIgnoreCase));

    private static Dbc WriteDbcAtomically(
        Dbc dbc,
        string targetPath,
        TargetEncoding targetEncoding)
    {
        string? directory = Path.GetDirectoryName(targetPath);
        if (directory is null)
        {
            throw new ArgumentException("目标文件路径必须包含目录。", nameof(targetPath));
        }

        string temporaryPath = Path.Combine(
            directory,
            $".{Path.GetFileNameWithoutExtension(targetPath)}.{Guid.NewGuid():N}.tmp.dbc");
        Exception? primaryException = null;
        try
        {
            System.Text.Encoding encoding = EncodingCatalog.GetStrictEncoding(targetEncoding);
            try
            {
                using var writer = new StreamWriter(temporaryPath, append: false, encoding);
                DbcGenerator.WriteToWriter(dbc, writer);
            }
            catch (System.Text.EncoderFallbackException exception)
            {
                throw new InvalidOperationException(
                    $"输出编码 {EncodingCatalog.GetDisplayName(targetEncoding)} 无法表示 Excel 中的全部字符，" +
                    "请改用 UTF-8 或 GB18030。",
                    exception);
            }

            string generatedText;
            try
            {
                generatedText = encoding.GetString(File.ReadAllBytes(temporaryPath));
            }
            catch (System.Text.DecoderFallbackException exception)
            {
                throw new InvalidDataException(
                    $"生成的 DBC 无法按目标编码 {EncodingCatalog.GetDisplayName(targetEncoding)} 严格读取。",
                    exception);
            }

            generatedText = RemoveLeadingBom(generatedText);
            Dbc validated = StrictDbcParser.ParseText(generatedText, temporaryPath);
            if (!SerializedModelsAreEquivalent(dbc, validated))
            {
                DbcDiff diff = CompareNormalizedModelsForDisplay(dbc, validated);
                throw new InvalidDataException(
                    "生成的 DBC 与 Excel 中的内容不一致，已取消覆盖目标文件。" +
                    FormatDifferences(diff));
            }
            File.Move(temporaryPath, targetPath, overwrite: true);
            return validated;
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

    private static string? DetectSourceEncoding(string path)
    {
        var handler = new CharsetHandler();
        using FileStream source = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        string detected = handler.GetCharset(source);
        return EncodingCatalog.TryResolve(detected, out TargetEncoding encoding)
            ? encoding.ToString()
            : null;
    }

    private static TargetEncoding ResolveOutputEncoding(
        string? sourceEncoding,
        TargetEncoding? requestedEncoding,
        Dbc dbc)
    {
        if (requestedEncoding.HasValue)
        {
            return requestedEncoding.Value;
        }

        if (EncodingCatalog.TryResolve(sourceEncoding, out TargetEncoding detected)
            && EncodingCatalog.Options.Any(option => option.Value.Equals(detected) && option.IsSupported))
        {
            return detected;
        }

        if (ContainsNonAsciiText(dbc))
        {
            throw new InvalidOperationException(
                "该 Excel 没有记录源 DBC 编码，且包含非 ASCII 文本，无法安全自动判断应输出 UTF-8 还是 GBK。" +
                "请明确选择 GBK（兼容 Vector CANdb++ 3.1）或 UTF-8 后重新转换。");
        }
        return TargetEncoding.UTF_8;
    }

    private static bool ContainsNonAsciiText(Dbc dbc)
    {
        using var writer = new StringWriter(System.Globalization.CultureInfo.InvariantCulture);
        DbcGenerator.WriteToWriter(dbc, writer);
        return writer.ToString().Any(character => character > 0x7F);
    }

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

    private static bool SerializedModelsAreEquivalent(Dbc expected, Dbc actual)
    {
        Dbc normalizedExpected = DbcDeepCloner.Clone(expected);
        Dbc normalizedActual = DbcDeepCloner.Clone(actual);
        NormalizeSerializedModel(normalizedExpected);
        NormalizeSerializedModel(normalizedActual);
        return DbcModelEquivalence.AreEquivalent(normalizedExpected, normalizedActual);
    }

    private static DbcDiff CompareNormalizedModelsForDisplay(Dbc expected, Dbc actual)
    {
        Dbc normalizedExpected = DbcDeepCloner.Clone(expected);
        Dbc normalizedActual = DbcDeepCloner.Clone(actual);
        NormalizeSerializedModel(normalizedExpected);
        NormalizeSerializedModel(normalizedActual);
        return DbcComparer.Compare(normalizedExpected, normalizedActual);
    }

    private static void NormalizeSerializedModel(Dbc dbc)
    {
        foreach (Node node in dbc.Nodes)
        {
            node.Comment = NormalizeOptionalText(node.Comment);
        }
        foreach (Message message in dbc.Messages)
        {
            message.Comment = NormalizeOptionalText(message.Comment);
            message.AdditionalTransmitters ??= Array.Empty<string>();
            foreach (Signal signal in message.Signals)
            {
                signal.Comment = NormalizeOptionalText(signal.Comment);
                if (signal.Receiver is null
                    || signal.Receiver.Length == 0
                    || signal.Receiver.All(receiver => receiver == "Vector__XXX"))
                {
                    signal.Receiver = Array.Empty<string>();
                }
            }
        }
        foreach (EnvironmentVariable environment in dbc.EnvironmentVariables)
        {
            environment.Comment = NormalizeOptionalText(environment.Comment);
        }
    }

    private static string? NormalizeOptionalText(string? value)
    {
        string? normalized = value?.Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n');
        return string.IsNullOrEmpty(normalized) ? null : normalized;
    }

    private static string RemoveLeadingBom(string text)
        => text.Length > 0 && text[0] == '\uFEFF' ? text[1..] : text;

    private static string FormatDifferences(DbcDiff diff)
    {
        var details = new List<string>();
        foreach (NodeDiff node in diff.NodeDiffs.Take(3))
        {
            details.Add($"节点 {node.Name}：{node.Kind}");
        }
        foreach (MessageDiff message in diff.MessageDiffs)
        {
            string identity = $"报文 {message.Name}（0x{(message.RevId ?? message.BaseId ?? 0):X}）";
            if (message.Kind is ChangeKind.Added or ChangeKind.Removed or ChangeKind.Renamed)
            {
                details.Add($"{identity}：{message.Kind}");
            }
            foreach (FieldChange change in message.FieldChanges)
            {
                details.Add($"{identity} {change.Field}：'{change.OldValue}' -> '{change.NewValue}'");
            }
            foreach (SignalDiff signal in message.SignalDiffs)
            {
                if (signal.Kind is ChangeKind.Added or ChangeKind.Removed)
                {
                    details.Add($"{identity} 信号 {signal.SignalName}：{signal.Kind}");
                }
                foreach (FieldChange change in signal.FieldChanges)
                {
                    details.Add($"{identity} 信号 {signal.SignalName} {change.Field}：'{change.OldValue}' -> '{change.NewValue}'");
                }
            }
            if (details.Count >= 5) break;
        }

        return details.Count == 0
            ? string.Empty
            : $" 首批差异：{string.Join("；", details.Take(5))}。";
    }
}
