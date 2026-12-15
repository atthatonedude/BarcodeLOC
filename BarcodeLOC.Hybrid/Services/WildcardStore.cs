using System.Text.Json;
using BarcodeLOC.Hybrid.Barcodes;
using Microsoft.Maui.Storage;

namespace BarcodeLOC.Hybrid.Services;

/// <summary>Keeps the wildcards - their values and how many there are - between runs.</summary>
public interface IWildcardStore
{
    /// <summary>The saved values, one per wildcard ("" when not set). Never empty.</summary>
    string[] Load();

    /// <summary>Saves the whole list, so added and deleted wildcards are kept as well as their values.</summary>
    void Save(IReadOnlyList<string> values);
}

/// <summary>
/// Saves wildcards with MAUI <see cref="IPreferences"/>, on the device only, in this app's own storage.
/// The layout matches the original Android app ("wildcards" preferences, keys wildcard0, wildcard1, ...),
/// plus "wildcardCount" for how many there are; installs from before wildcards could be added have
/// no count, which reads back as the original three.
/// On Windows, values saved by the original Windows app (%LOCALAPPDATA%\BarcodeLOC\wildcards.json)
/// are copied in once, on first run; that file is only read, never changed.
/// </summary>
public sealed class WildcardStore(IPreferences preferences, string? legacyJsonFile = null) : IWildcardStore
{
    public const string SharedName = "wildcards";
    private const string CountKey = "wildcardCount";
    private const string LegacyImportedKey = "legacyImported";

    public string[] Load()
    {
        int count = Wildcards.ClampCount(preferences.Get(CountKey, Wildcards.DefaultCount, SharedName));
        ImportLegacyFileOnce(count);

        var values = new string[count];
        for (int i = 0; i < values.Length; i++)
            values[i] = Wildcards.Sanitize(preferences.Get(Key(i), string.Empty, SharedName));
        return values;
    }

    public void Save(IReadOnlyList<string> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        ArgumentOutOfRangeException.ThrowIfLessThan(values.Count, Wildcards.MinCount, nameof(values));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(values.Count, Wildcards.MaxCount, nameof(values));

        for (int i = 0; i < values.Count; i++)
            preferences.Set(Key(i), values[i] ?? string.Empty, SharedName);

        // Clear the keys of deleted wildcards, so a shorter list stays short on the next run.
        for (int i = values.Count; i < Wildcards.MaxCount; i++)
            preferences.Remove(Key(i), SharedName);

        preferences.Set(CountKey, values.Count, SharedName);
    }

    private static string Key(int index) => $"wildcard{index}";

    /// <summary>Copies values from the original Windows app's file, without overwriting anything already set.</summary>
    private void ImportLegacyFileOnce(int count)
    {
        if (legacyJsonFile is null || preferences.Get(LegacyImportedKey, false, SharedName))
            return;

        try
        {
            if (File.Exists(legacyJsonFile) &&
                JsonSerializer.Deserialize<string[]>(File.ReadAllText(legacyJsonFile)) is { } saved)
            {
                for (int i = 0; i < Math.Min(saved.Length, count); i++)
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
