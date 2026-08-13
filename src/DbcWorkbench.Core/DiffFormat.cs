using System.Globalization;
using EasyDbc.Models;

namespace DbcWorkbench.Core
{
    /// <summary>对比结果里各种值的统一显示格式（Comparer 与渲染器共用，避免两处不一致）。</summary>
    public static class DiffFormat
    {
        public static string Hex(uint id) => "0x" + id.ToString("X");
        public static string FrameFormat(bool isExt) => isExt ? "扩展帧(29bit)" : "标准帧(11bit)";
        public static string ByteOrder(byte bo) => bo == 0 ? "Motorola(大端)" : "Intel(小端)";
        public static string Num(double v) => v.ToString("R", CultureInfo.InvariantCulture);
        public static string JoinArray(string[]? arr) => arr == null ? "" : string.Join(",", arr);

        /// <summary>U+FFFD 替换字符——源文件注释编码损坏时会出现这个。</summary>
        public const char ReplacementChar = '�';
        public const string CorruptedCommentMark = "⚠️注释编码损坏";

        /// <summary>该注释是否已损坏（含 U+FFFD 替换字符，源文件转码事故导致，原文不可恢复）。</summary>
        public static bool IsCommentCorrupted(string? comment) =>
            !string.IsNullOrEmpty(comment) && comment.IndexOf(ReplacementChar) >= 0;

        /// <summary>
        /// 净化注释用于展示：含 U+FFFD 的损坏注释返回明确标记，而不是输出一串 �。
        /// 改不了原文（源文件已丢），只是让输出干净且明确告知是源文件问题。
        /// </summary>
        public static string SanitizeComment(string? comment)
        {
            if (string.IsNullOrEmpty(comment)) return "";
            return IsCommentCorrupted(comment) ? CorruptedCommentMark : comment;
        }

        /// <summary>有无符号：Signed/Unsigned/IEEEFloat/IEEEDouble 的中文可读串。</summary>
        public static string ValueType(DbcValueType t) => t switch
        {
            DbcValueType.Signed => "Signed(有符号)",
            DbcValueType.Unsigned => "Unsigned(无符号)",
            DbcValueType.IEEEFloat => "Float(32位浮点)",
            DbcValueType.IEEEDouble => "Double(64位浮点)",
            _ => t.ToString(),
        };

        /// <summary>
        /// 安全读取报文周期 GenMsgCycleTime。不用库 Message.CycleTime() 扩展——它硬编码假定
        /// Integer，遇到定义为 FLOAT 的 DBC 会空引用崩溃。这里按实际 DataType 取值。
        /// </summary>
        public static string CycleTime(Message m)
        {
            if (m.CustomProperties == null
                || !m.CustomProperties.TryGetValue("GenMsgCycleTime", out var prop)
                || prop?.CustomPropertyDefinition == null)
                return "";

            return prop.CustomPropertyDefinition.DataType switch
            {
                CustomPropertyDataType.Integer => prop.IntegerCustomProperty?.Value.ToString() ?? "",
                CustomPropertyDataType.Hex => prop.HexCustomProperty?.Value.ToString() ?? "",
                CustomPropertyDataType.Float => prop.FloatCustomProperty != null ? Num(prop.FloatCustomProperty.Value) : "",
                _ => "",
            };
        }

        /// <summary>Signal.InitialValue 属性内部按类型分支、通常安全；仍加 try 兜底防个别畸形 DBC。</summary>
        public static double SafeInitialValue(Signal s)
        {
            try { return s.InitialValue; }
            catch { return 0; }
        }

        /// <summary>统计整份 DBC 里已损坏（含 U+FFFD）的注释条数——报文/信号/节点注释。</summary>
        public static int CountCorruptedComments(Dbc dbc)
        {
            int n = 0;
            foreach (var m in dbc.Messages)
            {
                if (IsCommentCorrupted(m.Comment)) n++;
                foreach (var s in m.Signals)
                    if (IsCommentCorrupted(s.Comment)) n++;
            }
            foreach (var node in dbc.Nodes)
                if (IsCommentCorrupted(node.Comment)) n++;
            return n;
        }
    }
}
