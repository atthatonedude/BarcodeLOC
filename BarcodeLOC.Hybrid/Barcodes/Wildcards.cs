namespace BarcodeLOC.Hybrid.Barcodes;

/// <summary>Rules for the wildcard barcodes: free-text values the user sets once and keeps.</summary>
public static class Wildcards
{
    /// <summary>How many a new install starts with (the three the app has always had).</summary>
    public const int DefaultCount = 3;

    /// <summary>There is always one wildcard left: the last one is cleared rather than deleted.</summary>
    public const int MinCount = 1;

    /// <summary>A ceiling, so the saved list and the pager stay manageable.</summary>
    public const int MaxCount = 20;

    public const int MaxLength = 30;

    public const string TypedError = "Only standard keyboard characters (letters, numbers, spaces, symbols).";

    /// <summary>Shown when the user tries to add one wildcard too many.</summary>
    public static readonly string FullText = $"You can keep up to {MaxCount} wildcards.";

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

    /// <summary>Text shown under an empty wildcard. Any wildcard can be scanned where the camera scanner exists.</summary>
    public static string EmptyText(bool canScan) =>
        canScan ? "Tap to scan or type a value" : "Tap to set a value";

    /// <summary>Brings a saved or requested number of wildcards inside the allowed range.</summary>
    public static int ClampCount(int count) => Math.Clamp(count, MinCount, MaxCount);
}
