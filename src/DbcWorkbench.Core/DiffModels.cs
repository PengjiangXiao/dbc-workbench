using EasyDbc.Models;

namespace DbcWorkbench.Core
{
    /// <summary>一条变更的类型。</summary>
    public enum ChangeKind
    {
        Added,    // 新增
        Removed,  // 删除
        Modified, // 属性变更
        Renamed,  // 疑似重命名 / 改 ID（同名不同 ID，或同 ID 不同名）
    }

    /// <summary>一个信号的完整定义快照——供下游（中间件/应用层）拿来做开发。</summary>
    public class SignalSnapshot
    {
        public string Name { get; set; } = string.Empty;
        public ushort StartBit { get; set; }
        public ushort Length { get; set; }
        public byte ByteOrder { get; set; }         // 0=Motorola 1=Intel
        public DbcValueType ValueType { get; set; } // 有无符号 / 浮点
        public double Factor { get; set; }
        public double Offset { get; set; }
        public double Minimum { get; set; }
        public double Maximum { get; set; }
        public double InitialValue { get; set; }
        public string Unit { get; set; } = string.Empty;
        public string Receiver { get; set; } = string.Empty; // 逗号拼接
        public string Comment { get; set; } = string.Empty;
        public string ValueTable { get; set; } = string.Empty;
        public string Multiplexing { get; set; } = string.Empty;
        public string MultiplexRanges { get; set; } = string.Empty;
    }

    /// <summary>一个报文的完整定义快照（报文头 + 其下全部信号），供新增/删除报文展开。</summary>
    public class MessageSnapshot
    {
        public uint Id { get; set; }
        public bool IsExtId { get; set; }
        public ushort Dlc { get; set; }
        public string Transmitter { get; set; } = string.Empty;
        public string AdditionalTransmitters { get; set; } = string.Empty;
        public string CycleTime { get; set; } = string.Empty;
        public string Comment { get; set; } = string.Empty;
        public string SignalGroups { get; set; } = string.Empty;
        public List<SignalSnapshot> Signals { get; set; } = new();
    }

    /// <summary>单个字段的变更：字段名 + 旧值 → 新值 + 是否破坏性。</summary>
    public class FieldChange
    {
        public string Field { get; set; } = string.Empty;
        public string OldValue { get; set; } = string.Empty;
        public string NewValue { get; set; } = string.Empty;
        /// <summary>true = 破坏性变更（下游 ECU 可能收不到帧 / 解错信号 / 需重新标定）。</summary>
        public bool Breaking { get; set; }
    }

    /// <summary>一个信号的差异。</summary>
    public class SignalDiff
    {
        public ChangeKind Kind { get; set; }
        public string MessageName { get; set; } = string.Empty;
        public string SignalName { get; set; } = string.Empty;
        /// <summary>Kind == Modified 时的字段级变更列表。</summary>
        public List<FieldChange> FieldChanges { get; set; } = new();
        /// <summary>Kind == Added/Removed 时该信号的完整定义（供下游开发）。</summary>
        public SignalSnapshot? Snapshot { get; set; }

        /// <summary>本条信号差异是否含破坏性变更。</summary>
        public bool IsBreaking =>
            Kind == ChangeKind.Removed || FieldChanges.Any(c => c.Breaking);
    }

    /// <summary>一个报文的差异（含其下信号差异）。</summary>
    public class MessageDiff
    {
        public ChangeKind Kind { get; set; }
        public uint? BaseId { get; set; }   // 旧版报文 ID（新增时为 null）
        public uint? RevId { get; set; }    // 新版报文 ID（删除时为 null）
        public string Name { get; set; } = string.Empty;
        public List<FieldChange> FieldChanges { get; set; } = new();
        public List<SignalDiff> SignalDiffs { get; set; } = new();
        /// <summary>Kind == Added/Removed 时该报文的完整定义（报文头 + 全部信号）。</summary>
        public MessageSnapshot? Snapshot { get; set; }

        public bool IsBreaking =>
            Kind == ChangeKind.Removed
            || FieldChanges.Any(c => c.Breaking)
            || SignalDiffs.Any(s => s.IsBreaking);
    }

    /// <summary>一个节点（ECU）的差异。本期只做增删。</summary>
    public class NodeDiff
    {
        public ChangeKind Kind { get; set; }
        public string Name { get; set; } = string.Empty;
    }

    /// <summary>对比结果汇总计数。</summary>
    public class DiffSummary
    {
        public int NodesAdded { get; set; }
        public int NodesRemoved { get; set; }

        public int MessagesAdded { get; set; }
        public int MessagesRemoved { get; set; }
        public int MessagesModified { get; set; }
        public int MessagesRenamed { get; set; }

        public int SignalsAdded { get; set; }
        public int SignalsRemoved { get; set; }
        public int SignalsModified { get; set; }

        /// <summary>破坏性变更总条数（报文级 + 信号级）。</summary>
        public int BreakingChanges { get; set; }

        /// <summary>新版文件里已损坏的注释条数（源文件转码事故，非本工具问题）。</summary>
        public int CorruptedComments { get; set; }

        /// <summary>有没有任何差异。</summary>
        public bool HasAnyChange =>
            NodesAdded + NodesRemoved
            + MessagesAdded + MessagesRemoved + MessagesModified + MessagesRenamed
            + SignalsAdded + SignalsRemoved + SignalsModified > 0;
    }

    /// <summary>两份 DBC 的完整对比结果。</summary>
    public class DbcDiff
    {
        public List<NodeDiff> NodeDiffs { get; set; } = new();
        public List<MessageDiff> MessageDiffs { get; set; } = new();
        public DiffSummary Summary { get; set; } = new();
    }
}
