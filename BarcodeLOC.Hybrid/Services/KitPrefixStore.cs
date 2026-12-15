using BarcodeLOC.Hybrid.Barcodes;
using Microsoft.Maui.Storage;

namespace BarcodeLOC.Hybrid.Services;

/// <summary>Keeps the prefixes of the two kit barcodes between runs.</summary>
public interface IKitPrefixStore
{
    /// <summary>One prefix per kit barcode ("" when not set yet).</summary>
    string[] Load();

    void Save(int index, string prefix);
}

/// <summary>
/// Saves the kit barcode prefixes with MAUI <see cref="IPreferences"/>, on the device only, in this app's own storage
/// ("kitPrefixes" preferences, keys prefix0 and prefix1). Nothing is set until the user sets it.
/// </summary>
public sealed class KitPrefixStore(IPreferences preferences) : IKitPrefixStore
{
    public const string SharedName = "kitPrefixes";

    public string[] Load()
    {
        var prefixes = new string[KitBarcodes.Count];
        for (int i = 0; i < prefixes.Length; i++)
            prefixes[i] = KitBarcodes.SanitizePrefix(preferences.Get(Key(i), string.Empty, SharedName));
        return prefixes;
    }

    public void Save(int index, string prefix)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, KitBarcodes.Count);
        preferences.Set(Key(index), prefix ?? string.Empty, SharedName);
    }

    private static string Key(int index) => $"prefix{index}";
}
