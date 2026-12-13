using System;

namespace Soenneker.QrCodes.Generator.Internal;

internal readonly ref struct QrMatrix
{
    internal bool[,] Modules { get; }
    private readonly Span<byte> _masks;
    private static readonly byte[] MaskRows = CreateMaskRows();
    private readonly int _size;
    private readonly int _version;
    private readonly QrCodeErrorCorrection _correction;

    internal QrMatrix(int version, QrCodeErrorCorrection correction, ReadOnlySpan<byte> codewords, Span<byte> masks)
    {
        _version = version;
        _correction = correction;
        _size = 17 + 4 * version;
        Modules = new bool[_size, _size];
        _masks = masks;
        _masks.Fill(1);
        DrawPatterns();
        PlaceData(codewords);
        int bestMask = 0;
        int previous = 8; // No mask yet. Shifting a byte by eight yields zero.
        int bestScore = int.MaxValue;
        for (int mask = 0; mask < 8; mask++)
        {
            ChangeMask(previous, mask);
            DrawFormat(mask);
            int score = Score();
            if (score < bestScore)
            {
                bestScore = score;
                bestMask = mask;
            }
            previous = mask;
        }
        if (bestMask != previous) ChangeMask(previous, bestMask);
        DrawFormat(bestMask);
    }

    private void Set(int x, int y, bool dark)
    {
        Modules[y, x] = dark;
        _masks[y * _size + x] = 0;
    }

    private void DrawPatterns()
    {
        for (int i = 0; i < _size; i++)
        {
            Set(6, i, i % 2 == 0);
            Set(i, 6, i % 2 == 0);
        }
        Finder(3, 3);
        Finder(_size - 4, 3);
        Finder(3, _size - 4);
        if (_version > 1)
        {
            int count = _version / 7 + 2;
            int step = _version == 32 ? 26 : ((_version * 4 + count * 2 + 1) / (count * 2 - 2)) * 2;
            Span<int> centers = stackalloc int[count];
            centers[0] = 6;
            for (int i = count - 1, coordinate = _size - 7; i > 0; i--, coordinate -= step)
                centers[i] = coordinate;
            for (int row = 0; row < count; row++)
                for (int col = 0; col < count; col++)
                {
                    if ((row == 0 && col == 0) || (row == 0 && col == count - 1) || (row == count - 1 && col == 0))
                        continue;
                    for (int dy = -2; dy <= 2; dy++)
                        for (int dx = -2; dx <= 2; dx++)
                            Set(centers[col] + dx, centers[row] + dy, Math.Max(Math.Abs(dx), Math.Abs(dy)) != 1);
                }
        }
        DrawFormat(0);
        if (_version >= 7)
        {
            int bits = Bch(_version, 12, 0x1F25);
            for (int bit = 0; bit < 18; bit++)
            {
                bool dark = ((bits >> bit) & 1) != 0;
                Set(_size - 11 + bit % 3, bit / 3, dark);
                Set(bit / 3, _size - 11 + bit % 3, dark);
            }
        }
    }

    private void Finder(int cx, int cy)
    {
        for (int dy = -4; dy <= 4; dy++)
            for (int dx = -4; dx <= 4; dx++)
            {
                int x = cx + dx, y = cy + dy;
                if (x < 0 || y < 0 || x >= _size || y >= _size)
                    continue;
                int distance = Math.Max(Math.Abs(dx), Math.Abs(dy));
                Set(x, y, distance is not (2 or 4));
            }
    }

    private static int Bch(int value, int degree, int polynomial)
    {
        int remainder = value << degree;
        for (int bit = 30; bit >= degree; bit--)
            if ((remainder & (1 << bit)) != 0)
                remainder ^= polynomial << (bit - degree);
        return (value << degree) | remainder;
    }

    private void DrawFormat(int mask)
    {
        int level = _correction switch
        {
            QrCodeErrorCorrection.Low => 1,
            QrCodeErrorCorrection.Medium => 0,
            QrCodeErrorCorrection.Quartile => 3,
            _ => 2
        };
        int bits = Bch((level << 3) | mask, 10, 0x537) ^ 0x5412;
        bool Bit(int i) => ((bits >> i) & 1) != 0;
        for (int i = 0; i < 6; i++) Set(8, i, Bit(i));
        Set(8, 7, Bit(6));
        Set(8, 8, Bit(7));
        Set(7, 8, Bit(8));
        for (int i = 9; i < 15; i++) Set(14 - i, 8, Bit(i));
        for (int i = 0; i < 8; i++) Set(_size - 1 - i, 8, Bit(i));
        for (int i = 8; i < 15; i++) Set(8, _size - 15 + i, Bit(i));
        Set(8, _size - 8, true);
    }

    private void PlaceData(ReadOnlySpan<byte> codewords)
    {
        int bit = 0;
        bool upward = true;
        for (int right = _size - 1; right > 0; right -= 2)
        {
            if (right == 6) right--;
            for (int row = 0; row < _size; row++)
            {
                int y = upward ? _size - 1 - row : row;
                for (int x = right; x >= right - 1; x--)
                {
                    int index = y * _size + x;
                    if (_masks[index] == 0) continue;
                    _masks[index] = MaskRows[(y % 12) * 177 + x];
                    if (bit < codewords.Length * 8)
                        Modules[y, x] = ((codewords[bit / 8] >> (7 - bit % 8)) & 1) != 0;
                    bit++;
                }
            }
            upward = !upward;
        }
        if (bit < codewords.Length * 8 || bit - codewords.Length * 8 > 7)
            throw new InvalidOperationException("QR layout does not match codeword capacity.");
    }

    // All eight mask predicates repeat every twelve rows. Pack their results into
    // one byte per cell so changing masks takes one traversal without divisions.
    private static byte[] CreateMaskRows()
    {
        var rows = new byte[12 * 177];
        for (int y = 0; y < 12; y++)
            for (int x = 0; x < 177; x++)
            {
                int product = x * y;
                int sum = x + y;
                rows[y * 177 + x] = (byte)(
                    (sum % 2 == 0 ? 1 : 0) |
                    (y % 2 == 0 ? 2 : 0) |
                    (x % 3 == 0 ? 4 : 0) |
                    (sum % 3 == 0 ? 8 : 0) |
                    ((y / 2 + x / 3) % 2 == 0 ? 16 : 0) |
                    (product % 2 + product % 3 == 0 ? 32 : 0) |
                    ((product % 2 + product % 3) % 2 == 0 ? 64 : 0) |
                    ((sum % 2 + product % 3) % 2 == 0 ? 128 : 0));
            }
        return rows;
    }

    private void ChangeMask(int previous, int next)
    {
        int index = 0;
        for (int y = 0; y < _size; y++)
            for (int x = 0; x < _size; x++)
            {
                int flags = _masks[index++];
                Modules[y, x] ^= (((flags >> previous) ^ (flags >> next)) & 1) != 0;
            }
    }

    private int Score()
    {
        int score = 0, darkCount = 0;
        for (int y = 0; y < _size; y++)
            for (int x = 0; x < _size; x++)
            {
                bool dark = Modules[y, x];
                if (dark) darkCount++;
                if (y > 0 && x > 0 && dark == Modules[y - 1, x] && dark == Modules[y, x - 1] && dark == Modules[y - 1, x - 1])
                    score += 3;
            }
        // Alternating white and black runs, with an exterior white run on each side.
        Span<int> runs = stackalloc int[_size + 2];
        for (int axis = 0; axis < 2; axis++)
            for (int line = 0; line < _size; line++)
            {
                bool dark = false;
                int last = 0;
                runs[0] = 0;
                for (int i = 0; i < _size; i++)
                {
                    bool current = axis == 0 ? Modules[line, i] : Modules[i, line];
                    if (current != dark)
                    {
                        dark = current;
                        runs[++last] = 0;
                    }
                    int length = ++runs[last];
                    if (length == 5) score += 3;
                    else if (length > 5) score++;
                }

                if (dark) runs[++last] = 0;
                runs[0] += _size;
                runs[last] += _size;
                for (int start = 1; start + 5 <= last; start += 2)
                {
                    int unit = runs[start];
                    if (runs[start + 1] != unit || runs[start + 2] != 3 * unit ||
                        runs[start + 3] != unit || runs[start + 4] != unit) continue;
                    int before = runs[start - 1], after = runs[start + 5];
                    if (before >= 4 * unit && after >= unit) score += 40;
                    if (after >= 4 * unit && before >= unit) score += 40;
                }
            }
        score += Math.Abs(darkCount * 20 - _size * _size * 10) / (_size * _size) * 10;
        return score;
    }
}
