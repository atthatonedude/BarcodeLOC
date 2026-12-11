using System.Text.Json;
using BarcodeLOC.Barcodes;
using Microsoft.Maui.Storage;

namespace BarcodeLOC.Services;

/// <summary>Keeps the wildcard values between runs.</summary>
public interface IWildcardStore
{
    /// <summary>The saved values, one per wildcard ("" when not set).</summary>
    string[] Load();

    void Save(int index, string value);
}

/// <summary>
/// Saves wildcards with MAUI <see cref="IPreferences"/>, on the device only.
/// On Android this is the same "wildcards" SharedPreferences file and keys (wildcard0..2) the original
/// Android app used, so values typed into the old app are still there after installing this one over it.
/// On Windows the original app's %LOCALAPPDATA%\BarcodeLOC\wildcards.json is imported once.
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
