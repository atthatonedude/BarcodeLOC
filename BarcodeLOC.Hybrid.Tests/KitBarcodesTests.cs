using BarcodeLOC.Hybrid.Barcodes;

namespace BarcodeLOC.Hybrid.Tests;

public class KitBarcodesTests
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

    [Theory]
    [InlineData("ABC", "123", "ABC123")]
    [InlineData("LOT-", "7", "LOT-7")]
    [InlineData("A B", "0", "A B0")]
    [InlineData("ABC", "", null)]   // no kit number typed yet
    [InlineData("", "123", null)]   // prefix not set yet
    [InlineData("", "", null)]
    public void The_kit_number_is_added_after_the_prefix(string prefix, string kitNumber, string? expected)
    {
        Assert.Equal(expected, KitBarcodes.Compose(prefix, kitNumber));
    }

    [Fact]
    public void An_empty_box_shows_its_prefix_or_how_to_set_one()
    {
        Assert.Equal("ABC", KitBarcodes.EmptyText("ABC"));
        Assert.Equal(KitBarcodes.NoPrefixText, KitBarcodes.EmptyText(""));
    }

    [Fact]
    public void Prefixes_must_be_keyboard_characters_and_short_enough()
    {
        Assert.Null(KitBarcodes.CheckPrefix("ABC-1 / x"));
        Assert.Null(KitBarcodes.CheckPrefix(""));
        Assert.Null(KitBarcodes.CheckPrefix(new string('x', KitBarcodes.PrefixMaxLength)));
        Assert.Equal(Wildcards.TypedError, KitBarcodes.CheckPrefix("café"));
        Assert.Equal($"Use at most {KitBarcodes.PrefixMaxLength} characters.",
                     KitBarcodes.CheckPrefix(new string('x', KitBarcodes.PrefixMaxLength + 1)));
    }

    [Theory]
    [InlineData("ABC", "ABC")]
    [InlineData(null, "")]
    [InlineData("bad\u0001", "")]
    [InlineData("123456789012345678901", "")] // one character too long
    public void Stored_prefixes_are_sanitized(string? stored, string expected)
    {
        Assert.Equal(expected, KitBarcodes.SanitizePrefix(stored));
    }

    [Theory]
    [InlineData(" ABC ", "123", "ABC123")]
    [InlineData("ABC", "", "ABC + kit number")]
    [InlineData("  ", "123", null)]
    public void The_dialog_previews_what_the_barcode_will_read(string draft, string kitNumber, string? expected)
    {
        Assert.Equal(expected, KitBarcodes.Preview(draft, kitNumber));
    }
}
