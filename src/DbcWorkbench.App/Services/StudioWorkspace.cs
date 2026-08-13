using System.Globalization;
using System.IO;
using System.Text;
using DbcWorkbench.Core.Checks;
using DbcWorkbench.Core.Decode;
using DbcWorkbench.Core.Editing;
using EasyDbc.Generators;
using EasyDbc.Models;

namespace DbcWorkbench.App.Services;

public sealed record SaveOutcome(string Path, int ErrorCount, int WarningCount);
public sealed record WorkspaceSnapshot(
    Dbc Document,
    long Revision,
    uint? SelectedMessageId,
    bool SelectedMessageIsExtended,
    string? FilePath);
public sealed record PreparedSave(WorkspaceSnapshot Snapshot, Dbc ReparsedDocument, SaveOutcome Outcome);

public sealed class StudioWorkspace
{
    private long _revision;

    public StudioWorkspace()
    {
        Document = DbcDocumentEditor.CreateNew();
    }

    public Dbc Document { get; private set; }
    public IReadOnlyList<Message> Messages => Document.Messages.ToList();
    public Message? SelectedMessage { get; private set; }
    public string? FilePath { get; private set; }
    public bool IsDirty { get; private set; }

    public void NewDocument()
    {
        Document = DbcDocumentEditor.CreateNew();
        SelectedMessage = null;
        FilePath = null;
        IsDirty = false;
        _revision++;
    }

    public void Open(string path)
    {
        long expectedRevision = _revision;
        Dbc loaded = LoadDocument(path);
        ApplyOpenedDocument(loaded, path, expectedRevision);
    }

    public static Dbc LoadDocument(string path) => DbcFileLoader.Load(path);

    public void ApplyOpenedDocument(Dbc document, string path, long expectedRevision)
    {
        ArgumentNullException.ThrowIfNull(document);
        EnsureRevision(expectedRevision);
        Document = document;
        SelectedMessage = Document.Messages.FirstOrDefault();
        FilePath = Path.GetFullPath(path);
        IsDirty = false;
        _revision++;
    }

    public void ApplyMaintenanceDocument(Dbc document, long expectedRevision)
    {
        ArgumentNullException.ThrowIfNull(document);
        EnsureRevision(expectedRevision);
        Document = document;
        SelectedMessage = Document.Messages.FirstOrDefault();
        FilePath = null;
        IsDirty = true;
        _revision++;
    }

    public void SelectMessage(Message? message)
    {
        if (message != null && !Document.Messages.Contains(message))
            throw new ArgumentException("所选报文不属于当前文档", nameof(message));
        SelectedMessage = message;
    }

    public void AddMessage(DbcMessageDefinition definition)
    {
        Document = DbcDocumentEditor.AddMessage(Document, definition);
        SelectedMessage = Document.Messages.Single(message =>
            message.ID == definition.Id && message.IsExtID == definition.IsExtended);
        IsDirty = true;
        _revision++;
    }

    public void AddSignal(DbcSignalDefinition definition)
    {
        Message selected = SelectedMessage
            ?? throw new InvalidOperationException("请先选择要添加信号的报文");
        Document = DbcDocumentEditor.AddSignal(Document, selected.ID, selected.IsExtID, definition);
        SelectedMessage = Document.Messages.Single(message =>
            message.ID == selected.ID && message.IsExtID == selected.IsExtID);
        IsDirty = true;
        _revision++;
    }

    public SaveOutcome Save(string? path = null)
    {
        string target = path ?? FilePath
            ?? throw new InvalidOperationException("请先指定 DBC 保存路径");
        WorkspaceSnapshot snapshot = CaptureSnapshot();
        PreparedSave prepared = SaveDocument(snapshot, target);
        ApplySavedDocument(prepared);
        return prepared.Outcome;
    }

    public WorkspaceSnapshot CaptureSnapshot() => new(
        Document,
        _revision,
        SelectedMessage?.ID,
        SelectedMessage?.IsExtID ?? false,
        FilePath);

    public static PreparedSave SaveDocument(WorkspaceSnapshot snapshot, string path)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var report = DbcChecker.Check(snapshot.Document);
        if (report.ErrorCount > 0)
            throw new InvalidOperationException(
                $"保存已阻止：存在 {report.ErrorCount} 个 DRC Error，请先修复位重叠、越界或重复定义");

        string generated;
        using (var writer = new StringWriter(CultureInfo.InvariantCulture))
        {
            DbcGenerator.WriteToWriter(snapshot.Document, writer);
            generated = writer.ToString();
        }

        Dbc reparsed = DbcFileLoader.Parse(generated);
        EnsureLosslessRoundTrip(snapshot.Document, reparsed);

        string fullPath = Path.GetFullPath(path);
        string? directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        WriteAtomically(fullPath, generated);

        return new PreparedSave(
            snapshot,
            reparsed,
            new SaveOutcome(fullPath, report.ErrorCount, report.WarningCount));
    }

    public void ApplySavedDocument(PreparedSave prepared)
    {
        ArgumentNullException.ThrowIfNull(prepared);
        if (_revision != prepared.Snapshot.Revision
            || !ReferenceEquals(Document, prepared.Snapshot.Document))
            throw new InvalidOperationException("保存期间文档已发生更改，旧保存结果未覆盖当前编辑");

        Document = prepared.ReparsedDocument;
        SelectedMessage = prepared.Snapshot.SelectedMessageId.HasValue
            ? Document.Messages.SingleOrDefault(message =>
                message.ID == prepared.Snapshot.SelectedMessageId.Value
                && message.IsExtID == prepared.Snapshot.SelectedMessageIsExtended)
            : Document.Messages.FirstOrDefault();
        FilePath = prepared.Outcome.Path;
        IsDirty = false;
        _revision++;
    }

    private void EnsureRevision(long expectedRevision)
    {
        if (_revision != expectedRevision)
            throw new InvalidOperationException("后台操作期间文档已发生更改，旧结果未覆盖当前编辑");
    }

    private static void EnsureLosslessRoundTrip(Dbc original, Dbc reparsed)
    {
        IReadOnlyList<string> unsupported = DbcRoundTripValidator.FindLosses(original, reparsed);

        if (unsupported.Count > 0)
            throw new InvalidOperationException(
                $"保存已阻止：当前 DBC 包含生成器无法无损保存的结构（{string.Join("、", unsupported)}）");
    }

    private static void WriteAtomically(string fullPath, string content)
    {
        string directory = Path.GetDirectoryName(fullPath)
            ?? throw new InvalidOperationException("无法确定 DBC 保存目录");
        string temporaryPath = Path.Combine(
            directory,
            $".{Path.GetFileName(fullPath)}.{Guid.NewGuid():N}.tmp");

        try
        {
            using (var stream = new FileStream(
                temporaryPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 64 * 1024,
                FileOptions.WriteThrough))
            using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
            {
                writer.Write(content);
                writer.Flush();
                stream.Flush(flushToDisk: true);
            }
            File.Move(temporaryPath, fullPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporaryPath))
                File.Delete(temporaryPath);
        }
    }

    public DecodedFrame Decode(string canId, bool isExtended, string data)
    {
        uint parsedId = FrameDecoder.ParseCanId(canId, isExtended);
        return FrameDecoder.Decode(Document, parsedId, isExtended, data);
    }
}
