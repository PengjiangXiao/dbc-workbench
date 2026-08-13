using EasyDbc.Models;

namespace DbcWorkbench.Core.Test
{
    /// <summary>构造测试用 Dbc/Message/Signal 的小工具。</summary>
    internal static class DbcTestData
    {
        public static Dbc MakeDbc(IEnumerable<Node> nodes, IEnumerable<Message> messages)
        {
            return new Dbc(
                nodes,
                messages,
                new List<EnvironmentVariable>(),
                new List<CustomProperty>());
        }

        public static Node Node(string name) => new Node { Name = name };

        public static Message Msg(uint id, string name, ushort dlc = 8,
            string transmitter = "ECU", bool isExtId = false, params Signal[] signals)
        {
            var m = new Message
            {
                ID = id,
                Name = name,
                DLC = dlc,
                Transmitter = transmitter,
                IsExtID = isExtId,
                Signals = signals.ToList(),
            };
            foreach (var s in m.Signals)
                s.Parent = m;
            return m;
        }

        public static Signal Sig(string name, ushort startBit = 0, ushort length = 8,
            byte byteOrder = 1, double factor = 1, double offset = 0,
            double min = 0, double max = 255, string unit = "")
        {
            return new Signal
            {
                Name = name,
                StartBit = startBit,
                Length = length,
                ByteOrder = byteOrder,
                Factor = factor,
                Offset = offset,
                Minimum = min,
                Maximum = max,
                Unit = unit,
                Receiver = new[] { "ECU" },
            };
        }
    }
}
