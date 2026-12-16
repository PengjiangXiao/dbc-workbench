using System.Buffers.Binary;
using System.IO.Compression;
using DbcWorkbench.Core.Replay;

namespace DbcWorkbench.Core.Tests;

public sealed class BlfLogParserTests
{
    [Test]
    public void ParseBlf_UncompressedAndZlibContainers_ParsesClassicExtendedAndCanFd()
    {
        byte[] innerObjects = BuildInnerObjects();
        byte[] blfBytes = WrapInBlfFile(innerObjects, useZlibContainer: true);

        CanLogParseResult result = CanLogParser.ParseBlf(blfBytes);

        Assert.Multiple(() =>
        {
            Assert.That(result.FormatName, Is.EqualTo("BLF"));
            Assert.That(result.Frames, Has.Count.EqualTo(4));

            Assert.That(result.Frames[0].CanId, Is.EqualTo(0x100u));
            Assert.That(result.Frames[0].IsExtended, Is.False);
            Assert.That(result.Frames[0].IsTx, Is.True);
            Assert.That(result.Frames[0].Data, Is.EqualTo(new byte[] { 0x11, 0x22, 0x33, 0x44 }));
            Assert.That(result.Frames[0].TimestampSeconds, Is.EqualTo(0.01).Within(1e-6));

            Assert.That(result.Frames[1].CanId, Is.EqualTo(0x18FEF100u));
            Assert.That(result.Frames[1].IsExtended, Is.True);
            Assert.That(result.Frames[1].IsTx, Is.False);
            Assert.That(result.Frames[1].Data, Has.Length.EqualTo(8));
            Assert.That(result.Frames[1].TimestampSeconds, Is.EqualTo(0.25).Within(1e-6));

            Assert.That(result.Frames[2].CanId, Is.EqualTo(0x220u));
            Assert.That(result.Frames[2].Data, Has.Length.EqualTo(16));
            Assert.That(result.Frames[2].Data[15], Is.EqualTo(0xAA));

            Assert.That(result.Frames[3].CanId, Is.EqualTo(0x330u));
            Assert.That(result.Frames[3].Data, Has.Length.EqualTo(64));
            Assert.That(result.Frames[3].Data[63], Is.EqualTo(0x55));
        });
    }

    private static byte[] BuildInnerObjects()
    {
        using var ms = new MemoryStream();
        // 1. OBJ_CAN_MESSAGE (1), 10ms (10_000_000 ns, flags=2), Tx, ch=1, id=0x100, 4 bytes
        WriteAlignedLobj(ms, objectType: 1, headerVersion: 1, flags: 2, ts: 10_000_000UL, body =>
        {
            WriteU16(body, 1); // channel
            body.WriteByte(0x01); // Tx
            body.WriteByte(4); // dlc
            WriteU32(body, 0x100);
            body.Write(new byte[] { 0x11, 0x22, 0x33, 0x44, 0, 0, 0, 0 });
        });

        // 2. OBJ_CAN_MESSAGE2 (86), 250ms (25_000 * 10us, flags=1), Rx, ext id=0x18FEF100, 8 bytes
        WriteAlignedLobj(ms, objectType: 86, headerVersion: 1, flags: 1, ts: 25_000UL, body =>
        {
            WriteU16(body, 1);
            body.WriteByte(0x00); // Rx
            body.WriteByte(8);
            WriteU32(body, 0x80000000u | 0x18FEF100u);
            body.Write(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 });
        });

        // 3. OBJ_CAN_FD_MESSAGE (100), 500ms, 16 bytes
        WriteAlignedLobj(ms, objectType: 100, headerVersion: 1, flags: 2, ts: 500_000_000UL, body =>
        {
            WriteU16(body, 1); // channel
            body.WriteByte(0x00); // flags
            body.WriteByte(10); // dlc=10
            WriteU32(body, 0x220); // id
            WriteU32(body, 0); // frameLength
            body.WriteByte(0); // arbBitCount
            body.WriteByte(0x03); // canFdFlags (EDL+BRS)
            body.WriteByte(16); // validDataBytes
            body.WriteByte(0); // reserved1
            WriteU32(body, 0); // reserved2
            byte[] data = new byte[64];
            data[15] = 0xAA;
            body.Write(data);
        });

        // 4. OBJ_CAN_FD_MESSAGE_64 (101), 750ms, 64 bytes
        WriteAlignedLobj(ms, objectType: 101, headerVersion: 2, flags: 2, ts: 750_000_000UL, body =>
        {
            body.WriteByte(1); // channel
            body.WriteByte(15); // dlc
            body.WriteByte(64); // validDataBytes
            body.WriteByte(0); // txCount
            WriteU32(body, 0x330); // id
            WriteU32(body, 0); // frameLength
            WriteU32(body, 1u << 12); // flags (EDL)
            WriteU32(body, 0); // btrCfgArb
            WriteU32(body, 0); // btrCfgData
            WriteU32(body, 0); // timeOffsetBrsNs
            WriteU32(body, 0); // timeOffsetCrcDelNs
            WriteU16(body, 0); // bitCount
            body.WriteByte(1); // dir=Tx
            body.WriteByte(0); // extDataOffset
            WriteU32(body, 0); // crc
            byte[] data = new byte[64];
            data[63] = 0x55;
            body.Write(data);
        });

        return ms.ToArray();
    }

    private static byte[] WrapInBlfFile(byte[] innerObjects, bool useZlibContainer)
    {
        using var fileMs = new MemoryStream();
        byte[] header = new byte[144];
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(0, 4), 0x47474F4Cu); // "LOGG"
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(4, 4), 144u);
        fileMs.Write(header);

        byte[] payloadBytes;
        ushort method;
        if (useZlibContainer)
        {
            method = 2;
            using var compMs = new MemoryStream();
            using (var zlib = new ZLibStream(compMs, CompressionLevel.Optimal, leaveOpen: true))
                zlib.Write(innerObjects);
            payloadBytes = compMs.ToArray();
        }
        else
        {
            method = 0;
            payloadBytes = innerObjects;
        }

        uint totalSize = (uint)(16 + 16 + payloadBytes.Length);
        WriteU32(fileMs, 0x4A424F4Cu); // "LOBJ"
        WriteU16(fileMs, 16);
        WriteU16(fileMs, 1);
        WriteU32(fileMs, totalSize);
        WriteU32(fileMs, 10); // OBJ_LOG_CONTAINER
        WriteU16(fileMs, method);
        fileMs.Write(new byte[6]);
        WriteU32(fileMs, (uint)innerObjects.Length);
        WriteU32(fileMs, 0);
        fileMs.Write(payloadBytes);
        while (fileMs.Length % 4 != 0) fileMs.WriteByte(0);

        return fileMs.ToArray();
    }

    private static void WriteAlignedLobj(MemoryStream target, uint objectType, ushort headerVersion, uint flags, ulong ts, Action<MemoryStream> writeBody)
    {
        using var body = new MemoryStream();
        writeBody(body);
        ushort headerSize = headerVersion >= 2 ? (ushort)40 : (ushort)32;
        uint objSize = (uint)(headerSize + body.Length);

        WriteU32(target, 0x4A424F4Cu); // "LOBJ"
        WriteU16(target, headerSize);
        WriteU16(target, headerVersion);
        WriteU32(target, objSize);
        WriteU32(target, objectType);
        WriteU32(target, flags);
        WriteU16(target, 0); // clientIndex
        WriteU16(target, 0); // objectVersion
        WriteU64(target, ts);
        if (headerVersion >= 2)
            WriteU64(target, ts);
        target.Write(body.ToArray());
        while (target.Length % 4 != 0) target.WriteByte(0);
    }

    private static void WriteU16(Stream s, ushort v)
    {
        Span<byte> buf = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16LittleEndian(buf, v);
        s.Write(buf);
    }

    private static void WriteU32(Stream s, uint v)
    {
        Span<byte> buf = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(buf, v);
        s.Write(buf);
    }

    private static void WriteU64(Stream s, ulong v)
    {
        Span<byte> buf = stackalloc byte[8];
        BinaryPrimitives.WriteUInt64LittleEndian(buf, v);
        s.Write(buf);
    }
}
