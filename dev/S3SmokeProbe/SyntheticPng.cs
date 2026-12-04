using System.Buffers.Binary;
using System.IO.Compression;

internal static class SyntheticPng
{
    // A real RGB PNG: deterministic synthetic noise, valid PNG chunks and zlib payload.
    // No padding/trailing bytes are used to inflate a tiny image.
    public static byte[] CreateNoise(int width, int height)
    {
        using var output = new MemoryStream();
        output.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(0, 4), width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4, 4), height);
        header[8] = 8; // Eight bits per channel.
        header[9] = 2; // Truecolor RGB; no alpha/interlace.
        WriteChunk(output, "IHDR", header);
        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.Fastest, leaveOpen: true))
        {
            var random = new Random(1947);
            var row = new byte[width * 3 + 1];
            for (var y = 0; y < height; y++)
            {
                random.NextBytes(row.AsSpan(1));
                row[0] = 0; // No per-row filter.
                zlib.Write(row);
            }
        }
        WriteChunk(output, "IDAT", compressed.ToArray());
        WriteChunk(output, "IEND", []);
        return output.ToArray();
    }
    private static void WriteChunk(Stream output, string type, byte[] data)
    {
        Span<byte> length = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(length, data.Length);
        output.Write(length);
        var typeBytes = System.Text.Encoding.ASCII.GetBytes(type);
        output.Write(typeBytes);
        output.Write(data);
        var crc = 0xffffffffu;
        foreach (var value in typeBytes.Concat(data))
        {
            crc ^= value;
            for (var bit = 0; bit < 8; bit++) crc = (crc >> 1) ^ ((crc & 1) != 0 ? 0xedb88320u : 0u);
        }
        BinaryPrimitives.WriteUInt32BigEndian(length, crc ^ 0xffffffffu);
        output.Write(length);
    }
}
