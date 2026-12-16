using System.Buffers.Binary;
using System.IO.Compression;
using DbcWorkbench.Core.Decode;

namespace DbcWorkbench.Core.Replay;

/// <summary>
/// 纯离线解析 Vector 二进制 .blf CAN/CAN FD 日志文件（支持 LOG_CONTAINER zlib 压缩块）。
/// </summary>
public static class BlfLogParser
{
    private const uint SignatureLogg = 0x47474F4C; // "LOGG"
    private const uint SignatureLobj = 0x4A424F4C; // "LOBJ"

    private const uint ObjCanMessage = 1;
    private const uint ObjLogContainer = 10;
    private const uint ObjCanMessage2 = 86;
    private const uint ObjCanFdMessage = 100;
    private const uint ObjCanFdMessage64 = 101;

    private const ushort CompressionNone = 0;
    private const ushort CompressionZlib = 2;

    public static bool LooksLikeBlf(ReadOnlySpan<byte> data) =>
        data.Length >= 8 && BinaryPrimitives.ReadUInt32LittleEndian(data) == SignatureLogg;

    public static CanLogParseResult ParseFile(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            throw new ArgumentException("日志文件路径不能为空", nameof(path));
        if (!File.Exists(path))
            throw new FileNotFoundException($"找不到日志文件：{path}", path);

        byte[] bytes = File.ReadAllBytes(path);
        return ParseBytes(bytes);
    }

    public static CanLogParseResult ParseStream(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        return ParseBytes(ms.ToArray());
    }

    public static CanLogParseResult ParseBytes(ReadOnlySpan<byte> data)
    {
        if (data.Length < 12 || BinaryPrimitives.ReadUInt32LittleEndian(data) != SignatureLogg)
            throw new InvalidDataException("无效的 Vector BLF 文件：缺少 LOGG 文件头签名。");

        uint fileHeaderSize = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(4, 4));
        if (fileHeaderSize < 8 || fileHeaderSize > (uint)data.Length)
            throw new InvalidDataException($"无效的 BLF 文件头大小：{fileHeaderSize}");

        var frames = new List<CanLogFrame>();
        int skipped = 0;

        using var containerBuffer = new MemoryStream();
        int offset = (int)fileHeaderSize;

        while (offset + 16 <= data.Length)
        {
            uint sig = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(offset, 4));
            if (sig != SignatureLobj)
            {
                offset += 4;
                continue;
            }

            ushort headerSize = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(offset + 4, 2));
            ushort headerVersion = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(offset + 6, 2));
            uint objectSize = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(offset + 8, 4));
            uint objectType = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(offset + 12, 4));

            if (objectSize < 16 || offset + objectSize > data.Length)
                break;

            ReadOnlySpan<byte> objSpan = data.Slice(offset, (int)objectSize);
            if (objectType == ObjLogContainer)
            {
                AppendLogContainer(objSpan, headerSize, containerBuffer);
            }
            else
            {
                if (TryParseObject(objSpan, headerSize, headerVersion, objectType, frames.Count + 1, out CanLogFrame? frame))
                    frames.Add(frame!);
                else
                    skipped++;
            }

            int alignedSize = (int)((objectSize + 3u) & ~3u);
            offset += Math.Max(16, alignedSize);
        }

        if (containerBuffer.Length > 0)
        {
            ReadOnlySpan<byte> inner = containerBuffer.GetBuffer().AsSpan(0, (int)containerBuffer.Length);
            ParseUnpackedStream(inner, frames, ref skipped);
        }

        return CanLogParser.BuildResultFromFrames("BLF", frames, skipped);
    }

    private static void ParseUnpackedStream(ReadOnlySpan<byte> data, List<CanLogFrame> frames, ref int skipped)
    {
        int offset = 0;
        while (offset + 16 <= data.Length)
        {
            uint sig = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(offset, 4));
            if (sig != SignatureLobj)
            {
                offset += 4;
                continue;
            }

            ushort headerSize = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(offset + 4, 2));
            ushort headerVersion = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(offset + 6, 2));
            uint objectSize = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(offset + 8, 4));
            uint objectType = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(offset + 12, 4));

            if (objectSize < 16 || offset + objectSize > data.Length)
                break;

            ReadOnlySpan<byte> objSpan = data.Slice(offset, (int)objectSize);
            if (TryParseObject(objSpan, headerSize, headerVersion, objectType, frames.Count + 1, out CanLogFrame? frame))
                frames.Add(frame!);
            else
                skipped++;

            int alignedSize = (int)((objectSize + 3u) & ~3u);
            offset += Math.Max(16, alignedSize);
        }
    }

    private static void AppendLogContainer(ReadOnlySpan<byte> objSpan, ushort headerSize, MemoryStream target)
    {
        // LOG_CONTAINER header is 16 bytes (base header), followed by 16-byte container header:
        // +0: compressionMethod (u16), +8: uncompressedSize (u32), +16: payload
        int containerHeaderOffset = Math.Min((int)headerSize, 16);
        if (objSpan.Length < containerHeaderOffset + 16)
            return;

        ushort method = BinaryPrimitives.ReadUInt16LittleEndian(objSpan.Slice(containerHeaderOffset, 2));
        ReadOnlySpan<byte> payload = objSpan.Slice(containerHeaderOffset + 16);

        if (method == CompressionNone)
        {
            target.Write(payload);
        }
        else if (method == CompressionZlib)
        {
            using var compressedStream = new MemoryStream(payload.ToArray());
            using var zlib = new ZLibStream(compressedStream, CompressionMode.Decompress);
            zlib.CopyTo(target);
        }
    }

    private static bool TryParseObject(
        ReadOnlySpan<byte> objSpan,
        ushort headerSize,
        ushort headerVersion,
        uint objectType,
        int index,
        out CanLogFrame? frame)
    {
        frame = null;
        if (headerSize < 32 || headerSize > objSpan.Length)
            return false;

        uint flags = BinaryPrimitives.ReadUInt32LittleEndian(objSpan.Slice(16, 4));
        ulong rawTs = headerVersion >= 2 && headerSize >= 40
            ? BinaryPrimitives.ReadUInt64LittleEndian(objSpan.Slice(24, 8))
            : BinaryPrimitives.ReadUInt64LittleEndian(objSpan.Slice(24, 8));

        double timestampSec = (flags & 0x01) != 0 ? rawTs * 1e-5 : rawTs * 1e-9;
        ReadOnlySpan<byte> body = objSpan.Slice(headerSize);

        return objectType switch
        {
            ObjCanMessage or ObjCanMessage2 => TryParseCanMessage(body, timestampSec, index, out frame),
            ObjCanFdMessage => TryParseCanFdMessage(body, timestampSec, index, out frame),
            ObjCanFdMessage64 => TryParseCanFdMessage64(body, timestampSec, index, out frame),
            _ => false,
        };
    }

    private static bool TryParseCanMessage(ReadOnlySpan<byte> body, double timestampSec, int index, out CanLogFrame? frame)
    {
        frame = null;
        if (body.Length < 16)
            return false;

        ushort channel = BinaryPrimitives.ReadUInt16LittleEndian(body.Slice(0, 2));
        byte msgFlags = body[2];
        byte dlc = body[3];
        uint rawId = BinaryPrimitives.ReadUInt32LittleEndian(body.Slice(4, 4));

        bool isExtended = (rawId & 0x80000000u) != 0;
        uint canId = rawId & 0x1FFFFFFFu;
        int len = Math.Min((int)dlc, Math.Min(8, body.Length - 8));
        byte[] data = body.Slice(8, len).ToArray();
        bool isTx = (msgFlags & 0x01) != 0;

        frame = new CanLogFrame(
            timestampSec,
            channel,
            canId,
            isExtended,
            isTx,
            data,
            index);
        return true;
    }

    private static bool TryParseCanFdMessage(ReadOnlySpan<byte> body, double timestampSec, int index, out CanLogFrame? frame)
    {
        frame = null;
        if (body.Length < 20)
            return false;

        ushort channel = BinaryPrimitives.ReadUInt16LittleEndian(body.Slice(0, 2));
        byte msgFlags = body[2];
        byte dlc = body[3];
        uint rawId = BinaryPrimitives.ReadUInt32LittleEndian(body.Slice(4, 4));
        byte fdFlags = body[13];
        byte validDataBytes = body[14];

        bool isExtended = (rawId & 0x80000000u) != 0;
        uint canId = rawId & 0x1FFFFFFFu;
        int len = Math.Min((int)validDataBytes, Math.Min(64, body.Length - 20));
        byte[] data = body.Slice(20, len).ToArray();
        bool isTx = (msgFlags & 0x01) != 0;

        frame = new CanLogFrame(
            timestampSec,
            channel,
            canId,
            isExtended,
            isTx,
            data,
            index);
        return true;
    }

    private static bool TryParseCanFdMessage64(ReadOnlySpan<byte> body, double timestampSec, int index, out CanLogFrame? frame)
    {
        frame = null;
        if (body.Length < 40)
            return false;

        byte channel = body[0];
        byte dlc = body[1];
        byte validDataBytes = body[2];
        uint rawId = BinaryPrimitives.ReadUInt32LittleEndian(body.Slice(4, 4));
        uint flags = BinaryPrimitives.ReadUInt32LittleEndian(body.Slice(12, 4));
        byte dir = body[34];

        bool isExtended = (rawId & 0x80000000u) != 0;
        uint canId = rawId & 0x1FFFFFFFu;
        int len = Math.Min((int)validDataBytes, Math.Min(64, body.Length - 40));
        byte[] data = body.Slice(40, len).ToArray();
        bool isTx = dir == 1 || (flags & (1u << 6)) != 0;

        frame = new CanLogFrame(
            timestampSec,
            channel,
            canId,
            isExtended,
            isTx,
            data,
            index);
        return true;
    }
}
