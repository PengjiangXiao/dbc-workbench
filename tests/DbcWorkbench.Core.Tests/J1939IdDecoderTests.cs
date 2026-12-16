using DbcWorkbench.Core.Editing;

namespace DbcWorkbench.Core.Tests;

public sealed class J1939IdDecoderTests
{
    [Test]
    public void TryDecode_StandardId_ReturnsFalse()
    {
        bool ok = J1939IdDecoder.TryDecode(0x180, isExtended: false, out J1939IdInfo? info);
        Assert.Multiple(() =>
        {
            Assert.That(ok, Is.False);
            Assert.That(info, Is.Null);
        });
    }

    [Test]
    public void TryDecode_Pdu2Broadcast_ExtractsPriorityPgnAndSa()
    {
        // CCVS1: 0x18FEF100 -> Pri=6, PF=0xFE (254 >= 240 => PDU2), PS=0xF1, PGN=0xFEF1 (65265), SA=0x00
        bool ok = J1939IdDecoder.TryDecode(0x18FEF100, isExtended: true, out J1939IdInfo? info);
        Assert.Multiple(() =>
        {
            Assert.That(ok, Is.True);
            Assert.That(info, Is.Not.Null);
            Assert.That(info!.Priority, Is.EqualTo(6));
            Assert.That(info.IsPdu1, Is.False);
            Assert.That(info.Pgn, Is.EqualTo(0xFEF1u));
            Assert.That(info.SourceAddress, Is.EqualTo(0x00));
            Assert.That(info.Summary, Does.Contain("PGN 0xFEF1"));
        });
    }

    [Test]
    public void TryDecode_Pdu1PeerToPeer_MasksDestinationAddressOutOfPgn()
    {
        // TSC1 to SA 0x00 from 0x03: 0x0C000003 -> Pri=3, PF=0x00 (<240 => PDU1), PS(DA)=0x00, PGN=0x0000, SA=0x03
        bool ok = J1939IdDecoder.TryDecode(0x0C000503, isExtended: true, out J1939IdInfo? info);
        Assert.Multiple(() =>
        {
            Assert.That(ok, Is.True);
            Assert.That(info!.Priority, Is.EqualTo(3));
            Assert.That(info.IsPdu1, Is.True);
            Assert.That(info.PduSpecific, Is.EqualTo(0x05));
            Assert.That(info.Pgn, Is.EqualTo(0x0000u));
            Assert.That(info.SourceAddress, Is.EqualTo(0x03));
            Assert.That(info.Summary, Does.Contain("DA 0x05").And.Contain("SA 0x03"));
        });
    }
}
