using System.Globalization;
using System.Text;

namespace DbcWorkbench.Core.Analysis
{
    public static class BusAnalysisReporter
    {
        public static string RenderMarkdown(BusLoadReport load, NetworkTopology topology, string dbcName)
        {
            ArgumentNullException.ThrowIfNull(load);
            ArgumentNullException.ThrowIfNull(topology);

            var sb = new StringBuilder();
            sb.AppendLine($"# 总线负载与 ECU 拓扑分析报告 — {dbcName}");
            sb.AppendLine();
            sb.AppendLine($"- 协议模式：{(load.Options.Protocol == BusProtocolMode.CanFd ? $"CAN FD ({load.Options.NominalBitrateBps / 1000}k / {load.Options.DataBitrateBps / 1000}k)" : $"经典 CAN ({load.Options.NominalBitrateBps / 1000}k)")}");
            sb.AppendLine($"- 标称总负载率：**{load.NominalLoadPercent:F2}%**（最坏位填充：**{load.WorstCaseLoadPercent:F2}%**，评估：**{load.HealthLabel}**）");
            sb.AppendLine($"- 报文统计：共 {load.TotalMessageCount} 条（周期 {load.PeriodicMessageCount} / 事件或未设周期 {load.AperiodicMessageCount}），平均位利用率 {load.AverageBitUtilizationPercent:F1}%");
            sb.AppendLine();

            sb.AppendLine("## ECU 节点负载与收发统计");
            sb.AppendLine();
            sb.AppendLine("| 节点 | Tx 报文 | Rx 报文 | Tx 信号 | Rx 信号 | Tx 标称负载 | Tx 最坏负载 | 负载占比 |");
            sb.AppendLine("| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |");
            foreach (NodeBusLoadRow node in load.Nodes)
            {
                sb.AppendLine(string.Create(
                    CultureInfo.InvariantCulture,
                    $"| {node.NodeName} | {node.TxMessageCount} | {node.RxMessageCount} | {node.TxSignalCount} | {node.RxSignalCount} | {node.TxNominalLoadPercent:F2}% | {node.TxWorstCaseLoadPercent:F2}% | {node.ShareOfTotalLoadPercent:F1}% |"));
            }
            sb.AppendLine();

            sb.AppendLine("## 报文负载明细");
            sb.AppendLine();
            sb.AppendLine("| 报文 | ID | 类型 | DLC | 发送节点 | 周期 (ms) | 标称负载 | 最坏负载 | 位利用率 |");
            sb.AppendLine("| --- | --- | --- | ---: | --- | ---: | ---: | ---: | ---: |");
            foreach (MessageBusLoadRow msg in load.Messages)
            {
                string cycleText = msg.CycleTimeMs.HasValue
                    ? (msg.IsAssumedCycle ? $"{msg.CycleTimeMs}*" : msg.CycleTimeMs.Value.ToString(CultureInfo.InvariantCulture))
                    : "-";
                string typeText = msg.IsCanFd ? "CAN FD" : (msg.IsExtended ? "扩展" : "标准");
                sb.AppendLine(string.Create(
                    CultureInfo.InvariantCulture,
                    $"| {msg.MessageName} | 0x{msg.CanId:X} | {typeText} | {msg.Dlc} | {msg.Transmitter} | {cycleText} | {msg.NominalLoadPercent:F2}% | {msg.WorstCaseLoadPercent:F2}% | {msg.BitUtilizationPercent:F1}% |"));
            }
            sb.AppendLine();

            sb.AppendLine("## ECU 通信连线");
            sb.AppendLine();
            sb.AppendLine("| 发送节点 | 接收节点 | 报文数 | 信号数 | 报文列表 |");
            sb.AppendLine("| --- | --- | ---: | ---: | --- |");
            foreach (TopologyLink link in topology.Links)
            {
                sb.AppendLine($"| {link.SourceNode} | {link.TargetNode} | {link.MessageNames.Count} | {link.SignalCount} | {string.Join(", ", link.MessageNames)} |");
            }

            return sb.ToString();
        }
    }
}
