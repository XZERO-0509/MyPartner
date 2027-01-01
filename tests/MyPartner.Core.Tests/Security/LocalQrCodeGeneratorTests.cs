using MyPartner.Core.Security;
using Xunit;

namespace MyPartner.Core.Tests.Security;

public sealed class LocalQrCodeGeneratorTests
{
    [Fact]
    public void Generate_ProducesValidFinderPatternsAndDeterministicMatrix()
    {
        string url = "http://192.168.1.42:54321/d/ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijk012345";
        QrMatrixResult r1 = LocalQrCodeGenerator.Generate(url);
        QrMatrixResult r2 = LocalQrCodeGenerator.Generate(url);

        Assert.Equal(r1.Size, r2.Size);
        Assert.Equal(r1.Modules, r2.Modules);
        Assert.Equal(r1.Size * r1.Size, r1.Modules.Length);
        Assert.InRange(r1.Size, 21, 57);
        Assert.Equal(0, (r1.Size - 17) % 4);

        // Verify all 3 7x7 finder patterns (outer dark ring, inner light ring, 3x3 dark center).
        AssertFinderPattern(r1, 0, 0);
        AssertFinderPattern(r1, r1.Size - 7, 0);
        AssertFinderPattern(r1, 0, r1.Size - 7);
    }

    [Fact]
    public void Generate_FormatInfoCopiesMatchAndDarkModuleIsSet()
    {
        QrMatrixResult qr = LocalQrCodeGenerator.Generate("http://192.168.1.42:54321/d/test-token-12345");
        int s = qr.Size;

        // Dark module per ISO/IEC 18004 must always sit at (x=8, y=size-8).
        Assert.Equal('1', ModuleAt(qr, 8, s - 8));

        // Read Copy 1 and Copy 2 of 15-bit format info (LSB i=0 -> MSB i=14) and confirm exact match.
        char[] copy1 =
        [
            ModuleAt(qr, 8, 0), ModuleAt(qr, 8, 1), ModuleAt(qr, 8, 2),
            ModuleAt(qr, 8, 3), ModuleAt(qr, 8, 4), ModuleAt(qr, 8, 5),
            ModuleAt(qr, 8, 7), ModuleAt(qr, 8, 8), ModuleAt(qr, 7, 8),
            ModuleAt(qr, 5, 8), ModuleAt(qr, 4, 8), ModuleAt(qr, 3, 8),
            ModuleAt(qr, 2, 8), ModuleAt(qr, 1, 8), ModuleAt(qr, 0, 8),
        ];

        char[] copy2 =
        [
            ModuleAt(qr, s - 1, 8), ModuleAt(qr, s - 2, 8), ModuleAt(qr, s - 3, 8),
            ModuleAt(qr, s - 4, 8), ModuleAt(qr, s - 5, 8), ModuleAt(qr, s - 6, 8),
            ModuleAt(qr, s - 7, 8), ModuleAt(qr, s - 8, 8), ModuleAt(qr, 8, s - 7),
            ModuleAt(qr, 8, s - 6), ModuleAt(qr, 8, s - 5), ModuleAt(qr, 8, s - 4),
            ModuleAt(qr, 8, s - 3), ModuleAt(qr, 8, s - 2), ModuleAt(qr, 8, s - 1),
        ];

        Assert.Equal(copy1, copy2);
    }

    private static char ModuleAt(QrMatrixResult qr, int x, int y) => qr.Modules[(y * qr.Size) + x];

    [Fact]
    public void Generate_RejectsEmptyAndOversizedContent()
    {
        Assert.ThrowsAny<ArgumentException>(() => LocalQrCodeGenerator.Generate(""));
        Assert.Throws<ArgumentException>(() => LocalQrCodeGenerator.Generate(new string('A', LocalQrCodeGenerator.MaxUtf8Bytes + 1)));
    }

    [Fact]
    public void Generate_SupportsVersion10Boundary()
    {
        QrMatrixResult res = LocalQrCodeGenerator.Generate(new string('X', LocalQrCodeGenerator.MaxUtf8Bytes));
        Assert.Equal(57, res.Size);
        Assert.Equal(57 * 57, res.Modules.Length);
    }

    private static void AssertFinderPattern(QrMatrixResult qr, int originX, int originY)
    {
        for (int dy = 0; dy < 7; dy++)
        {
            for (int dx = 0; dx < 7; dx++)
            {
                int dist = Math.Max(Math.Abs(dx - 3), Math.Abs(dy - 3));
                char expected = dist != 2 ? '1' : '0';
                char actual = qr.Modules[((originY + dy) * qr.Size) + (originX + dx)];
                Assert.Equal(expected, actual);
            }
        }
    }
}
