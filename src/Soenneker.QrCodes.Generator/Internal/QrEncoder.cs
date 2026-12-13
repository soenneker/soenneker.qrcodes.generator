using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Text;

namespace Soenneker.QrCodes.Generator.Internal;

internal static class QrEncoder
{
    private static readonly UTF8Encoding Utf8 = new(false, true);

    internal static bool[,] Encode(string text, QrCodeOptions options)
    {
        ArgumentException.ThrowIfNullOrEmpty(text);
        if (options.PixelsPerModule is < 1 or > 64)
            throw new ArgumentOutOfRangeException(nameof(options.PixelsPerModule));
        if (!Enum.IsDefined(options.ErrorCorrection))
            throw new ArgumentOutOfRangeException(nameof(options.ErrorCorrection));
        if (options.Version is < 0 or > 40)
            throw new ArgumentOutOfRangeException(nameof(options.Version));

        // Count before allocating so oversized inputs do not allocate a second large buffer.
        int byteCount = Utf8.GetByteCount(text);
        int version = options.Version == 0 ? 1 : options.Version;
        int[] block;
        while (true)
        {
            block = QrBlockTable.Rows[(version - 1) * 4 + (int)options.ErrorCorrection];
            int countBits = version < 10 ? 8 : 16;
            if (byteCount < (1 << countBits) && 16L + countBits + byteCount * 8L <= block[0] * 8)
                break;
            if (options.Version != 0 || version == 40)
                throw new ArgumentException("Text exceeds QR capacity for the selected version and error correction level.", nameof(text));
            version++;
        }

        // The version table bounds the data and interleaved codewords to 2956 and 3706 bytes.
        int wordCount = block[0] + (block[2] + block[4]) * block[1];
        int size = 17 + 4 * version;
        int cells = size * size;
        int required = cells + block[0] + wordCount;
        byte[]? rented = null;
        Span<byte> scratch = required <= 1024 ? stackalloc byte[required] : (rented = ArrayPool<byte>.Shared.Rent(required));
        try
        {
            Span<byte> data = scratch.Slice(cells, block[0]);
            Span<byte> codewords = scratch.Slice(cells + block[0], wordCount);
            WriteData(text, version, byteCount, data);
            Interleave(data, block, codewords);
            return new QrMatrix(version, options.ErrorCorrection, codewords, scratch[..cells]).Modules;
        }
        finally
        {
            if (rented != null) ArrayPool<byte>.Shared.Return(rented, clearArray: true);
        }
    }

    private static void WriteData(string text, int version, int byteCount, Span<byte> data)
    {
        // The ECI mode (0111), UTF-8 assignment (00011010), and byte mode (0100) occupy two bytes.
        data[0] = 0x71;
        data[1] = 0xA4;
        int payloadStart;
        if (version < 10)
        {
            data[2] = (byte)byteCount;
            payloadStart = 3;
        }
        else
        {
            BinaryPrimitives.WriteUInt16BigEndian(data[2..], (ushort)byteCount);
            payloadStart = 4;
        }
        Utf8.GetBytes(text, data[payloadStart..]);
        // A zero byte supplies the terminator and alignment bits when space remains.
        if (payloadStart + byteCount < data.Length) data[payloadStart + byteCount] = 0;
        byte pad = 0xEC;
        for (int i = payloadStart + byteCount + 1; i < data.Length; i++)
        {
            data[i] = pad;
            pad ^= 0xFD;
        }
    }

    private static void Interleave(ReadOnlySpan<byte> data, int[] layout, Span<byte> result)
    {
        int count = layout[2] + layout[4];
        Span<byte> polynomial = stackalloc byte[layout[1] + 1];
        Span<byte> correction = stackalloc byte[layout[1]];
        QrReedSolomon.CreatePolynomial(polynomial);
        int offset = 0;
        for (int i = 0; i < count; i++)
        {
            int length = i < layout[2] ? layout[3] : layout[5];
            ReadOnlySpan<byte> block = data.Slice(offset, length);
            // Every block has the short columns. Only long blocks have one extra byte.
            for (int column = 0; column < layout[3]; column++)
                result[column * count + i] = block[column];
            if (length > layout[3])
                result[layout[3] * count + i - layout[2]] = block[^1];

            QrReedSolomon.Calculate(block, polynomial, correction);
            for (int column = 0; column < correction.Length; column++)
                result[data.Length + column * count + i] = correction[column];
            offset += length;
        }
    }
}
