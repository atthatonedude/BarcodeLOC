using BarcodeLOC.Hybrid.Updates;

namespace BarcodeLOC.Hybrid.Tests;

public class UpdateServiceTests
{
    private readonly FakePlatform platform = new();
    private readonly FakePreferences preferences = new();
    private readonly FakeClock clock = new();
    private readonly UpdateService updates;

    public UpdateServiceTests() => updates = new UpdateService(platform, preferences, clock);

    private static UpdateManifest Release(string version, string minimum = "0.0.0") => new(
        version, AppVersion.ToCode(minimum), "What changed", DateTimeOffset.UtcNow,
        new UpdatePackage($"https://example.com/BarcodeCreator-{version}.apk", new string('a', 64), 1000));

    [Fact]
    public async Task Up_to_date_shows_nothing()
    {
        platform.Latest = Release("1.0.0");
        await updates.OnAppResumedAsync();

        Assert.Equal(UpdatePhase.Idle, updates.Phase);
        Assert.False(updates.ShowOffer);
        Assert.False(updates.ShowPanel);
        Assert.Null(updates.CheckMessage); // an automatic check says nothing
    }

    [Fact]
    public async Task Check_for_updates_says_when_the_app_is_up_to_date()
    {
        await updates.CheckNowAsync();
        Assert.Equal("Barcode Creator is up to date (version 1.0.0).", updates.CheckMessage);
    }

    [Fact]
    public async Task An_optional_update_is_offered_and_installed_when_the_user_taps_Update()
    {
        platform.Latest = Release("1.1.0");
        await updates.OnAppResumedAsync();

        Assert.True(updates.ShowOffer);
        Assert.False(updates.ShowPanel);
        Assert.Empty(platform.Downloads); // nothing is downloaded until the user says so

        await updates.StartAsync();

        Assert.Equal(UpdatePhase.Installing, updates.Phase);
        Assert.True(updates.ShowPanel);
        Assert.False(updates.ShowOffer);
        Assert.Equal(["BarcodeCreator-1.1.0.apk"], platform.Installed);
    }

    [Fact]
    public async Task Later_hides_the_offer_until_the_user_checks_again()
    {
        platform.Latest = Release("1.1.0");
        await updates.OnAppResumedAsync();

        updates.Postpone();
        Assert.False(updates.ShowOffer);

        clock.Advance(UpdateService.CheckInterval);
        await updates.OnAppResumedAsync(); // a later automatic check doesn't bring it back...
        Assert.False(updates.ShowOffer);

        await updates.CheckNowAsync();     // ...but "Check for updates" does
        Assert.True(updates.ShowOffer);
    }

    [Fact]
    public async Task A_newer_release_is_offered_even_after_putting_off_the_previous_one()
    {
        platform.Latest = Release("1.1.0");
        await updates.OnAppResumedAsync();
        updates.Postpone();

        platform.Latest = Release("1.2.0");
        clock.Advance(UpdateService.CheckInterval);
        await updates.OnAppResumedAsync();

        Assert.True(updates.ShowOffer);
        Assert.Equal("1.2.0", updates.Release!.Version);
    }

    [Fact]
    public async Task A_required_update_starts_at_once_and_cannot_be_put_off()
    {
        platform.Latest = Release("1.2.0", minimum: "1.2.0");
        await updates.OnAppResumedAsync();

        Assert.True(updates.IsRequired);
        Assert.True(updates.ShowPanel);
        Assert.Equal(UpdatePhase.Installing, updates.Phase);

        platform.InstallFails = true;
        updates.OnInstallFailed("The update was cancelled.");
        updates.Postpone();
        updates.CancelDownload();
        Assert.True(updates.ShowPanel); // still covering the app
        Assert.Equal(UpdatePhase.Failed, updates.Phase);
    }

    [Fact]
    public async Task Installing_needs_permission_first_and_carries_on_when_the_user_comes_back()
    {
        platform.CanInstall = false;
        platform.Latest = Release("1.1.0");
        await updates.OnAppResumedAsync();
        await updates.StartAsync();

        Assert.Equal(UpdatePhase.NeedsPermission, updates.Phase);
        updates.AllowInstalls();
        Assert.Equal(1, platform.SettingsOpened);

        platform.CanInstall = true; // the user turned on "Allow from this source"
        await updates.OnAppResumedAsync();

        Assert.Equal(UpdatePhase.Installing, updates.Phase);
        Assert.Single(platform.Installed);
    }

    [Fact]
    public async Task A_failed_download_can_be_tried_again()
    {
        platform.Latest = Release("1.1.0");
        platform.DownloadError = new UpdateException("The download's fingerprint doesn't match the release, so it was discarded.");
        await updates.OnAppResumedAsync();
        await updates.StartAsync();

        Assert.Equal(UpdatePhase.Failed, updates.Phase);
        Assert.Contains("fingerprint", updates.Error);
        Assert.True(updates.ShowPanel);

        platform.DownloadError = null;
        int fetches = platform.Fetches;
        await updates.RetryAsync();

        Assert.Equal(fetches + 1, platform.Fetches); // fetched again, in case the release was replaced
        Assert.Equal(UpdatePhase.Installing, updates.Phase);
    }

    [Fact]
    public async Task Try_again_while_offline_says_why()
    {
        platform.Latest = Release("1.1.0");
        await updates.OnAppResumedAsync();
        platform.DownloadError = new HttpRequestException("offline");
        await updates.StartAsync();

        platform.FetchError = new HttpRequestException("offline");
        await updates.RetryAsync();

        Assert.Equal(UpdatePhase.Failed, updates.Phase);
        Assert.Contains("Couldn't reach the update server", updates.Error);
    }

    [Fact]
    public async Task An_install_Android_refused_is_reported()
    {
        platform.Latest = Release("1.1.0");
        await updates.OnAppResumedAsync();
        await updates.StartAsync();

        updates.OnInstallFailed("Android blocked the update.");

        Assert.Equal(UpdatePhase.Failed, updates.Phase);
        Assert.Equal("Android blocked the update.", updates.Error);
    }

    [Fact]
    public async Task Cancelling_a_download_puts_the_update_off()
    {
        platform.Latest = Release("1.1.0");
        platform.HoldDownloads = true;
        await updates.OnAppResumedAsync();
        var start = updates.StartAsync();
        Assert.Equal(UpdatePhase.Downloading, updates.Phase);

        updates.CancelDownload();
        await start;

        Assert.False(updates.ShowPanel);
        Assert.False(updates.ShowOffer);
        Assert.Empty(platform.Installed);
    }

    [Fact]
    public async Task Opening_the_app_checks_at_most_every_few_hours()
    {
        await updates.OnAppResumedAsync();
        await updates.OnAppResumedAsync();
        clock.Advance(UpdateService.CheckInterval - TimeSpan.FromMinutes(1));
        await updates.OnAppResumedAsync();
        Assert.Equal(1, platform.Fetches);

        clock.Advance(TimeSpan.FromMinutes(1));
        await updates.OnAppResumedAsync();
        Assert.Equal(2, platform.Fetches);

        // The time of the last check is kept, so restarting the app doesn't check again straight away.
        var restarted = new UpdateService(platform, preferences, clock);
        await restarted.OnAppResumedAsync();
        Assert.Equal(2, platform.Fetches);
    }

    [Fact]
    public async Task A_failed_automatic_check_is_quiet_and_tried_again_next_time()
    {
        platform.FetchError = new HttpRequestException("offline");
        await updates.OnAppResumedAsync();

        Assert.Equal(UpdatePhase.Idle, updates.Phase);
        Assert.Null(updates.CheckMessage);

        platform.FetchError = null;
        await updates.OnAppResumedAsync(); // no successful check yet, so it checks again
        Assert.Equal(2, platform.Fetches);
    }

    [Fact]
    public async Task A_failed_check_the_user_asked_for_says_why()
    {
        platform.FetchError = new HttpRequestException("offline");
        await updates.CheckNowAsync();
        Assert.Equal("Couldn't reach the update server. Check the internet connection and try again.", updates.CheckMessage);
    }

    [Fact]
    public async Task Builds_without_updates_never_check()
    {
        platform.Enabled = false;
        await updates.OnAppResumedAsync();
        await updates.CheckNowAsync();
        Assert.Equal(0, platform.Fetches);
        Assert.False(updates.IsEnabled);
    }

    private sealed class FakePlatform : IUpdatePlatform
    {
        public bool Enabled = true;
        public UpdateManifest? Latest;
        public Exception? FetchError, DownloadError;
        public bool HoldDownloads, InstallFails;
        public int Fetches, SettingsOpened;
        public readonly List<string> Downloads = [], Installed = [];

        public bool IsEnabled => Enabled;
        public long InstalledVersionCode => AppVersion.ToCode("1.0.0");
        public string InstalledVersion => "1.0.0";
        public bool CanInstall { get; set; } = true;

        public Task<UpdateManifest?> FetchAsync(CancellationToken cancellationToken)
        {
            Fetches++;
            return FetchError is null ? Task.FromResult(Latest) : Task.FromException<UpdateManifest?>(FetchError);
        }

        public async Task<string> DownloadAsync(UpdateManifest manifest, IProgress<double> progress, CancellationToken cancellationToken)
        {
            string name = $"BarcodeCreator-{manifest.Version}.apk";
            Downloads.Add(name);
            if (HoldDownloads) await Task.Delay(Timeout.Infinite, cancellationToken);
            if (DownloadError is not null) throw DownloadError;
            progress.Report(1);
            return name;
        }

        public void Install(string path) => Installed.Add(path);
        public void OpenInstallSettings() => SettingsOpened++;
        public void CloseApp() { }
    }

    private sealed class FakeClock : TimeProvider
    {
        private DateTimeOffset now = new(2026, 12, 15, 8, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => now;
        public void Advance(TimeSpan by) => now += by;
    }
}
