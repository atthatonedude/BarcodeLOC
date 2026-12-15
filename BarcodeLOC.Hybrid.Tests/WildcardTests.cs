using BarcodeLOC.Hybrid.Barcodes;

namespace BarcodeLOC.Hybrid.Tests;

public class WildcardTests
{
    [Theory]
    [InlineData("12a3", "123")]
    [InlineData(" 42 ", "42")]
    [InlineData("", "")]
    [InlineData(null, "")]
    [InlineData("٣4", "4")] // non-ASCII digits are not kit numbers
    public void Kit_number_keeps_ascii_digits_only(string? input, string expected)
    {
        Assert.Equal(expected, KitBarcodes.DigitsOnly(input));
    }

    [Fact]
    public void Typed_values_must_be_keyboard_characters()
    {
        Assert.Null(Wildcards.CheckTyped("PALLET-07 / B"));
        Assert.Null(Wildcards.CheckTyped(""));
        Assert.Equal(Wildcards.TypedError, Wildcards.CheckTyped("naïve"));
        Assert.NotNull(Wildcards.CheckTyped(new string('x', Wildcards.MaxLength + 1)));
    }

    [Fact]
    public void Scanned_values_are_checked_like_the_original_app()
    {
        Assert.Null(Wildcards.CheckScanned("0123456789"));
        Assert.Equal("The barcode was empty.", Wildcards.CheckScanned(""));
        Assert.Equal("The barcode contains characters that can't be shown in a Code 128 barcode.",
                     Wildcards.CheckScanned("a\u001Db"));
        Assert.Equal("The barcode is 31 characters long; the limit is 30.",
                     Wildcards.CheckScanned(new string('9', 31)));
    }

    [Theory]
    [InlineData("OK", "OK")]
    [InlineData(null, "")]
    [InlineData("bad\u0001", "")]
    [InlineData("1234567890123456789012345678901", "")]
    public void Stored_values_are_sanitized(string? stored, string expected)
    {
        Assert.Equal(expected, Wildcards.Sanitize(stored));
    }

    [Fact]
    public void Every_wildcard_mentions_scanning_where_the_camera_scanner_exists()
    {
        Assert.Equal("Tap to scan or type a value", Wildcards.EmptyText(canScan: true));
        Assert.Equal("Tap to set a value", Wildcards.EmptyText(canScan: false));
    }

    [Theory]
    [InlineData(3, 3)]
    [InlineData(1, 1)]
    [InlineData(0, Wildcards.MinCount)]
    [InlineData(-7, Wildcards.MinCount)]
    [InlineData(Wildcards.MaxCount + 1, Wildcards.MaxCount)]
    public void The_number_of_wildcards_stays_within_its_limits(int count, int expected)
    {
        Assert.Equal(expected, Wildcards.ClampCount(count));
    }
}
