using System.Text;

namespace MyPartner.Core.Security;

/// <summary>
/// Result of encoding a payload into an ISO/IEC 18004 QR Code matrix.
/// <see cref="Modules"/> is a row-major string of <c>'1'</c> (dark) and <c>'0'</c> (light) of length <c>Size * Size</c>.
/// </summary>
public sealed record QrMatrixResult(int Size, string Modules);

/// <summary>
/// Pure, zero-dependency, offline ISO/IEC 18004 Byte-mode QR Code generator supporting
/// Versions 1–10 with Error Correction Level M (up to 213 UTF-8 bytes).
/// </summary>
public static class LocalQrCodeGenerator
{
    public const int MaxUtf8Bytes = 213;

    // ECC Level M specification table for QR Versions 1..10 (index 0 = unused).
    private readonly record struct VersionSpec(
        int TotalDataCodewords,
        int EcCodewordsPerBlock,
        int Group1Blocks,
        int Group1DataCodewords,
        int Group2Blocks,
        int Group2DataCodewords);

    private static readonly VersionSpec[] SpecsM =
    [
        default,
        new(16, 10, 1, 16, 0, 0),    // v1  (21x21) max 14 bytes
        new(28, 16, 1, 28, 0, 0),    // v2  (25x25) max 26 bytes
        new(44, 26, 1, 44, 0, 0),    // v3  (29x29) max 42 bytes
        new(64, 18, 2, 32, 0, 0),    // v4  (33x33) max 62 bytes
        new(86, 24, 2, 43, 0, 0),    // v5  (37x37) max 84 bytes
        new(108, 16, 4, 27, 0, 0),   // v6  (41x41) max 106 bytes
        new(124, 18, 4, 31, 0, 0),   // v7  (45x45) max 122 bytes
        new(154, 22, 2, 38, 2, 39),  // v8  (49x49) max 152 bytes
        new(182, 22, 3, 36, 2, 37),  // v9  (53x53) max 180 bytes
        new(216, 26, 4, 43, 1, 44),  // v10 (57x57) max 213 bytes
    ];

    private static readonly int[][] AlignmentCoords =
    [
        [],
        [],
        [6, 18],
        [6, 22],
        [6, 26],
        [6, 30],
        [6, 34],
        [6, 22, 38],
        [6, 24, 42],
        [6, 26, 46],
        [6, 28, 50],
    ];

    private static readonly byte[] GfExp = new byte[512];
    private static readonly byte[] GfLog = new byte[256];

    static LocalQrCodeGenerator()
    {
        int x = 1;
        for (int i = 0; i < 255; i++)
        {
            GfExp[i] = (byte)x;
            GfLog[x] = (byte)i;
            x <<= 1;
            if ((x & 0x100) != 0)
            {
                x ^= 0x11D;
            }
        }

        for (int i = 255; i < 512; i++)
        {
            GfExp[i] = GfExp[i - 255];
        }
    }

    /// <summary>
    /// Encodes <paramref name="content"/> as an ISO/IEC 18004 Byte-mode QR matrix (ECC Level M).
    /// </summary>
    public static QrMatrixResult Generate(string content)
    {
        ArgumentException.ThrowIfNullOrEmpty(content);
        byte[] payload = Encoding.UTF8.GetBytes(content);
        if (payload.Length > MaxUtf8Bytes)
        {
            throw new ArgumentException(
                $"QR content length ({payload.Length} UTF-8 bytes) exceeds max capacity ({MaxUtf8Bytes} bytes for v10-M).",
                nameof(content));
        }

        int version = SelectVersion(payload.Length);
        VersionSpec spec = SpecsM[version];
        byte[] dataCodewords = BuildDataCodewords(payload, version, spec.TotalDataCodewords);
        byte[] interleaved = InterleaveWithEcc(dataCodewords, spec);

        int size = 17 + (version * 4);
        bool[,] baseMatrix = new bool[size, size];
        bool[,] isFunction = new bool[size, size];

        PlaceFunctionPatterns(baseMatrix, isFunction, version, size);
        PlaceDataBits(baseMatrix, isFunction, interleaved, size);

        int bestMask = 0;
        int bestPenalty = int.MaxValue;
        bool[,]? bestMatrix = null;

        for (int mask = 0; mask < 8; mask++)
        {
            bool[,] candidate = (bool[,])baseMatrix.Clone();
            ApplyMask(candidate, isFunction, mask, size);
            PlaceFormatInfo(candidate, mask, size);
            if (version >= 7)
            {
                PlaceVersionInfo(candidate, version, size);
            }

            int penalty = ComputePenaltyScore(candidate, size);
            if (penalty < bestPenalty)
            {
                bestPenalty = penalty;
                bestMask = mask;
                bestMatrix = candidate;
            }
        }

        _ = bestMask;
        char[] chars = new char[size * size];
        int idx = 0;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                chars[idx++] = bestMatrix![y, x] ? '1' : '0';
            }
        }

        return new QrMatrixResult(size, new string(chars));
    }

    private static int SelectVersion(int byteLength)
    {
        for (int v = 1; v <= 10; v++)
        {
            int countBits = v <= 9 ? 8 : 16;
            int totalBits = 4 + countBits + (byteLength * 8);
            int capacityBits = SpecsM[v].TotalDataCodewords * 8;
            if (totalBits <= capacityBits)
            {
                return v;
            }
        }

        throw new ArgumentException("Content exceeds QR v10-M capacity.");
    }

    private static byte[] BuildDataCodewords(byte[] payload, int version, int totalDataCodewords)
    {
        int capacityBits = totalDataCodewords * 8;
        List<bool> bits = new(capacityBits);

        // Mode indicator: Byte mode = 0100
        AppendBits(bits, 0b0100, 4);

        // Character count indicator (8 bits for v1..9, 16 bits for v10+)
        int countBits = version <= 9 ? 8 : 16;
        AppendBits(bits, payload.Length, countBits);

        foreach (byte b in payload)
        {
            AppendBits(bits, b, 8);
        }

        // Terminator (up to 4 zero bits)
        int terminator = Math.Min(4, capacityBits - bits.Count);
        AppendBits(bits, 0, terminator);

        // Pad to byte boundary
        int mod8 = bits.Count % 8;
        if (mod8 != 0)
        {
            AppendBits(bits, 0, 8 - mod8);
        }

        byte[] result = new byte[totalDataCodewords];
        int byteCount = bits.Count / 8;
        for (int i = 0; i < byteCount; i++)
        {
            int val = 0;
            for (int b = 0; b < 8; b++)
            {
                val = (val << 1) | (bits[(i * 8) + b] ? 1 : 0);
            }

            result[i] = (byte)val;
        }

        // Alternating pad bytes 0xEC, 0x11
        for (int i = byteCount; i < totalDataCodewords; i++)
        {
            result[i] = ((i - byteCount) % 2 == 0) ? (byte)0xEC : (byte)0x11;
        }

        return result;
    }

    private static void AppendBits(List<bool> bits, int value, int bitCount)
    {
        for (int i = bitCount - 1; i >= 0; i--)
        {
            bits.Add(((value >> i) & 1) != 0);
        }
    }

    private static byte[] InterleaveWithEcc(byte[] data, VersionSpec spec)
    {
        int totalBlocks = spec.Group1Blocks + spec.Group2Blocks;
        byte[][] dataBlocks = new byte[totalBlocks][];
        byte[][] eccBlocks = new byte[totalBlocks][];
        byte[] generator = BuildRsGenerator(spec.EcCodewordsPerBlock);

        int offset = 0;
        for (int i = 0; i < spec.Group1Blocks; i++)
        {
            byte[] block = data.AsSpan(offset, spec.Group1DataCodewords).ToArray();
            offset += spec.Group1DataCodewords;
            dataBlocks[i] = block;
            eccBlocks[i] = ComputeRsRemainder(block, generator, spec.EcCodewordsPerBlock);
        }

        for (int i = 0; i < spec.Group2Blocks; i++)
        {
            int idx = spec.Group1Blocks + i;
            byte[] block = data.AsSpan(offset, spec.Group2DataCodewords).ToArray();
            offset += spec.Group2DataCodewords;
            dataBlocks[idx] = block;
            eccBlocks[idx] = ComputeRsRemainder(block, generator, spec.EcCodewordsPerBlock);
        }

        int maxDataLen = spec.Group2Blocks > 0 ? spec.Group2DataCodewords : spec.Group1DataCodewords;
        byte[] result = new byte[data.Length + (totalBlocks * spec.EcCodewordsPerBlock)];
        int outIdx = 0;

        for (int col = 0; col < maxDataLen; col++)
        {
            for (int b = 0; b < totalBlocks; b++)
            {
                if (col < dataBlocks[b].Length)
                {
                    result[outIdx++] = dataBlocks[b][col];
                }
            }
        }

        for (int col = 0; col < spec.EcCodewordsPerBlock; col++)
        {
            for (int b = 0; b < totalBlocks; b++)
            {
                result[outIdx++] = eccBlocks[b][col];
            }
        }

        return result;
    }

    private static byte[] BuildRsGenerator(int degree)
    {
        byte[] poly = new byte[degree + 1];
        poly[0] = 1;
        for (int i = 0; i < degree; i++)
        {
            byte factor = GfExp[i];
            for (int j = i + 1; j >= 1; j--)
            {
                poly[j] = (byte)(poly[j] ^ GfMul(poly[j - 1], factor));
            }
        }

        return poly;
    }

    private static byte[] ComputeRsRemainder(byte[] data, byte[] generator, int degree)
    {
        byte[] rem = new byte[degree];
        foreach (byte b in data)
        {
            byte factor = (byte)(b ^ rem[0]);
            Array.Copy(rem, 1, rem, 0, degree - 1);
            rem[degree - 1] = 0;
            for (int j = 0; j < degree; j++)
            {
                rem[j] = (byte)(rem[j] ^ GfMul(generator[j + 1], factor));
            }
        }

        return rem;
    }

    private static byte GfMul(byte a, byte b)
    {
        if (a == 0 || b == 0)
        {
            return 0;
        }

        return GfExp[GfLog[a] + GfLog[b]];
    }

    private static void PlaceFunctionPatterns(bool[,] matrix, bool[,] isFunction, int version, int size)
    {
        // Finder patterns + separators (top-left, top-right, bottom-left)
        PlaceFinderPattern(matrix, isFunction, 0, 0, size);
        PlaceFinderPattern(matrix, isFunction, size - 7, 0, size);
        PlaceFinderPattern(matrix, isFunction, 0, size - 7, size);

        // Timing patterns
        for (int i = 8; i < size - 8; i++)
        {
            bool dark = (i % 2) == 0;
            SetFunction(matrix, isFunction, i, 6, dark);
            SetFunction(matrix, isFunction, 6, i, dark);
        }

        // Alignment patterns (v >= 2)
        int[] coords = AlignmentCoords[version];
        foreach (int cy in coords)
        {
            foreach (int cx in coords)
            {
                // Skip the three finder corners.
                if ((cx <= 8 && cy <= 8) ||
                    (cx >= size - 9 && cy <= 8) ||
                    (cx <= 8 && cy >= size - 9))
                {
                    continue;
                }

                for (int dy = -2; dy <= 2; dy++)
                {
                    for (int dx = -2; dx <= 2; dx++)
                    {
                        bool dark = Math.Max(Math.Abs(dx), Math.Abs(dy)) != 1;
                        SetFunction(matrix, isFunction, cx + dx, cy + dy, dark);
                    }
                }
            }
        }

        // Dark module
        SetFunction(matrix, isFunction, 8, (4 * version) + 9, true);

        // Reserve format information cells
        for (int i = 0; i <= 8; i++)
        {
            if (i != 6)
            {
                isFunction[8, i] = true;
                isFunction[i, 8] = true;
            }
        }

        for (int i = 0; i < 8; i++)
        {
            isFunction[8, size - 1 - i] = true;
            isFunction[size - 1 - i, 8] = true;
        }

        // Reserve version information cells (v >= 7)
        if (version >= 7)
        {
            for (int i = 0; i < 6; i++)
            {
                for (int j = 0; j < 3; j++)
                {
                    isFunction[size - 11 + j, i] = true;
                    isFunction[i, size - 11 + j] = true;
                }
            }
        }
    }

    private static void PlaceFinderPattern(bool[,] matrix, bool[,] isFunction, int originX, int originY, int size)
    {
        for (int dy = -1; dy <= 7; dy++)
        {
            for (int dx = -1; dx <= 7; dx++)
            {
                int x = originX + dx;
                int y = originY + dy;
                if (x < 0 || x >= size || y < 0 || y >= size)
                {
                    continue;
                }

                bool inFinder = dx is >= 0 and <= 6 && dy is >= 0 and <= 6;
                bool dark = false;
                if (inFinder)
                {
                    int dist = Math.Max(Math.Abs(dx - 3), Math.Abs(dy - 3));
                    dark = dist != 2;
                }

                SetFunction(matrix, isFunction, x, y, dark);
            }
        }
    }

    private static void SetFunction(bool[,] matrix, bool[,] isFunction, int x, int y, bool dark)
    {
        matrix[y, x] = dark;
        isFunction[y, x] = true;
    }

    private static void PlaceDataBits(bool[,] matrix, bool[,] isFunction, byte[] data, int size)
    {
        int totalBits = data.Length * 8;
        int bitIdx = 0;
        bool movingUp = true;

        for (int right = size - 1; right >= 1; right -= 2)
        {
            if (right == 6)
            {
                right = 5;
            }

            for (int step = 0; step < size; step++)
            {
                int y = movingUp ? (size - 1 - step) : step;
                for (int colOffset = 0; colOffset < 2; colOffset++)
                {
                    int x = right - colOffset;
                    if (isFunction[y, x])
                    {
                        continue;
                    }

                    bool dark = false;
                    if (bitIdx < totalBits)
                    {
                        dark = ((data[bitIdx >> 3] >> (7 - (bitIdx & 7))) & 1) != 0;
                        bitIdx++;
                    }

                    matrix[y, x] = dark;
                }
            }

            movingUp = !movingUp;
        }
    }

    private static void ApplyMask(bool[,] matrix, bool[,] isFunction, int mask, int size)
    {
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                if (isFunction[y, x])
                {
                    continue;
                }

                bool invert = mask switch
                {
                    0 => ((y + x) % 2) == 0,
                    1 => (y % 2) == 0,
                    2 => (x % 3) == 0,
                    3 => ((y + x) % 3) == 0,
                    4 => (((y / 2) + (x / 3)) % 2) == 0,
                    5 => ((y * x) % 2) + ((y * x) % 3) == 0,
                    6 => ((((y * x) % 2) + ((y * x) % 3)) % 2) == 0,
                    7 => ((((y + x) % 2) + ((y * x) % 3)) % 2) == 0,
                    _ => false,
                };

                if (invert)
                {
                    matrix[y, x] = !matrix[y, x];
                }
            }
        }
    }

    private static void PlaceFormatInfo(bool[,] matrix, int mask, int size)
    {
        // ECC Level M indicator = 00
        int data = (0b00 << 3) | (mask & 0x7);
        int rem = data;
        for (int i = 0; i < 10; i++)
        {
            rem = (rem << 1) ^ (((rem >> 9) & 1) * 0x537);
        }

        int bits = ((data << 10) | rem) ^ 0x5412;

        // First copy (around top-left finder, matrix[y, x])
        for (int i = 0; i <= 5; i++)
        {
            matrix[i, 8] = GetBit(bits, i);
        }

        matrix[7, 8] = GetBit(bits, 6);
        matrix[8, 8] = GetBit(bits, 7);
        matrix[8, 7] = GetBit(bits, 8);
        for (int i = 9; i < 15; i++)
        {
            matrix[8, 14 - i] = GetBit(bits, i);
        }

        // Second copy (split between top-right and bottom-left, matrix[y, x])
        for (int i = 0; i < 8; i++)
        {
            matrix[8, size - 1 - i] = GetBit(bits, i);
        }

        for (int i = 8; i < 15; i++)
        {
            matrix[size - 15 + i, 8] = GetBit(bits, i);
        }
    }

    private static void PlaceVersionInfo(bool[,] matrix, int version, int size)
    {
        int rem = version;
        for (int i = 0; i < 12; i++)
        {
            rem = (rem << 1) ^ (((rem >> 11) & 1) * 0x1F25);
        }

        int bits = (version << 12) | rem;
        for (int i = 0; i < 18; i++)
        {
            bool dark = GetBit(bits, i);
            int a = size - 11 + (i % 3);
            int b = i / 3;
            matrix[a, b] = dark;
            matrix[b, a] = dark;
        }
    }

    private static bool GetBit(int value, int bitIndex) => ((value >> bitIndex) & 1) != 0;

    private static int ComputePenaltyScore(bool[,] matrix, int size)
    {
        int score = 0;

        // Rule 1: Runs of 5+ same-color modules in rows and columns
        for (int y = 0; y < size; y++)
        {
            int runLen = 1;
            for (int x = 1; x < size; x++)
            {
                if (matrix[y, x] == matrix[y, x - 1])
                {
                    runLen++;
                    if (runLen == 5)
                    {
                        score += 3;
                    }
                    else if (runLen > 5)
                    {
                        score += 1;
                    }
                }
                else
                {
                    runLen = 1;
                }
            }
        }

        for (int x = 0; x < size; x++)
        {
            int runLen = 1;
            for (int y = 1; y < size; y++)
            {
                if (matrix[y, x] == matrix[y - 1, x])
                {
                    runLen++;
                    if (runLen == 5)
                    {
                        score += 3;
                    }
                    else if (runLen > 5)
                    {
                        score += 1;
                    }
                }
                else
                {
                    runLen = 1;
                }
            }
        }

        // Rule 2: 2x2 blocks of same color
        for (int y = 0; y < size - 1; y++)
        {
            for (int x = 0; x < size - 1; x++)
            {
                bool c = matrix[y, x];
                if (matrix[y, x + 1] == c && matrix[y + 1, x] == c && matrix[y + 1, x + 1] == c)
                {
                    score += 3;
                }
            }
        }

        // Rule 3: Finder-like 1:1:3:1:1 patterns
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x <= size - 11; x++)
            {
                if (MatchesFinderLikeRow(matrix, y, x))
                {
                    score += 40;
                }
            }
        }

        for (int x = 0; x < size; x++)
        {
            for (int y = 0; y <= size - 11; y++)
            {
                if (MatchesFinderLikeCol(matrix, x, y))
                {
                    score += 40;
                }
            }
        }

        // Rule 4: Dark/light balance
        int darkCount = 0;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                if (matrix[y, x])
                {
                    darkCount++;
                }
            }
        }

        int total = size * size;
        int k = Math.Abs((darkCount * 20) - (total * 10)) / total;
        score += k * 10;

        return score;
    }

    private static bool MatchesFinderLikeRow(bool[,] m, int y, int x) =>
        (m[y, x] && !m[y, x + 1] && m[y, x + 2] && m[y, x + 3] && m[y, x + 4] && !m[y, x + 5] && m[y, x + 6] && !m[y, x + 7] && !m[y, x + 8] && !m[y, x + 9] && !m[y, x + 10]) ||
        (!m[y, x] && !m[y, x + 1] && !m[y, x + 2] && !m[y, x + 3] && m[y, x + 4] && !m[y, x + 5] && m[y, x + 6] && m[y, x + 7] && m[y, x + 8] && !m[y, x + 9] && m[y, x + 10]);

    private static bool MatchesFinderLikeCol(bool[,] m, int x, int y) =>
        (m[y, x] && !m[y + 1, x] && m[y + 2, x] && m[y + 3, x] && m[y + 4, x] && !m[y + 5, x] && m[y + 6, x] && !m[y + 7, x] && !m[y + 8, x] && !m[y + 9, x] && !m[y + 10, x]) ||
        (!m[y, x] && !m[y + 1, x] && !m[y + 2, x] && !m[y + 3, x] && m[y + 4, x] && !m[y + 5, x] && m[y + 6, x] && m[y + 7, x] && m[y + 8, x] && !m[y + 9, x] && m[y + 10, x]);
}
