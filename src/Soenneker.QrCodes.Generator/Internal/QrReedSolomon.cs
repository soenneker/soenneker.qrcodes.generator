using System;

namespace Soenneker.QrCodes.Generator.Internal;

internal static class QrReedSolomon
{
    private static readonly byte[] Exp = new byte[512];
    private static readonly byte[] Log = new byte[256];

    static QrReedSolomon()
    {
        int value = 1;
        for (int i = 0; i < 255; i++)
        {
            Exp[i] = (byte)value;
            Log[value] = (byte)i;
            value <<= 1;
            if (value >= 256) value ^= 0x11D;
        }
        for (int i = 255; i < Exp.Length; i++) Exp[i] = Exp[i - 255];
    }

    internal static void CreatePolynomial(Span<byte> polynomial)
    {
        polynomial.Clear();
        polynomial[0] = 1;
        for (int i = 0; i < polynomial.Length - 1; i++)
        {
            // Walk backwards so the preceding coefficient still belongs to the old polynomial.
            for (int j = i; j >= 0; j--)
            {
                if (polynomial[j] != 0)
                    polynomial[j + 1] ^= Exp[Log[polynomial[j]] + i];
            }
        }
    }

    internal static void Calculate(ReadOnlySpan<byte> data, ReadOnlySpan<byte> polynomial, Span<byte> correction)
    {
        // A QR block contains at most 255 codewords, including its correction bytes.
        Span<byte> dividend = stackalloc byte[data.Length + correction.Length];
        data.CopyTo(dividend);
        dividend[data.Length..].Clear();
        for (int i = 0; i < data.Length; i++)
        {
            if (dividend[i] == 0) continue;
            int factor = Log[dividend[i]];
            for (int j = 1; j < polynomial.Length; j++)
            {
                byte coefficient = polynomial[j];
                if (coefficient != 0)
                    dividend[i + j] ^= Exp[Log[coefficient] + factor];
            }
        }
        dividend[data.Length..].CopyTo(correction);
    }
}
