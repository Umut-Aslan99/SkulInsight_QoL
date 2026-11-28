using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using DamageInsight.Coop.Net;

namespace DamageInsight.Coop;

/// <summary>
/// <see cref="MessageType.CoopRunPart"/>: [format byte: 1 deflated, 0 plain][run id string][length int][the part's
/// JSON as UTF-8 bytes]. Deflated when the runtime can (a runtime without its zlib helper sends it plain; see
/// Tools/ZipWriter). Plain logic, tested.
/// </summary>
public static class CoopRunMessages
{
    public const int MaxIdBytes = 64;
    /// <summary>A part is a whole run record (maps, timeline, damage): 900 KB at most on the line.</summary>
    public const int MaxBytes = 900 * 1024;

    public static void Write(NetWriter w, string runId, string json)
    {
        byte[] plain = Encoding.UTF8.GetBytes(json ?? "");
        byte[] packed = Deflate(plain);
        bool deflated = packed != null && packed.Length < plain.Length;
        byte[] bytes = deflated ? packed : plain;
        w.Reset();
        w.WriteByte(deflated ? (byte)1 : (byte)0);
        w.WriteString(runId ?? "", MaxIdBytes);
        w.WriteInt32(bytes.Length);
        w.WriteBytes(bytes, 0, bytes.Length);
    }

    /// <summary>False when the message is broken or too big.</summary>
    public static bool Read(NetReader r, out string runId, out string json)
    {
        runId = "";
        json = "";
        try
        {
            byte format = r.ReadByte();
            runId = r.ReadString(MaxIdBytes);
            int length = r.ReadInt32();
            if (length < 0 || length > MaxBytes || length > r.Remaining || format > 1)
                return false;
            var segment = r.ReadBytes(length);
            byte[] bytes = new byte[segment.Count];
            Array.Copy(segment.Array, segment.Offset, bytes, 0, segment.Count);
            json = format == 1 ? Encoding.UTF8.GetString(Inflate(bytes)) : Encoding.UTF8.GetString(bytes);
            return runId.Length > 0;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static byte[] Deflate(byte[] plain)
    {
        try
        {
            using var memory = new MemoryStream();
            using (var deflate = new DeflateStream(memory, CompressionMode.Compress, leaveOpen: true))
                deflate.Write(plain, 0, plain.Length);
            return memory.ToArray();
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static byte[] Inflate(byte[] packed)
    {
        using var input = new MemoryStream(packed);
        using var inflate = new DeflateStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();
        var buffer = new byte[16384];
        int n;
        while ((n = inflate.Read(buffer, 0, buffer.Length)) > 0)
        {
            output.Write(buffer, 0, n);
            if (output.Length > MaxBytes * 8L)
                throw new InvalidDataException("too big");
        }
        return output.ToArray();
    }
}
