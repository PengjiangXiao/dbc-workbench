using DbcWorkbench.Core.Editing;
using DbcWorkbench.Core.Maintenance;
using EasyDbc.Generators;
using EasyDbc.Models;

namespace DbcWorkbench.Core.Tests;

public sealed class AdvancedDbcEditingTests
{
    [Test]
    public void SignalGroupAndAdditionalTransmitters_CrudAndRoundTrip_PreserveSemantics()
    {
        Dbc dbc = DbcDocumentEditor.CreateNew("VCU");
        dbc = DbcDocumentEditor.AddNode(dbc, "MCU");
        dbc = DbcDocumentEditor.AddNode(dbc, "BMS");
        dbc = DbcDocumentEditor.AddMessage(dbc, new DbcMessageDefinition
        {
            Id = 0x120,
            Name = "PowertrainCmd",
            Dlc = 8,
            Transmitter = "VCU",
            AdditionalTransmitters = new[] { "MCU", "VCU" },
        });
        dbc = DbcDocumentEditor.AddSignal(dbc, 0x120, false, new DbcSignalDefinition { Name = "SigA", StartBit = 0, Length = 8 });
        dbc = DbcDocumentEditor.AddSignal(dbc, 0x120, false, new DbcSignalDefinition { Name = "SigB", StartBit = 8, Length = 8 });
        dbc = DbcDocumentEditor.AddSignalGroup(dbc, 0x120, false, new DbcSignalGroupDefinition("GrpSafety", 1, new[] { "SigA", "SigB" }));

        // Rename signal cascades into SignalGroup
        dbc = DbcDocumentEditor.UpdateSignal(dbc, 0x120, false, "SigA", new DbcSignalDefinition { Name = "SigA_New", StartBit = 0, Length = 8 });
        // Rename node cascades into AdditionalTransmitters
        dbc = DbcDocumentEditor.UpdateNode(dbc, "MCU", "MCU_Main");

        using var writer = new StringWriter();
        DbcGenerator.WriteToWriter(dbc, writer);
        string text = writer.ToString();
        Dbc reparsed = StrictDbcParser.ParseText(text, "memory.dbc");

        Message msg = reparsed.Messages.Single();
        Assert.Multiple(() =>
        {
            Assert.That(text, Does.Contain("BO_TX_BU_ 288 : MCU_Main;"));
            Assert.That(text, Does.Contain("SIG_GROUP_ 288 GrpSafety 1 : SigA_New SigB;"));
            Assert.That(msg.AdditionalTransmitters, Is.EqualTo(new[] { "MCU_Main" }));
            Assert.That(msg.SignalGroups.Single().SignalNames, Is.EqualTo(new[] { "SigA_New", "SigB" }));
        });

        // Node referenced in AdditionalTransmitters cannot be deleted
        Assert.Throws<InvalidOperationException>(() => DbcDocumentEditor.DeleteNode(reparsed, "MCU_Main"));

        // Deleting all signals of a group removes the group cleanly
        Dbc cleaned = DbcDocumentEditor.DeleteSignal(reparsed, 0x120, false, "SigA_New");
        cleaned = DbcDocumentEditor.DeleteSignal(cleaned, 0x120, false, "SigB");
        Assert.That(cleaned.Messages.Single().SignalGroups, Is.Empty);
    }

    [Test]
    public void CustomProperties_GlobalNodeMessageSignal_RoundTripCleanly()
    {
        Dbc dbc = DbcDocumentEditor.CreateNew("VCU");
        dbc = DbcDocumentEditor.AddNode(dbc, "BMS");
        dbc = DbcDocumentEditor.AddMessage(dbc, new DbcMessageDefinition { Id = 0x100, Name = "Msg1", Dlc = 8, Transmitter = "VCU" });
        dbc = DbcDocumentEditor.AddSignal(dbc, 0x100, false, new DbcSignalDefinition { Name = "Sig1", StartBit = 0, Length = 8 });

        dbc = DbcDocumentEditor.AddCustomPropertyDefinition(dbc, DbcPropertyScope.Global,
            new DbcCustomPropertySpec("BusType", CustomPropertyDataType.String, "CAN"));
        dbc = DbcDocumentEditor.AddCustomPropertyDefinition(dbc, DbcPropertyScope.Node,
            new DbcCustomPropertySpec("NmStationAddress", CustomPropertyDataType.Integer, "0", 0, 255));
        dbc = DbcDocumentEditor.AddCustomPropertyDefinition(dbc, DbcPropertyScope.Message,
            new DbcCustomPropertySpec("GenMsgSendType", CustomPropertyDataType.Enum, "Cyclic", EnumValues: new[] { "Cyclic", "Event" }));
        dbc = DbcDocumentEditor.AddCustomPropertyDefinition(dbc, DbcPropertyScope.Signal,
            new DbcCustomPropertySpec("GenSigTimeoutTime", CustomPropertyDataType.Float, "100", 0, 10000));

        dbc = DbcDocumentEditor.SetCustomPropertyValue(dbc, DbcPropertyScope.Node, "NmStationAddress", "12", nodeName: "BMS");
        dbc = DbcDocumentEditor.SetCustomPropertyValue(dbc, DbcPropertyScope.Message, "GenMsgSendType", "Event", messageId: 0x100, isExtended: false);
        dbc = DbcDocumentEditor.SetCustomPropertyValue(dbc, DbcPropertyScope.Signal, "GenSigTimeoutTime", "250", messageId: 0x100, isExtended: false, signalName: "Sig1");

        using var writer = new StringWriter();
        DbcGenerator.WriteToWriter(dbc, writer);
        Dbc reparsed = StrictDbcParser.ParseText(writer.ToString(), "props.dbc");

        var globalItems = DbcPropertyHelper.GetProperties(reparsed, DbcPropertyScope.Global);
        var bmsItems = DbcPropertyHelper.GetProperties(reparsed, DbcPropertyScope.Node, nodeName: "BMS");
        var msgItems = DbcPropertyHelper.GetProperties(reparsed, DbcPropertyScope.Message, messageId: 0x100, isExtended: false);
        var sigItems = DbcPropertyHelper.GetProperties(reparsed, DbcPropertyScope.Signal, messageId: 0x100, isExtended: false, signalName: "Sig1");

        Assert.Multiple(() =>
        {
            Assert.That(globalItems.Single(p => p.Name == "BusType").ValueText, Is.EqualTo("CAN"));
            Assert.That(bmsItems.Single(p => p.Name == "NmStationAddress").ValueText, Is.EqualTo("12"));
            Assert.That(msgItems.Single(p => p.Name == "GenMsgSendType").ValueText, Is.EqualTo("Event"));
            Assert.That(sigItems.Single(p => p.Name == "GenSigTimeoutTime").ValueText, Is.EqualTo("250"));
        });
    }
}
