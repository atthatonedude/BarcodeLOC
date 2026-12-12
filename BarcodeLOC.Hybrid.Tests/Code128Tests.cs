using BarcodeLOC.Hybrid.Barcodes;
using ZXing;
using ZXing.Common;

namespace BarcodeLOC.Hybrid.Tests;

public class Code128Tests
{
    [Theory]
    [InlineData("KITWA123")]
    [InlineData("KITIN0")]
    [InlineData("KITWA98765432109876543210")]
    [InlineData("Hello, World! ~{}|")]
    [InlineData(" ")]
    [InlineData("ABCDEFGHIJKLMNOPQRSTUVWXYZ1234")]
    public void Encoded_barcode_decodes_back_to_the_same_text(string text)
    {
        Assert.Equal(text, Decode(Code128.Encode(text)));
    }

    [Fact]
    public void Encoding_has_the_expected_shape()
    {
        int[] modules = Code128.Encode("KITWA1");
        // Start + 6 characters + checksum, 6 entries each, then the 7-entry stop pattern.
        Assert.Equal((1 + 6 + 1) * 6 + 7, modules.Length);
        // Every symbol is 11 modules wide; the stop symbol is 13.
        Assert.Equal((1 + 6 + 1) * 11 + 13, modules.Sum());
        Assert.All(modules, m => Assert.InRange(m, 1, 4));
    }

    [Fact]
    public void Known_encoding_matches_the_code128_tables()
    {
        // "A": Start B (211214), 'A' = 33 (111323), checksum (104 + 33) % 103 = 34 (131123), Stop (2331112).
        Assert.Equal("211214" + "111323" + "131123" + "2331112", string.Concat(Code128.Encode("A")));
    }

    [Theory]
    [InlineData("abc 123 !@#", true)]
    [InlineData("", true)]
    [InlineData("tab\there", false)]
    [InlineData("café", false)]
    [InlineData("line\nbreak", false)]
    public void IsEncodable_accepts_printable_ascii_only(string text, bool expected)
    {
        Assert.Equal(expected, Code128.IsEncodable(text));
    }

    [Fact]
    public void Encode_rejects_characters_outside_code_set_b()
    {
        Assert.Throws<ArgumentException>(() => Code128.Encode("é"));
    }

    /// <summary>Draws the barcode the way the app does (whole pixels per module, quiet zones) and reads it with ZXing.</summary>
    private static string? Decode(int[] modules, int moduleWidth = 2, int height = 40)
    {
        int width = (modules.Sum() + 2 * Code128.QuietZoneModules) * moduleWidth;
        var pixels = new byte[width * height];
        Array.Fill(pixels, (byte)255);

        int x = Code128.QuietZoneModules * moduleWidth;
        for (int i = 0; i < modules.Length; i++)
        {
            int w = modules[i] * moduleWidth;
            if (i % 2 == 0)
                for (int y = 0; y < height; y++)
                    Array.Fill(pixels, (byte)0, y * width + x, w);
            x += w;
        }

        var reader = new BarcodeReaderGeneric
        {
            AutoRotate = false,
            Options = new DecodingOptions { PureBarcode = true, PossibleFormats = [BarcodeFormat.CODE_128] },
        };
        var result = reader.Decode(new PlanarYUVLuminanceSource(pixels, width, height, 0, 0, width, height, false));
        return result?.Text;
    }
}
