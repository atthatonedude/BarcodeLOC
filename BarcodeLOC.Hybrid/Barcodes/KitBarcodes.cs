namespace BarcodeLOC.Hybrid.Barcodes;

/// <summary>
/// The two kit barcodes at the top of the screen. Each is a prefix the user sets (any keyboard text)
/// with the typed kit number added after it. No prefixes are built in: they are set in the app and kept on the device.
/// </summary>
public static class KitBarcodes
{
    public const int Count = 2;

    public const int PrefixMaxLength = 20;

    /// <summary>Shown in a kit box whose prefix has not been set yet.</summary>
    public const string NoPrefixText = "Tap to set the text before the kit number";

    /// <summary>Keeps only the digits 0-9 (the kit number field accepts nothing else, typed or pasted).</summary>
    public static string DigitsOnly(string? text) =>
        string.IsNullOrEmpty(text) ? string.Empty : new string(text.Where(c => c is >= '0' and <= '9').ToArray());

    /// <summary>The text to put in the barcode, or null while there is nothing to draw (no prefix set or no kit number typed).</summary>
    public static string? Compose(string prefix, string kitNumber) =>
        prefix.Length == 0 || kitNumber.Length == 0 ? null : prefix + kitNumber;

    /// <summary>Shown in place of the barcode until there is one to draw: the prefix, or how to set one.</summary>
    public static string EmptyText(string prefix) => prefix.Length == 0 ? NoPrefixText : prefix;

    /// <summary>Checks a typed prefix (already trimmed). Returns an error message, or null if it can be saved.</summary>
    public static string? CheckPrefix(string value)
    {
        if (!Code128.IsEncodable(value)) return Wildcards.TypedError;
        if (value.Length > PrefixMaxLength) return $"Use at most {PrefixMaxLength} characters.";
        return null;
    }

    /// <summary>A stored prefix as it should be used: an invalid one is dropped rather than drawn broken.</summary>
    public static string SanitizePrefix(string? value) =>
        value is not null && value.Length <= PrefixMaxLength && Code128.IsEncodable(value) ? value : string.Empty;

    /// <summary>What the barcode will read with this prefix, shown while it is being typed.</summary>
    public static string? Preview(string prefix, string kitNumber)
    {
        prefix = prefix.Trim();
        if (prefix.Length == 0) return null;
        return kitNumber.Length == 0 ? $"{prefix} + kit number" : prefix + kitNumber;
    }
}
