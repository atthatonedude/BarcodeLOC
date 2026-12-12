using System.Text.Json;
using BarcodeLOC.Hybrid.Services;
using Microsoft.Maui.Storage;

namespace BarcodeLOC.Hybrid.Tests;

public class WildcardStoreTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("barcodeloc-tests-").FullName;

    public void Dispose() => Directory.Delete(folder, recursive: true);

    [Fact]
    public void Saves_in_the_wildcards_preferences_with_one_key_per_slot()
    {
        var prefs = new FakePreferences();
        prefs.Set("wildcard0", "FROM-OLD-APP", "wildcards");
        prefs.Set("wildcard2", "SCANNED", "wildcards");

        var store = new WildcardStore(prefs);
        Assert.Equal(["FROM-OLD-APP", "", "SCANNED"], store.Load());

        store.Save(1, "NEW");
        Assert.Equal("NEW", prefs.Get("wildcard1", "", "wildcards"));
        Assert.Equal(["FROM-OLD-APP", "NEW", "SCANNED"], new WildcardStore(prefs).Load());
    }

    [Fact]
    public void Invalid_saved_values_are_not_shown()
    {
        var prefs = new FakePreferences();
        prefs.Set("wildcard0", "bad\tvalue", "wildcards");
        Assert.Equal("", new WildcardStore(prefs).Load()[0]);
    }

    [Fact]
    public void Save_rejects_unknown_slots()
    {
        var store = new WildcardStore(new FakePreferences());
        Assert.Throws<ArgumentOutOfRangeException>(() => store.Save(3, "x"));
        Assert.Throws<ArgumentOutOfRangeException>(() => store.Save(-1, "x"));
    }

    [Fact]
    public void Imports_the_original_windows_file_once_without_overwriting()
    {
        string file = Path.Combine(folder, "wildcards.json");
        File.WriteAllText(file, JsonSerializer.Serialize(new[] { "OLD-1", "OLD-2", "bad\u0001" }));
        var prefs = new FakePreferences();
        prefs.Set("wildcard1", "ALREADY-SET", "wildcards");

        Assert.Equal(["OLD-1", "ALREADY-SET", ""], new WildcardStore(prefs, file).Load());

        // Cleared after the import: it must not come back on the next start.
        var store = new WildcardStore(prefs, file);
        store.Save(0, "");
        Assert.Equal(["", "ALREADY-SET", ""], new WildcardStore(prefs, file).Load());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("not json")]
    [InlineData("{\"a\":1}")]
    public void A_missing_or_broken_windows_file_is_ignored(string? content)
    {
        string file = Path.Combine(folder, "wildcards.json");
        if (content is not null) File.WriteAllText(file, content);
        Assert.Equal(["", "", ""], new WildcardStore(new FakePreferences(), file).Load());
    }

    /// <summary>In-memory stand-in for MAUI's preferences.</summary>
    private sealed class FakePreferences : IPreferences
    {
        private readonly Dictionary<(string?, string), object?> values = new();

        public bool ContainsKey(string key, string? sharedName = null) => values.ContainsKey((sharedName, key));
        public void Remove(string key, string? sharedName = null) => values.Remove((sharedName, key));
        public void Clear(string? sharedName = null)
        {
            foreach (var k in values.Keys.Where(k => k.Item1 == sharedName).ToList()) values.Remove(k);
        }
        public void Set<T>(string key, T value, string? sharedName = null) => values[(sharedName, key)] = value;
        public T Get<T>(string key, T defaultValue, string? sharedName = null) =>
            values.TryGetValue((sharedName, key), out var v) && v is T t ? t : defaultValue;
    }
}
