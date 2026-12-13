using System;
using System.Buffers.Binary;
using System.Globalization;
using System.IO;
using System.IO.Compression;

namespace Soenneker.QrCodes.Generator.Internal;

internal static class QrImageWriter
{
    internal static byte[] Png(bool[,] modules, QrCodeOptions options)
    {
        int border = options.DrawQuietZones ? 4 : 0;
        int size = modules.GetLength(0);
        int width = (size + border * 2) * options.PixelsPerModule;
        Span<byte> header = stackalloc byte[13];
        header.Clear();
        BinaryPrimitives.WriteInt32BigEndian(header, width);
        BinaryPrimitives.WriteInt32BigEndian(header[4..], width);
        header[8] = 1; // 1-bit grayscale, no palette or native graphics dependencies.
        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
        {
            Span<byte> row = stackalloc byte[1 + (width + 7) / 8];
            for (int moduleY = -border; moduleY < size + border; moduleY++)
            {
                row.Fill(255);
                row[0] = 0; // PNG filter None.
                if (moduleY >= 0 && moduleY < size)
                    for (int moduleX = 0; moduleX < size; moduleX++)
                    {
                        if (!modules[moduleY, moduleX]) continue;
                        int start = (moduleX + border) * options.PixelsPerModule;
                        int end = start + options.PixelsPerModule;
                        for (int x = start; x < end; x++)
                            row[1 + x / 8] &= (byte)~(1 << (7 - x % 8));
                    }
                for (int repeat = 0; repeat < options.PixelsPerModule; repeat++)
                    zlib.Write(row);
            }
        }
        // PNG signature, three 12-byte chunk frames, the header and compressed rows.
        int length = checked((int)compressed.Length);
        byte[] result = GC.AllocateUninitializedArray<byte>(8 + 3 * 12 + header.Length + length);
        ReadOnlySpan<byte> signature = [137, 80, 78, 71, 13, 10, 26, 10];
        signature.CopyTo(result);
        Span<byte> output = result.AsSpan(signature.Length);
        output = WriteChunk(output, "IHDR"u8, header);
        output = WriteChunk(output, "IDAT"u8, compressed.GetBuffer().AsSpan(0, length));
        WriteChunk(output, "IEND"u8, ReadOnlySpan<byte>.Empty);
        return result;
    }

    private static Span<byte> WriteChunk(Span<byte> destination, scoped ReadOnlySpan<byte> type, scoped ReadOnlySpan<byte> bytes)
    {
        BinaryPrimitives.WriteInt32BigEndian(destination, bytes.Length);
        type.CopyTo(destination[4..]);
        bytes.CopyTo(destination[8..]);
        uint crc = uint.MaxValue;
        foreach (byte b in type) crc = UpdateCrc(crc, b);
        foreach (byte b in bytes) crc = UpdateCrc(crc, b);
        BinaryPrimitives.WriteUInt32BigEndian(destination[(8 + bytes.Length)..], ~crc);
        return destination[(12 + bytes.Length)..];
    }

    private static readonly uint[] CrcTable = CreateCrcTable();

    private static uint[] CreateCrcTable()
    {
        var table = new uint[256];
        for (uint i = 0; i < table.Length; i++)
        {
            uint crc = i;
            for (int bit = 0; bit < 8; bit++)
                crc = (crc >> 1) ^ ((crc & 1) == 0 ? 0 : 0xEDB88320u);
            table[i] = crc;
        }
        return table;
    }

    private static uint UpdateCrc(uint crc, byte value) => (crc >> 8) ^ CrcTable[(crc ^ value) & 255];

    internal static string Svg(bool[,] modules, QrCodeOptions options)
    {
        int border = options.DrawQuietZones ? 4 : 0;
        int size = modules.GetLength(0);
        int extent = size + 2 * border;
        int pixels = extent * options.PixelsPerModule;
        string header = string.Create(CultureInfo.InvariantCulture, $"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{pixels}\" height=\"{pixels}\" viewBox=\"0 0 {extent} {extent}\" shape-rendering=\"crispEdges\"><rect width=\"100%\" height=\"100%\" fill=\"#fff\"/><path fill=\"#000\" d=\"");
        const string suffix = "\"/></svg>";
        int characters = header.Length + suffix.Length;
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                if (!modules[y, x]) continue;
                int start = x;
                while (x + 1 < size && modules[y, x + 1]) x++;
                characters += 8 + Digits(start + border) + Digits(y + border) + 2 * Digits(x - start + 1);
            }

        return string.Create(characters, (modules, size, border, header), static (destination, state) =>
        {
            state.header.CopyTo(destination);
            destination = destination[state.header.Length..];
            for (int y = 0; y < state.size; y++)
                for (int x = 0; x < state.size; x++)
                {
                    if (!state.modules[y, x]) continue;
                    int start = x;
                    while (x + 1 < state.size && state.modules[y, x + 1]) x++;
                    int length = x - start + 1;
                    if (!destination.TryWrite(CultureInfo.InvariantCulture, $"M{start + state.border} {y + state.border}h{length}v1h-{length}z", out int written))
                        throw new InvalidOperationException("Unexpected SVG path length.");
                    destination = destination[written..];
                }
            suffix.CopyTo(destination);
        });

        static int Digits(int value) => value < 10 ? 1 : value < 100 ? 2 : 3;
    }
}
