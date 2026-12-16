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

internal sealed record WorkspaceHistoryEntry(
    Dbc Document,
    uint? SelectedMessageId,
    bool SelectedMessageIsExtended,
    bool IsDirty);

public sealed class StudioWorkspace
{
    private const int MaxUndoDepth = 50;
    private long _revision;
    private readonly List<WorkspaceHistoryEntry> _undoStack = new();
    private readonly List<WorkspaceHistoryEntry> _redoStack = new();

    public StudioWorkspace()
    {
        Document = DbcDocumentEditor.CreateNew();
    }

    public Dbc Document { get; private set; }
    public IReadOnlyList<Message> Messages => Document.Messages.ToList();
    public Message? SelectedMessage { get; private set; }
    public string? FilePath { get; private set; }
    public bool IsDirty { get; private set; }
    public bool CanUndo => _undoStack.Count > 0;
    public bool CanRedo => _redoStack.Count > 0;

    public void NewDocument()
    {
        Document = DbcDocumentEditor.CreateNew();
        SelectedMessage = null;
        FilePath = null;
        IsDirty = false;
        ClearHistory();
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
        ClearHistory();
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
        ClearHistory();
        _revision++;
    }

    public void SelectMessage(Message? message)
    {
        if (message != null && !Document.Messages.Contains(message))
            throw new ArgumentException("所选报文不属于当前文档", nameof(message));
        SelectedMessage = message;
    }

    public void AddNode(string name, string comment = "")
    {
        ApplyEdit(
            DbcDocumentEditor.AddNode(Document, name, comment),
            SelectedMessage?.ID,
            SelectedMessage?.IsExtID ?? false);
    }

    public void UpdateNode(string existingName, string newName, string comment = "")
    {
        ApplyEdit(
            DbcDocumentEditor.UpdateNode(Document, existingName, newName, comment),
            SelectedMessage?.ID,
            SelectedMessage?.IsExtID ?? false);
    }

    public void DeleteNode(string name)
    {
        ApplyEdit(
            DbcDocumentEditor.DeleteNode(Document, name),
            SelectedMessage?.ID,
            SelectedMessage?.IsExtID ?? false);
    }

    public void AddMessage(DbcMessageDefinition definition)
    {
        ApplyEdit(
            DbcDocumentEditor.AddMessage(Document, definition),
            definition.Id,
            definition.IsExtended);
    }

    public void UpdateMessage(uint originalId, bool originalIsExtended, DbcMessageDefinition definition)
    {
        ApplyEdit(
            DbcDocumentEditor.UpdateMessage(Document, originalId, originalIsExtended, definition),
            definition.Id,
            definition.IsExtended);
    }

    public void DeleteMessage(uint messageId, bool isExtended)
    {
        Dbc next = DbcDocumentEditor.DeleteMessage(Document, messageId, isExtended);
        Message? fallback = next.Messages.FirstOrDefault();
        ApplyEdit(next, fallback?.ID, fallback?.IsExtID ?? false);
    }

    public void DuplicateMessage(uint messageId, bool isExtended)
    {
        var previousKeys = Document.Messages
            .Select(m => (m.ID, m.IsExtID))
            .ToHashSet();
        Dbc next = DbcDocumentEditor.DuplicateMessage(Document, messageId, isExtended);
        Message added = next.Messages.Last(m => !previousKeys.Contains((m.ID, m.IsExtID)));
        ApplyEdit(next, added.ID, added.IsExtID);
    }

    public void AddSignal(DbcSignalDefinition definition)
    {
        Message selected = SelectedMessage
            ?? throw new InvalidOperationException("请先选择要添加信号的报文");
        ApplyEdit(
            DbcDocumentEditor.AddSignal(Document, selected.ID, selected.IsExtID, definition),
            selected.ID,
            selected.IsExtID);
    }

    public void UpdateSignal(string originalSignalName, DbcSignalDefinition definition)
    {
        Message selected = SelectedMessage
            ?? throw new InvalidOperationException("请先选择报文");
        ApplyEdit(
            DbcDocumentEditor.UpdateSignal(Document, selected.ID, selected.IsExtID, originalSignalName, definition),
            selected.ID,
            selected.IsExtID);
    }

    public void DeleteSignal(string signalName)
    {
        Message selected = SelectedMessage
            ?? throw new InvalidOperationException("请先选择报文");
        ApplyEdit(
            DbcDocumentEditor.DeleteSignal(Document, selected.ID, selected.IsExtID, signalName),
            selected.ID,
            selected.IsExtID);
    }

    public void DuplicateSignal(string signalName)
    {
        Message selected = SelectedMessage
            ?? throw new InvalidOperationException("请先选择报文");
        ApplyEdit(
            DbcDocumentEditor.DuplicateSignal(Document, selected.ID, selected.IsExtID, signalName),
            selected.ID,
            selected.IsExtID);
    }

    public void AddSignalGroup(DbcSignalGroupDefinition definition)
    {
        Message selected = SelectedMessage
            ?? throw new InvalidOperationException("请先选择报文");
        ApplyEdit(
            DbcDocumentEditor.AddSignalGroup(Document, selected.ID, selected.IsExtID, definition),
            selected.ID,
            selected.IsExtID);
    }

    public void UpdateSignalGroup(string originalGroupName, DbcSignalGroupDefinition definition)
    {
        Message selected = SelectedMessage
            ?? throw new InvalidOperationException("请先选择报文");
        ApplyEdit(
            DbcDocumentEditor.UpdateSignalGroup(Document, selected.ID, selected.IsExtID, originalGroupName, definition),
            selected.ID,
            selected.IsExtID);
    }

    public void DeleteSignalGroup(string groupName)
    {
        Message selected = SelectedMessage
            ?? throw new InvalidOperationException("请先选择报文");
        ApplyEdit(
            DbcDocumentEditor.DeleteSignalGroup(Document, selected.ID, selected.IsExtID, groupName),
            selected.ID,
            selected.IsExtID);
    }

    public void SetCustomPropertyValue(
        DbcPropertyScope scope,
        string propertyName,
        string valueText,
        string? nodeName = null,
        uint? messageId = null,
        bool? isExtended = null,
        string? signalName = null)
    {
        ApplyEdit(
            DbcDocumentEditor.SetCustomPropertyValue(
                Document, scope, propertyName, valueText, nodeName, messageId, isExtended, signalName),
            SelectedMessage?.ID,
            SelectedMessage?.IsExtID ?? false);
    }

    public void AddCustomPropertyDefinition(DbcPropertyScope scope, DbcCustomPropertySpec spec)
    {
        ApplyEdit(
            DbcDocumentEditor.AddCustomPropertyDefinition(Document, scope, spec),
            SelectedMessage?.ID,
            SelectedMessage?.IsExtID ?? false);
    }

    public void RemoveCustomPropertyDefinition(DbcPropertyScope scope, string propertyName)
    {
        ApplyEdit(
            DbcDocumentEditor.RemoveCustomPropertyDefinition(Document, scope, propertyName),
            SelectedMessage?.ID,
            SelectedMessage?.IsExtID ?? false);
    }

    public bool Undo()
    {
        if (_undoStack.Count == 0) return false;
        _redoStack.Add(CaptureHistoryEntry());
        WorkspaceHistoryEntry entry = _undoStack[^1];
        _undoStack.RemoveAt(_undoStack.Count - 1);
        RestoreHistoryEntry(entry);
        return true;
    }

    public bool Redo()
    {
        if (_redoStack.Count == 0) return false;
        _undoStack.Add(CaptureHistoryEntry());
        WorkspaceHistoryEntry entry = _redoStack[^1];
        _redoStack.RemoveAt(_redoStack.Count - 1);
        RestoreHistoryEntry(entry);
        return true;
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

    public DecodedFrame Decode(string canId, bool isExtended, string data)
    {
        uint parsedId = FrameDecoder.ParseCanId(canId, isExtended);
        return FrameDecoder.Decode(Document, parsedId, isExtended, data);
    }

    public EncodedFrame Encode(uint canId, bool isExtended, IReadOnlyDictionary<string, double> physicalValues)
        => FrameEncoder.Encode(Document, canId, isExtended, physicalValues);

    private void ApplyEdit(Dbc nextDocument, uint? nextSelectedMessageId, bool nextSelectedExtended)
    {
        _undoStack.Add(CaptureHistoryEntry());
        if (_undoStack.Count > MaxUndoDepth)
            _undoStack.RemoveAt(0);
        _redoStack.Clear();

        Document = nextDocument;
        SelectedMessage = nextSelectedMessageId.HasValue
            ? Document.Messages.SingleOrDefault(message =>
                message.ID == nextSelectedMessageId.Value
                && message.IsExtID == nextSelectedExtended)
            : null;
        IsDirty = true;
        _revision++;
    }

    private WorkspaceHistoryEntry CaptureHistoryEntry() => new(
        Document,
        SelectedMessage?.ID,
        SelectedMessage?.IsExtID ?? false,
        IsDirty);

    private void RestoreHistoryEntry(WorkspaceHistoryEntry entry)
    {
        Document = entry.Document;
        SelectedMessage = entry.SelectedMessageId.HasValue
            ? Document.Messages.SingleOrDefault(message =>
                message.ID == entry.SelectedMessageId.Value
                && message.IsExtID == entry.SelectedMessageIsExtended)
            : Document.Messages.FirstOrDefault();
        IsDirty = entry.IsDirty;
        _revision++;
    }

    private void ClearHistory()
    {
        _undoStack.Clear();
        _redoStack.Clear();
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
}
