namespace BarcodeLOC.Hybrid.Services;

/// <summary>Reads a barcode with the device camera. Decoding happens on the device; nothing is sent anywhere.</summary>
public interface IBarcodeScanner
{
    /// <summary>False where the app has no camera scanner (Windows).</summary>
    bool IsSupported { get; }

    /// <summary>Opens the scanner. Returns the barcode's text, or null if the user cancelled.</summary>
    Task<string?> ScanAsync();
}

/// <summary>Used where there is no camera scanner: wildcards are typed in instead.</summary>
public sealed class NoBarcodeScanner : IBarcodeScanner
{
    public bool IsSupported => false;

    public Task<string?> ScanAsync() => Task.FromResult<string?>(null);
}
