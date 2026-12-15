using Microsoft.Maui.Storage;

namespace BarcodeLOC.Hybrid.Tests;

/// <summary>In-memory stand-in for MAUI's preferences.</summary>
internal sealed class FakePreferences : IPreferences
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
