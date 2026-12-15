using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace BarcodeLOC.Hybrid.Updates;

// Platform-neutral update logic, shared by the app, the release tool (tools/ReleaseTool) and the tests.
//
// How updates work (details in RELEASING.md):
//  1. The release workflow (.github/workflows/release.yml) builds the Android app, signs it, and publishes it on
//     this repository's GitHub Releases page together with a signed "update.json".
//  2. The app downloads update.json from the latest release, checks its signature against the public key built
//     into the app, and compares the version with its own.
//  3. If newer, it downloads the APK, checks its size and SHA-256 fingerprint, and hands it to Android to install.
// The app only ever downloads; nothing about the device or what is typed into the app is sent anywhere.

/// <summary>Where this build looks for updates, and the key update files must be signed with.</summary>
public sealed record UpdateFeed(string ManifestUrl, string PublicKeyPem)
{
    /// <summary>Resource name of the embedded public key (update-public-key.pem in the repository root).</summary>
    public const string PublicKeyResource = "BarcodeLOC.Hybrid.UpdatePublicKey.pem";

    /// <summary>Assembly metadata holding the update.json address (UpdateFeedUrl in the project file).</summary>
    public const string UrlMetadata = "UpdateFeedUrl";

    /// <summary>
    /// The feed built into <paramref name="assembly"/>, or null when updates are off for this build: Debug builds,
    /// and builds made before the release keys were set up, have no public key.
    /// </summary>
    public static UpdateFeed? Load(Assembly assembly)
    {
        string? url = assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == UrlMetadata)?.Value;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            return null;

        using var stream = assembly.GetManifestResourceStream(PublicKeyResource);
        if (stream == null) return null;
        using var reader = new StreamReader(stream);
        string pem = reader.ReadToEnd().Trim();
        return pem.Contains("PUBLIC KEY", StringComparison.Ordinal) ? new UpdateFeed(url!, pem) : null;
    }
}

/// <summary>Converts between version text (1.2.3) and the whole number used to compare versions (1002003).</summary>
public static class AppVersion
{
    public const int MaxMajor = 2000;
    public const int MaxPart = 999;

    /// <summary>1.2.3 -> 1002003. Android's versionCode. Must match AppVersionCode in BarcodeLOC.Hybrid.csproj.</summary>
    public static long ToCode(int major, int minor, int patch)
    {
        if (major < 0 || major > MaxMajor || minor < 0 || minor > MaxPart || patch < 0 || patch > MaxPart)
            throw new ArgumentOutOfRangeException(nameof(major), $"Version {major}.{minor}.{patch} is out of range.");
        return major * 1_000_000L + minor * 1_000L + patch;
    }

    /// <summary>Accepts exactly major.minor.patch, e.g. "1.2.0".</summary>
    public static bool TryParse(string? text, out long code)
    {
        code = 0;
        string[] parts = (text ?? string.Empty).Split('.');
        if (parts.Length != 3) return false;
        var numbers = new int[3];
        for (int i = 0; i < 3; i++)
        {
            if (parts[i].Length == 0 || parts[i].Length > 4 || !parts[i].All(char.IsAsciiDigit)) return false;
            numbers[i] = int.Parse(parts[i], CultureInfo.InvariantCulture);
        }
        if (numbers[0] > MaxMajor || numbers[1] > MaxPart || numbers[2] > MaxPart) return false;
        code = ToCode(numbers[0], numbers[1], numbers[2]);
        return true;
    }

    public static long ToCode(string version) =>
        TryParse(version, out long code) ? code : throw new FormatException($"'{version}' is not a version like 1.2.0.");
}

public enum UpdateKind
{
    /// <summary>The installed version is the newest.</summary>
    None,
    /// <summary>A newer version exists; the user may postpone it.</summary>
    Optional,
    /// <summary>The installed version is below the release's minimum: the app must update before it can be used.</summary>
    Required,
}

/// <summary>The downloadable APK of a release.</summary>
public sealed record UpdatePackage(string Url, string Sha256, long Size);

/// <summary>Thrown when an update can't be checked, downloaded or trusted.</summary>
public sealed class UpdateException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>The contents of a release's update.json, after its signature has been checked.</summary>
public sealed class UpdateManifest
{
    public const int Format = 1;
    private const long MaxPackageSize = 1L << 30; // 1 GB: anything bigger is not ours
    public const int MaxNotesLength = 2000;

    public string Version { get; }
    public long VersionCode { get; }
    /// <summary>Devices below this version code must update before they can use the app.</summary>
    public long MinimumVersionCode { get; }
    /// <summary>What changed, shown on the device when offering the update.</summary>
    public string Notes { get; }
    public DateTimeOffset Released { get; }
    public UpdatePackage Android { get; }

    public UpdateManifest(string version, long minimumVersionCode, string notes, DateTimeOffset released, UpdatePackage android)
    {
        Version = version;
        VersionCode = AppVersion.ToCode(version);
        if (minimumVersionCode < 0 || minimumVersionCode > VersionCode)
            throw new UpdateException($"The minimum version code {minimumVersionCode} must be between 0 and {VersionCode}.");
        MinimumVersionCode = minimumVersionCode;
        Notes = notes.Length > MaxNotesLength ? notes[..MaxNotesLength] : notes;
        Released = released;
        Android = Validate(android ?? throw new UpdateException("The release has no Android app."));
    }

    /// <summary>What a device running <paramref name="installedVersionCode"/> should do about this release.</summary>
    public UpdateKind Check(long installedVersionCode) =>
        installedVersionCode >= VersionCode ? UpdateKind.None :
        installedVersionCode < MinimumVersionCode ? UpdateKind.Required :
        UpdateKind.Optional;

    private static UpdatePackage Validate(UpdatePackage package)
    {
        if (!Uri.TryCreate(package.Url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            throw new UpdateException("Update downloads must use https.");
        if (package.Sha256.Length != 64 || !package.Sha256.All(char.IsAsciiHexDigit))
            throw new UpdateException("An update fingerprint is not a SHA-256 value.");
        if (package.Size <= 0 || package.Size > MaxPackageSize)
            throw new UpdateException("An update size is out of range.");
        return package with { Sha256 = package.Sha256.ToLowerInvariant() };
    }

    // ---------------- JSON ----------------

    // Keeps quotes and non-English letters readable in update.json (it is a file, never shown in a web page).
    private static readonly JavaScriptEncoder ReadableJson = JavaScriptEncoder.UnsafeRelaxedJsonEscaping;

    public string ToJson()
    {
        using var buffer = new MemoryStream();
        using (var w = new Utf8JsonWriter(buffer, new JsonWriterOptions { Encoder = ReadableJson }))
        {
            w.WriteStartObject();
            w.WriteNumber("format", Format);
            w.WriteString("version", Version);
            w.WriteNumber("versionCode", VersionCode);
            w.WriteNumber("minimumVersionCode", MinimumVersionCode);
            w.WriteString("released", Released.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture));
            w.WriteString("notes", Notes);
            w.WriteStartObject("android");
            w.WriteString("url", Android.Url);
            w.WriteString("sha256", Android.Sha256);
            w.WriteNumber("size", Android.Size);
            w.WriteEndObject();
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    /// <summary>Reads manifest JSON. Only call this on JSON whose signature has been checked.</summary>
    public static UpdateManifest FromJson(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            int format = root.GetProperty("format").GetInt32();
            if (format != Format)
                throw new UpdateException($"The update file uses format {format}; this app understands format {Format}. Install the latest version by hand.");

            string version = root.GetProperty("version").GetString() ?? string.Empty;
            if (!AppVersion.TryParse(version, out long code) || code != root.GetProperty("versionCode").GetInt64())
                throw new UpdateException("The update file's version numbers don't match.");

            var android = root.GetProperty("android");
            return new UpdateManifest(
                version,
                root.GetProperty("minimumVersionCode").GetInt64(),
                root.TryGetProperty("notes", out var notes) ? notes.GetString() ?? string.Empty : string.Empty,
                DateTimeOffset.Parse(root.GetProperty("released").GetString()!, CultureInfo.InvariantCulture),
                new UpdatePackage(android.GetProperty("url").GetString()!, android.GetProperty("sha256").GetString()!,
                                  android.GetProperty("size").GetInt64()));
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            throw new UpdateException("The update file is damaged.", ex);
        }
    }

    // ---------------- Signed update file ----------------
    // update.json = { "manifest": "<manifest JSON as a string>", "signature": "<base64 ECDSA P-256 / SHA-256, DER>" }
    // The signature covers the exact UTF-8 bytes of the manifest string, so no JSON re-formatting can break it.

    /// <summary>Signs the manifest with the private update-signing key (release workflow only).</summary>
    public string ToSignedFile(ECDsa privateKey)
    {
        string manifest = ToJson();
        byte[] signature = privateKey.SignData(Encoding.UTF8.GetBytes(manifest), HashAlgorithmName.SHA256,
                                               DSASignatureFormat.Rfc3279DerSequence);
        using var buffer = new MemoryStream();
        using (var w = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = true, Encoder = ReadableJson }))
        {
            w.WriteStartObject();
            w.WriteString("manifest", manifest);
            w.WriteString("signature", Convert.ToBase64String(signature));
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.ToArray()) + "\n";
    }

    /// <summary>Checks the signature of an update.json with the app's public key and returns its manifest.</summary>
    public static UpdateManifest FromSignedFile(string fileJson, string publicKeyPem)
    {
        string manifest;
        byte[] signature;
        try
        {
            using var doc = JsonDocument.Parse(fileJson);
            manifest = doc.RootElement.GetProperty("manifest").GetString()!;
            signature = Convert.FromBase64String(doc.RootElement.GetProperty("signature").GetString()!);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException or ArgumentNullException)
        {
            throw new UpdateException("The update file is damaged.", ex);
        }

        using var key = ECDsa.Create();
        key.ImportFromPem(publicKeyPem);
        if (!key.VerifyData(Encoding.UTF8.GetBytes(manifest), signature, HashAlgorithmName.SHA256,
                            DSASignatureFormat.Rfc3279DerSequence))
            throw new UpdateException("The update file is not signed with the Barcode Creator release key, so it was ignored.");

        return FromJson(manifest);
    }
}

/// <summary>Downloads update files over HTTPS.</summary>
public static class UpdateClient
{
    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = Timeout.InfiniteTimeSpan }; // each call sets its own time limit
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("BarcodeCreator-Updater", "1"));
        return client;
    }

    /// <summary>Gets and checks the newest release's manifest, or null when nothing has been published yet.</summary>
    public static async Task<UpdateManifest?> FetchManifestAsync(UpdateFeed feed, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));

        using var request = new HttpRequestMessage(HttpMethod.Get, feed.ManifestUrl);
        request.Headers.CacheControl = new CacheControlHeaderValue { NoCache = true };
        using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseContentRead, timeout.Token).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();

        string json = await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
        if (json.Length > 256 * 1024) throw new UpdateException("The update file is too large.");
        return UpdateManifest.FromSignedFile(json, feed.PublicKeyPem);
    }

    /// <summary>
    /// Downloads a package to <paramref name="path"/>. The file only appears at that path once its size and
    /// SHA-256 fingerprint match the (signed) manifest; anything else is deleted and reported as an error.
    /// </summary>
    public static async Task DownloadAsync(UpdatePackage package, string path, IProgress<double>? progress,
                                           CancellationToken cancellationToken)
    {
        string partial = path + ".part";
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromMinutes(30));

            using var response = await Http.GetAsync(package.Url, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();

            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            using (var input = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false))
            using (var output = new FileStream(partial, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                var buffer = new byte[81920];
                long total = 0;
                int read, lastPercent = -1;
                while ((read = await input.ReadAsync(buffer, timeout.Token).ConfigureAwait(false)) > 0)
                {
                    total += read;
                    if (total > package.Size) throw new UpdateException("The download is larger than expected, so it was discarded.");
                    hash.AppendData(buffer, 0, read);
                    await output.WriteAsync(buffer.AsMemory(0, read), timeout.Token).ConfigureAwait(false);

                    int percent = (int)(total * 100 / package.Size);
                    if (percent != lastPercent) { lastPercent = percent; progress?.Report(percent / 100.0); }
                }
                if (total != package.Size) throw new UpdateException("The download was incomplete. Please try again.");
            }

            if (!string.Equals(Convert.ToHexString(hash.GetHashAndReset()), package.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new UpdateException("The download's fingerprint doesn't match the release, so it was discarded.");

            File.Move(partial, path, overwrite: true);
        }
        catch
        {
            TryDelete(partial);
            throw;
        }
    }

    /// <summary>True if the file at <paramref name="path"/> is exactly the given package (already downloaded).</summary>
    public static async Task<bool> IsDownloadedAsync(UpdatePackage package, string path, CancellationToken cancellationToken)
    {
        try
        {
            if (!File.Exists(path) || new FileInfo(path).Length != package.Size) return false;
            using var stream = File.OpenRead(path);
            byte[] hash = await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false);
            return string.Equals(Convert.ToHexString(hash), package.Sha256, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    /// <summary>A short message for the user explaining why an update attempt failed.</summary>
    public static string Describe(Exception ex) => ex switch
    {
        UpdateException => ex.Message,
        OperationCanceledException => "The update timed out. Check the internet connection and try again.",
        HttpRequestException => "Couldn't reach the update server. Check the internet connection and try again.",
        UnauthorizedAccessException => "Barcode Creator doesn't have permission to save the update.",
        IOException => $"Couldn't save the update: {ex.Message}",
        CryptographicException => "This app's update key is damaged. Install the latest version by hand.",
        _ => $"Update failed: {ex.Message}",
    };
}
