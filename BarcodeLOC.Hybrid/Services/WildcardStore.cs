using System.Text.Json;
using BarcodeLOC.Hybrid.Barcodes;
using Microsoft.Maui.Storage;

namespace BarcodeLOC.Hybrid.Services;

/// <summary>Keeps the wildcard values between runs.</summary>
public interface IWildcardStore
{
    /// <summary>The saved values, one per wildcard ("" when not set).</summary>
    string[] Load();

    void Save(int index, string value);
}

/// <summary>
/// Saves wildcards with MAUI <see cref="IPreferences"/>, on the device only, in this app's own storage.
/// The layout matches the original Android app ("wildcards" preferences, keys wildcard0..2).
/// On Windows, values saved by the original Windows app (%LOCALAPPDATA%\BarcodeLOC\wildcards.json)
/// are copied in once, on first run; that file is only read, never changed.
/// </summary>
public sealed class WildcardStore(IPreferences preferences, string? legacyJsonFile = null) : IWildcardStore
{
    public const string SharedName = "wildcards";
    private const string LegacyImportedKey = "legacyImported";

    public string[] Load()
    {
        ImportLegacyFileOnce();

        var values = new string[Wildcards.Count];
        for (int i = 0; i < values.Length; i++)
            values[i] = Wildcards.Sanitize(preferences.Get(Key(i), string.Empty, SharedName));
        return values;
    }

    public void Save(int index, string value)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, Wildcards.Count);
        preferences.Set(Key(index), value, SharedName);
    }

    private static string Key(int index) => $"wildcard{index}";

    /// <summary>Copies values from the original Windows app's file, without overwriting anything already set.</summary>
    private void ImportLegacyFileOnce()
    {
        if (legacyJsonFile is null || preferences.Get(LegacyImportedKey, false, SharedName))
            return;

        try
        {
            if (File.Exists(legacyJsonFile) &&
                JsonSerializer.Deserialize<string[]>(File.ReadAllText(legacyJsonFile)) is { } saved)
            {
                for (int i = 0; i < Math.Min(saved.Length, Wildcards.Count); i++)
                {
                    string value = Wildcards.Sanitize(saved[i]?.Trim());
                    if (value.Length > 0 && preferences.Get(Key(i), string.Empty, SharedName).Length == 0)
                        preferences.Set(Key(i), value, SharedName);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // A missing or unreadable old file just means there is nothing to import.
        }

        preferences.Set(LegacyImportedKey, true, SharedName);
    }
}
