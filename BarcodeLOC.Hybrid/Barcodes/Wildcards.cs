namespace BarcodeLOC.Hybrid.Barcodes;

/// <summary>Rules for the wildcard barcodes: free-text values the user sets once and keeps.</summary>
public static class Wildcards
{
    public const int Count = 3;
    public const int MaxLength = 30;

    /// <summary>Wildcard 3 (index 2) can also be filled by scanning a barcode with the camera.</summary>
    public const int ScanSlot = 2;

    public const string TypedError = "Only standard keyboard characters (letters, numbers, spaces, symbols).";

    /// <summary>Checks a typed value (already trimmed). Returns an error message, or null if it can be saved.</summary>
    public static string? CheckTyped(string value)
    {
        if (!Code128.IsEncodable(value)) return TypedError;
        if (value.Length > MaxLength) return $"Use at most {MaxLength} characters.";
        return null;
    }

    /// <summary>Checks a scanned value. Returns an error message, or null if it can be saved.</summary>
    public static string? CheckScanned(string value)
    {
        if (value.Length == 0) return "The barcode was empty.";
        if (!Code128.IsEncodable(value)) return "The barcode contains characters that can't be shown in a Code 128 barcode.";
        if (value.Length > MaxLength) return $"The barcode is {value.Length} characters long; the limit is {MaxLength}.";
        return null;
    }

    /// <summary>A stored value as it should be shown: invalid values are dropped rather than shown broken.</summary>
    public static string Sanitize(string? value) =>
        value is not null && value.Length <= MaxLength && Code128.IsEncodable(value) ? value : string.Empty;

    /// <summary>Text shown under an empty wildcard.</summary>
    public static string EmptyText(int index, bool canScan) =>
        index == ScanSlot && canScan ? "Tap to scan or type a value" : "Tap to set a value";
}
