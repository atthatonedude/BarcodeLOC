namespace BarcodeLOC.Hybrid.Barcodes;

/// <summary>The two kit barcodes made from the typed kit number.</summary>
public static class KitBarcodes
{
    public const string WaPrefix = "KITWA";
    public const string InPrefix = "KITIN";

    /// <summary>Keeps only the digits 0-9 (the kit number field accepts nothing else, typed or pasted).</summary>
    public static string DigitsOnly(string? text) =>
        string.IsNullOrEmpty(text) ? string.Empty : new string(text.Where(c => c is >= '0' and <= '9').ToArray());
}
