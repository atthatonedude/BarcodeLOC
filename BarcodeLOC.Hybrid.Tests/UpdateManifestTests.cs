using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BarcodeLOC.Hybrid.Updates;

namespace BarcodeLOC.Hybrid.Tests;

public class AppVersionTests
{
    [Theory]
    [InlineData("1.0.0", 1_000_000)]
    [InlineData("1.2.3", 1_002_003)]
    [InlineData("2.10.0", 2_010_000)]
    [InlineData("1.999.999", 1_999_999)]
    public void ToCode_converts_version_text(string version, long expected)
    {
        Assert.Equal(expected, AppVersion.ToCode(version));
    }

    [Theory]
    [InlineData("1.2")]
    [InlineData("1.2.3.4")]
    [InlineData("v1.2.3")]
    [InlineData("1.1000.0")]
    [InlineData("1.2.-3")]
    [InlineData("1.2.3-beta")]
    [InlineData("")]
    public void TryParse_rejects_anything_but_major_minor_patch(string version)
    {
        Assert.False(AppVersion.TryParse(version, out _));
    }

    [Fact]
    public void Codes_sort_like_versions()
    {
        Assert.True(AppVersion.ToCode("1.10.0") > AppVersion.ToCode("1.9.9"));
        Assert.True(AppVersion.ToCode("2.0.0") > AppVersion.ToCode("1.999.999"));
        // Builds installed from Visual Studio before releases had versionCode 1; every release is above it.
        Assert.True(AppVersion.ToCode("1.0.0") > 1);
    }
}

public class UpdateManifestTests
{
    private static readonly ECDsa Key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private static readonly string PublicKey = Key.ExportSubjectPublicKeyInfoPem();

    private static UpdateManifest Sample(long minimum = 1_001_000) => new(
        "1.2.0", minimum, "Kit barcode prefixes can be set\nNew update banner", new DateTimeOffset(2026, 12, 15, 12, 0, 0, TimeSpan.Zero),
        new UpdatePackage("https://example.com/BarcodeCreator-1.2.0.apk", new string('A', 64), 30_000_000));

    [Fact]
    public void Signed_file_round_trips()
    {
        var read = UpdateManifest.FromSignedFile(Sample().ToSignedFile(Key), PublicKey);

        Assert.Equal("1.2.0", read.Version);
        Assert.Equal(1_002_000, read.VersionCode);
        Assert.Equal(1_001_000, read.MinimumVersionCode);
        Assert.Equal("Kit barcode prefixes can be set\nNew update banner", read.Notes);
        Assert.Equal(new DateTimeOffset(2026, 12, 15, 12, 0, 0, TimeSpan.Zero), read.Released);
        Assert.Equal(30_000_000, read.Android.Size);
        Assert.Equal(new string('a', 64), read.Android.Sha256); // stored lower-case
    }

    [Fact]
    public void A_file_signed_with_another_key_is_rejected()
    {
        using var otherKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var ex = Assert.Throws<UpdateException>(() => UpdateManifest.FromSignedFile(Sample().ToSignedFile(otherKey), PublicKey));
        Assert.Contains("not signed", ex.Message);
    }

    [Fact]
    public void A_changed_manifest_is_rejected()
    {
        // Someone who controls the download host points the update at their own APK.
        using var doc = JsonDocument.Parse(Sample().ToSignedFile(Key));
        string manifest = doc.RootElement.GetProperty("manifest").GetString()!
            .Replace("example.com/BarcodeCreator", "evil.example/BarcodeCreator");
        string tampered = JsonSerializer.Serialize(new Dictionary<string, string>
        {
            ["manifest"] = manifest,
            ["signature"] = doc.RootElement.GetProperty("signature").GetString()!,
        });

        Assert.Throws<UpdateException>(() => UpdateManifest.FromSignedFile(tampered, PublicKey));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{}")]
    [InlineData("{\"manifest\":\"{}\",\"signature\":\"not base64!\"}")]
    public void A_damaged_file_is_rejected(string file)
    {
        Assert.Throws<UpdateException>(() => UpdateManifest.FromSignedFile(file, PublicKey));
    }

    [Theory]
    [InlineData(1_002_000, UpdateKind.None)]      // already on 1.2.0
    [InlineData(1_003_000, UpdateKind.None)]      // newer than the release (a local build)
    [InlineData(1_001_005, UpdateKind.Optional)]  // between the minimum and the release
    [InlineData(1_001_000, UpdateKind.Optional)]  // exactly the minimum
    [InlineData(1_000_000, UpdateKind.Required)]  // below the minimum
    [InlineData(1, UpdateKind.Required)]          // a build installed from Visual Studio before releases
    public void Check_decides_whether_to_update(long installed, UpdateKind expected)
    {
        Assert.Equal(expected, Sample().Check(installed));
    }

    [Fact]
    public void With_no_minimum_an_update_is_never_required()
    {
        Assert.Equal(UpdateKind.Optional, Sample(minimum: 0).Check(1));
    }

    [Fact]
    public void A_minimum_above_the_release_is_rejected()
    {
        Assert.Throws<UpdateException>(() => Sample(minimum: 1_002_001));
    }

    [Theory]
    [InlineData("http://example.com/app.apk", 64, 1)]   // not https
    [InlineData("https://example.com/app.apk", 63, 1)]  // fingerprint too short
    [InlineData("https://example.com/app.apk", 64, 0)]  // empty file
    public void Bad_packages_are_rejected(string url, int hashLength, long size)
    {
        Assert.Throws<UpdateException>(() => new UpdateManifest("1.2.0", 0, "", DateTimeOffset.UtcNow,
            new UpdatePackage(url, new string('a', hashLength), size)));
    }

    [Fact]
    public void A_mismatched_version_code_is_rejected()
    {
        string json = Sample().ToJson().Replace("\"versionCode\":1002000", "\"versionCode\":9002000");
        Assert.Throws<UpdateException>(() => UpdateManifest.FromJson(json));
    }

    [Fact]
    public void A_newer_file_format_is_rejected_with_a_clear_message()
    {
        string json = Sample().ToJson().Replace("\"format\":1", "\"format\":2");
        var ex = Assert.Throws<UpdateException>(() => UpdateManifest.FromJson(json));
        Assert.Contains("format 2", ex.Message);
    }

    [Fact]
    public void Long_notes_are_shortened()
    {
        var manifest = new UpdateManifest("1.0.1", 0, new string('n', 5000), DateTimeOffset.UtcNow,
            new UpdatePackage("https://example.com/a.apk", new string('c', 64), 10));
        Assert.Equal(UpdateManifest.MaxNotesLength, manifest.Notes.Length);
    }

    [Fact]
    public void Builds_without_the_key_have_no_feed()
    {
        // The test assembly has no embedded key and no feed address, like a Debug build of the app.
        Assert.Null(UpdateFeed.Load(typeof(UpdateFeedTests).Assembly));
    }
}

public class UpdateFeedTests
{
    [Fact]
    public void A_build_with_the_key_and_an_https_address_has_a_feed()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var feed = UpdateFeed.Load(new FakeAssembly("https://github.com/o/r/releases/latest/download/update.json",
                                                    key.ExportSubjectPublicKeyInfoPem()));
        Assert.NotNull(feed);
        Assert.Equal("https://github.com/o/r/releases/latest/download/update.json", feed.ManifestUrl);
    }

    [Theory]
    [InlineData("http://github.com/o/r/update.json", true)] // not https
    [InlineData(null, true)]                                 // no address
    [InlineData("https://github.com/o/r/update.json", false)] // no key
    public void Otherwise_updates_are_off(string? url, bool withKey)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        Assert.Null(UpdateFeed.Load(new FakeAssembly(url, withKey ? key.ExportSubjectPublicKeyInfoPem() : null)));
    }

    /// <summary>Stands in for the app assembly: its UpdateFeedUrl metadata and embedded public key.</summary>
    private sealed class FakeAssembly(string? url, string? publicKeyPem) : Assembly
    {
        public override object[] GetCustomAttributes(Type attributeType, bool inherit)
        {
            // Reflection expects an array of the requested attribute type.
            bool found = url is not null && attributeType.IsAssignableFrom(typeof(AssemblyMetadataAttribute));
            var attributes = Array.CreateInstance(attributeType, found ? 1 : 0);
            if (found) attributes.SetValue(new AssemblyMetadataAttribute(UpdateFeed.UrlMetadata, url), 0);
            return (object[])attributes;
        }

        public override Stream? GetManifestResourceStream(string name) =>
            name == UpdateFeed.PublicKeyResource && publicKeyPem is not null ? new MemoryStream(Encoding.ASCII.GetBytes(publicKeyPem)) : null;
    }
}

public class UpdateDownloadTests : IDisposable
{
    private static readonly byte[] Content = Encoding.ASCII.GetBytes(string.Concat(Enumerable.Repeat("barcode-update-", 20_000)));
    private readonly string folder = Directory.CreateTempSubdirectory("barcodeloc-tests-").FullName;

    public void Dispose() => Directory.Delete(folder, recursive: true);

    [Fact]
    public async Task A_download_with_the_right_fingerprint_is_saved()
    {
        await using var server = new OneFileServer(Content);
        var package = new UpdatePackage(server.Url, Convert.ToHexStringLower(SHA256.HashData(Content)), Content.Length);
        string path = Path.Combine(folder, "app.apk");
        var reports = new List<double>();

        await UpdateClient.DownloadAsync(package, path, new SyncProgress(reports.Add), CancellationToken.None);

        Assert.Equal(Content, await File.ReadAllBytesAsync(path));
        Assert.Equal(1.0, reports.Last());
        Assert.True(await UpdateClient.IsDownloadedAsync(package, path, CancellationToken.None));
        Assert.False(File.Exists(path + ".part"));
    }

    [Fact]
    public async Task A_download_with_the_wrong_fingerprint_is_discarded()
    {
        await using var server = new OneFileServer(Content);
        var package = new UpdatePackage(server.Url, new string('0', 64), Content.Length);
        string path = Path.Combine(folder, "app.apk");

        var ex = await Assert.ThrowsAsync<UpdateException>(() => UpdateClient.DownloadAsync(package, path, null, CancellationToken.None));

        Assert.Contains("fingerprint", ex.Message);
        Assert.False(File.Exists(path));
        Assert.False(File.Exists(path + ".part"));
    }

    [Fact]
    public async Task A_download_larger_than_expected_is_discarded()
    {
        await using var server = new OneFileServer(Content);
        var package = new UpdatePackage(server.Url, Convert.ToHexStringLower(SHA256.HashData(Content)), Content.Length - 1);
        string path = Path.Combine(folder, "app.apk");

        await Assert.ThrowsAsync<UpdateException>(() => UpdateClient.DownloadAsync(package, path, null, CancellationToken.None));
        Assert.False(File.Exists(path));
    }

    [Fact]
    public async Task A_different_file_is_not_taken_for_the_download()
    {
        string path = Path.Combine(folder, "app.apk");
        await File.WriteAllBytesAsync(path, Content);
        var package = new UpdatePackage("https://example.com/a.apk", new string('0', 64), Content.Length);
        Assert.False(await UpdateClient.IsDownloadedAsync(package, path, CancellationToken.None));
    }

    [Fact]
    public async Task The_manifest_is_fetched_and_checked()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var manifest = new UpdateManifest("1.0.1", 0, "", DateTimeOffset.UtcNow,
            new UpdatePackage("https://example.com/a.apk", new string('c', 64), 10));
        await using var server = new OneFileServer(Encoding.UTF8.GetBytes(manifest.ToSignedFile(key)));

        var read = await UpdateClient.FetchManifestAsync(new UpdateFeed(server.Url, key.ExportSubjectPublicKeyInfoPem()), CancellationToken.None);

        Assert.Equal("1.0.1", read!.Version);
    }

    [Fact]
    public async Task No_release_yet_means_no_update()
    {
        await using var server = new OneFileServer([], status: "404 Not Found");
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        Assert.Null(await UpdateClient.FetchManifestAsync(new UpdateFeed(server.Url, key.ExportSubjectPublicKeyInfoPem()), CancellationToken.None));
    }

    private sealed class SyncProgress(Action<double> report) : IProgress<double>
    {
        public void Report(double value) => report(value);
    }

    /// <summary>Serves one response over plain HTTP on localhost (the https rule is enforced by the manifest, not the downloader).</summary>
    private sealed class OneFileServer : IAsyncDisposable
    {
        private readonly TcpListener listener = new(IPAddress.Loopback, 0);
        private readonly Task serving;

        public OneFileServer(byte[] body, string status = "200 OK")
        {
            listener.Start();
            serving = Task.Run(async () =>
            {
                using var client = await listener.AcceptTcpClientAsync();
                await using var stream = client.GetStream();
                var buffer = new byte[4096];
                var request = new StringBuilder();
                while (!request.ToString().Contains("\r\n\r\n"))
                    request.Append(Encoding.ASCII.GetString(buffer, 0, await stream.ReadAsync(buffer)));
                await stream.WriteAsync(Encoding.ASCII.GetBytes(
                    $"HTTP/1.1 {status}\r\nContent-Type: application/octet-stream\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n"));
                await stream.WriteAsync(body);
            });
        }

        public string Url => $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/file";

        public async ValueTask DisposeAsync()
        {
            listener.Stop();
            try { await serving; } catch (Exception) { /* the client may close early on purpose */ }
        }
    }
}
