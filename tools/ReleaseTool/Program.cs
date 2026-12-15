using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BarcodeLOC.Hybrid.Updates;

// Release helper (see RELEASING.md). Commands:
//
//   keygen   --private <file> --public <file>
//       Creates the update-signing key pair (ECDSA P-256). Run once, by tools/setup-release-keys.ps1.
//       The private key goes in the GitHub secret UPDATE_SIGNING_KEY; the public key is committed as
//       update-public-key.pem and built into the app.
//
//   public-key --private <file> --public <file>
//       Re-creates the public key file from the private key (if update-public-key.pem was lost).
//
//   manifest --version X.Y.Z --minimum-version-code N --apk <file> --apk-url <url>
//            --private-key-env VAR --public-key <file> --out <file> [--notes-file <file>]
//       Writes the signed update.json for a release, then reads it back with the committed public key to
//       prove the app will accept it.
//
//   read --file <update.json>
//       Prints version, versionCode and minimumVersionCode of a published update file as name=value lines.
//
//   version-code X.Y.Z
//       Prints the whole-number version code (1.2.3 -> 1002003).

try
{
    if (args.Length == 0) return Usage();
    var options = ParseOptions(args.Skip(1).ToArray());
    switch (args[0])
    {
        case "keygen": return KeyGen(options);
        case "public-key": return PublicKey(options);
        case "manifest": return await Manifest(options);
        case "read": return Read(options);
        case "version-code":
            Console.WriteLine(AppVersion.ToCode(args.ElementAtOrDefault(1) ?? string.Empty));
            return 0;
        default: return Usage();
    }
}
catch (Exception ex) when (ex is UpdateException or FormatException or ArgumentException or IOException
                           or CryptographicException or JsonException or KeyNotFoundException)
{
    Console.Error.WriteLine($"error: {ex.Message}");
    return 1;
}

static int Usage()
{
    Console.Error.WriteLine("usage: ReleaseTool keygen | public-key | manifest | read | version-code  (see Program.cs)");
    return 2;
}

static Dictionary<string, string> ParseOptions(string[] args)
{
    var options = new Dictionary<string, string>(StringComparer.Ordinal);
    for (int i = 0; i < args.Length; i++)
    {
        if (!args[i].StartsWith("--", StringComparison.Ordinal))
        {
            if (i == 0) continue; // positional value of a command such as version-code
            throw new ArgumentException($"Unexpected argument '{args[i]}'.");
        }
        if (i + 1 >= args.Length) throw new ArgumentException($"{args[i]} needs a value.");
        options[args[i][2..]] = args[++i];
    }
    return options;
}

static string Required(Dictionary<string, string> options, string name) =>
    options.TryGetValue(name, out var value) && value.Length > 0 ? value : throw new ArgumentException($"--{name} is required.");

static int KeyGen(Dictionary<string, string> options)
{
    string privatePath = Required(options, "private");
    string publicPath = Required(options, "public");
    if (File.Exists(privatePath))
        throw new IOException($"{privatePath} already exists. It is not replaced: installed apps only accept updates signed with it.");

    using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(privatePath))!);
    File.WriteAllText(privatePath, key.ExportPkcs8PrivateKeyPem() + "\n");
    File.WriteAllText(publicPath, key.ExportSubjectPublicKeyInfoPem() + "\n");
    Console.WriteLine($"Private key (keep secret, back up): {Path.GetFullPath(privatePath)}");
    Console.WriteLine($"Public key (commit to the repository): {Path.GetFullPath(publicPath)}");
    return 0;
}

static int PublicKey(Dictionary<string, string> options)
{
    using var key = ECDsa.Create();
    key.ImportFromPem(File.ReadAllText(Required(options, "private")));
    string publicPath = Required(options, "public");
    File.WriteAllText(publicPath, key.ExportSubjectPublicKeyInfoPem() + "\n");
    Console.WriteLine($"Public key (commit to the repository): {Path.GetFullPath(publicPath)}");
    return 0;
}

static async Task<int> Manifest(Dictionary<string, string> options)
{
    string version = Required(options, "version");
    long minimum = long.Parse(Required(options, "minimum-version-code"));
    string keyVariable = Required(options, "private-key-env");
    string publicKey = File.ReadAllText(Required(options, "public-key")).Trim();
    string output = Required(options, "out");
    string notes = options.TryGetValue("notes-file", out var notesFile) ? File.ReadAllText(notesFile).Trim() : string.Empty;

    string apk = Required(options, "apk");
    string url = Required(options, "apk-url");
    UpdatePackage package;
    await using (var stream = File.OpenRead(apk))
        package = new UpdatePackage(url, Convert.ToHexStringLower(await SHA256.HashDataAsync(stream)), stream.Length);

    var manifest = new UpdateManifest(version, minimum, notes, DateTimeOffset.UtcNow, package);

    string privateKey = Environment.GetEnvironmentVariable(keyVariable) ?? string.Empty;
    if (!privateKey.Contains("PRIVATE KEY", StringComparison.Ordinal))
        throw new ArgumentException($"Environment variable {keyVariable} does not hold a PEM private key (is the UPDATE_SIGNING_KEY secret set?).");

    string signed;
    using (var key = ECDsa.Create())
    {
        key.ImportFromPem(privateKey);
        signed = manifest.ToSignedFile(key);
    }

    // Prove the app will accept it: the secret must match the public key committed in the repository.
    try
    {
        UpdateManifest.FromSignedFile(signed, publicKey);
    }
    catch (UpdateException)
    {
        throw new UpdateException("The UPDATE_SIGNING_KEY secret does not match update-public-key.pem in the repository, " +
                                  "so phones would reject this release. Put the matching private key in the secret.");
    }

    File.WriteAllText(output, signed, new UTF8Encoding(false));
    Console.WriteLine($"Wrote {output}: version {manifest.Version} ({manifest.VersionCode}), minimum {manifest.MinimumVersionCode}");
    return 0;
}

static int Read(Dictionary<string, string> options)
{
    // The published file is read without a signature check: this only looks up the previous release's numbers.
    using var envelope = JsonDocument.Parse(File.ReadAllText(Required(options, "file")));
    var manifest = UpdateManifest.FromJson(envelope.RootElement.GetProperty("manifest").GetString()!);
    Console.WriteLine($"version={manifest.Version}");
    Console.WriteLine($"versionCode={manifest.VersionCode}");
    Console.WriteLine($"minimumVersionCode={manifest.MinimumVersionCode}");
    return 0;
}
