using Microsoft.Maui.Storage;

namespace BarcodeLOC.Hybrid.Updates;

/// <summary>What the device can do about updates. Android implements it (Platforms/Android/AndroidUpdater.cs).</summary>
public interface IUpdatePlatform
{
    /// <summary>False when this build has no update key (Debug builds) or the platform has no updater (Windows).</summary>
    bool IsEnabled { get; }

    long InstalledVersionCode { get; }
    string InstalledVersion { get; }

    /// <summary>The newest release, or null when nothing has been published yet.</summary>
    Task<UpdateManifest?> FetchAsync(CancellationToken cancellationToken);

    /// <summary>Whether Android lets this app install updates ("Install unknown apps" for Barcode Creator).</summary>
    bool CanInstall { get; }

    /// <summary>Opens the settings page where the user allows the app to install updates.</summary>
    void OpenInstallSettings();

    /// <summary>Downloads (or reuses an already downloaded and checked) APK; returns its path.</summary>
    Task<string> DownloadAsync(UpdateManifest manifest, IProgress<double> progress, CancellationToken cancellationToken);

    /// <summary>Hands the APK to the system installer. On failure the platform calls <see cref="UpdateService.OnInstallFailed"/>.</summary>
    void Install(string path);

    void CloseApp();
}

/// <summary>A build without updates (Debug builds, Windows).</summary>
public sealed class NoUpdatePlatform(string installedVersion) : IUpdatePlatform
{
    public bool IsEnabled => false;
    public long InstalledVersionCode => 0;
    public string InstalledVersion => installedVersion;
    public bool CanInstall => false;
    public Task<UpdateManifest?> FetchAsync(CancellationToken cancellationToken) => Task.FromResult<UpdateManifest?>(null);
    public void OpenInstallSettings() { }
    public Task<string> DownloadAsync(UpdateManifest manifest, IProgress<double> progress, CancellationToken cancellationToken) =>
        throw new NotSupportedException();
    public void Install(string path) => throw new NotSupportedException();
    public void CloseApp() { }
}

public enum UpdatePhase
{
    /// <summary>Nothing to do: up to date, or not checked yet.</summary>
    Idle,
    Checking,
    /// <summary>A newer version was found and can be installed.</summary>
    Available,
    /// <summary>The user must first allow the app to install updates.</summary>
    NeedsPermission,
    Downloading,
    /// <summary>Handed to Android; the app closes when the new version is installed.</summary>
    Installing,
    Failed,
}

/// <summary>
/// Finds, offers and installs new versions. The page shows its state (Components/UpdatePanel.razor):
/// an optional update is offered in a banner the user can put off; a required one, or one the user started,
/// covers the app until it is done.
/// </summary>
public sealed class UpdateService(IUpdatePlatform platform, IPreferences preferences, TimeProvider? time = null)
{
    /// <summary>Opening the app checks again once this long has passed since the last successful check.</summary>
    public static readonly TimeSpan CheckInterval = TimeSpan.FromHours(6);

    public const string PreferencesName = "updates";
    private const string LastCheckKey = "lastCheck";

    private readonly TimeProvider clock = time ?? TimeProvider.System;
    private CancellationTokenSource? downloadCancel;
    private string? postponedVersion;

    /// <summary>Raised whenever anything shown on screen changes.</summary>
    public event Action? Changed;

    public bool IsEnabled => platform.IsEnabled;
    public string InstalledVersion => platform.InstalledVersion;

    public UpdatePhase Phase { get; private set; }

    /// <summary>The newer release found by the last check, if any.</summary>
    public UpdateManifest? Release { get; private set; }

    /// <summary>The user chose to update now (or the update is required).</summary>
    public bool UserStarted { get; private set; }

    /// <summary>Download progress, 0 to 1.</summary>
    public double Progress { get; private set; }

    /// <summary>Why the last attempt failed (Phase is Failed).</summary>
    public string? Error { get; private set; }

    /// <summary>The outcome of a check the user asked for, such as "Barcode Creator is up to date."</summary>
    public string? CheckMessage { get; private set; }

    public bool IsRequired => Release is not null && Release.Check(platform.InstalledVersionCode) == UpdateKind.Required;

    /// <summary>Show the banner offering an optional update.</summary>
    public bool ShowOffer => Phase == UpdatePhase.Available && !IsRequired && !UserStarted && Release!.Version != postponedVersion;

    /// <summary>Cover the app with the update panel.</summary>
    public bool ShowPanel => Release is not null && (IsRequired || UserStarted) && Phase != UpdatePhase.Idle && Phase != UpdatePhase.Checking;

    private bool Busy => Phase is UpdatePhase.Checking or UpdatePhase.Downloading or UpdatePhase.Installing;

    /// <summary>Called when the app is opened or comes back to the front: checks if it's time, and carries on a started update.</summary>
    public async Task OnAppResumedAsync()
    {
        if (!IsEnabled || Busy) return;

        // Back from the "Install unknown apps" settings page.
        if (Phase == UpdatePhase.NeedsPermission && platform.CanInstall)
        {
            await StartAsync();
            return;
        }

        if (clock.GetUtcNow() - LastCheck < CheckInterval)
            return;
        await CheckAsync(userAsked: false);
    }

    /// <summary>The "Check for updates" button: always checks, and says what it found.</summary>
    public Task CheckNowAsync()
    {
        postponedVersion = null; // asking again brings back an update put off earlier
        return CheckAsync(userAsked: true);
    }

    private async Task CheckAsync(bool userAsked)
    {
        if (!IsEnabled || Busy) return;
        Phase = UpdatePhase.Checking;
        CheckMessage = userAsked ? "Checking for updates…" : null;
        Notify();

        UpdateManifest? found;
        try
        {
            found = await platform.FetchAsync(CancellationToken.None);
            LastCheck = clock.GetUtcNow();
        }
        catch (Exception ex)
        {
            if (UserStarted && Release is not null)
            {
                Fail(UpdateClient.Describe(ex)); // "Try again" on the update panel: say why it didn't work
                return;
            }
            // Offline, or GitHub can't be reached: carry on with what was known. Only a check the user asked for says so.
            Phase = Release is null ? UpdatePhase.Idle : UpdatePhase.Available;
            CheckMessage = userAsked ? UpdateClient.Describe(ex) : null;
            Notify();
            return;
        }

        Release = found is not null && found.Check(platform.InstalledVersionCode) != UpdateKind.None ? found : null;
        if (Release is null)
        {
            Phase = UpdatePhase.Idle;
            UserStarted = false;
            CheckMessage = userAsked ? $"Barcode Creator is up to date (version {InstalledVersion})." : null;
            Notify();
            return;
        }

        Phase = UpdatePhase.Available;
        CheckMessage = null;
        Notify();
        if (IsRequired || UserStarted)
            await StartAsync();
    }

    /// <summary>The user tapped Update (or Try again): download and install.</summary>
    public async Task StartAsync()
    {
        if (Release is null || Phase is UpdatePhase.Downloading or UpdatePhase.Installing) return;
        UserStarted = true;
        Error = null;

        if (!platform.CanInstall)
        {
            Phase = UpdatePhase.NeedsPermission;
            Notify();
            return;
        }

        var release = Release;
        Phase = UpdatePhase.Downloading;
        Progress = 0;
        downloadCancel = new CancellationTokenSource();
        Notify();
        try
        {
            string apk = await platform.DownloadAsync(release, new Progress<double>(OnProgress), downloadCancel.Token);
            Phase = UpdatePhase.Installing;
            Notify();
            platform.Install(apk); // success closes the app; a failure comes back through OnInstallFailed
        }
        catch (OperationCanceledException) when (downloadCancel.IsCancellationRequested)
        {
            Postpone();
        }
        catch (Exception ex)
        {
            Fail(UpdateClient.Describe(ex));
        }
    }

    /// <summary>Try again after a failure: fetches the release again in case it was replaced, then installs.</summary>
    public Task RetryAsync()
    {
        UserStarted = true;
        Phase = Release is null ? UpdatePhase.Idle : UpdatePhase.Available;
        return CheckAsync(userAsked: false);
    }

    /// <summary>Opens Android's "Install unknown apps" page; <see cref="OnAppResumedAsync"/> carries on when the user is back.</summary>
    public void AllowInstalls() => platform.OpenInstallSettings();

    /// <summary>"Later": hides an optional update until the next version or the next "Check for updates".</summary>
    public void Postpone()
    {
        if (IsRequired) return;
        downloadCancel?.Cancel();
        postponedVersion = Release?.Version;
        UserStarted = false;
        Error = null;
        if (Release is not null) Phase = UpdatePhase.Available;
        Notify();
    }

    /// <summary>Stops a download in progress (optional updates only).</summary>
    public void CancelDownload()
    {
        if (!IsRequired) downloadCancel?.Cancel();
    }

    /// <summary>Called by the platform when Android didn't install the update (including when the user said no).</summary>
    public void OnInstallFailed(string message)
    {
        if (Phase != UpdatePhase.Installing) return;
        Fail(message);
    }

    /// <summary>"Close app", offered while a required update can't be installed.</summary>
    public void CloseApp() => platform.CloseApp();

    /// <summary>Hides the result of a "Check for updates".</summary>
    public void ClearCheckMessage()
    {
        if (CheckMessage is null || Phase == UpdatePhase.Checking) return;
        CheckMessage = null;
        Notify();
    }

    private void Fail(string message)
    {
        Phase = UpdatePhase.Failed;
        Error = message;
        Notify();
    }

    private void OnProgress(double value)
    {
        if (Phase != UpdatePhase.Downloading) return;
        Progress = value;
        Notify();
    }

    private DateTimeOffset LastCheck
    {
        get => DateTimeOffset.FromUnixTimeSeconds(preferences.Get(LastCheckKey, 0L, PreferencesName));
        set => preferences.Set(LastCheckKey, value.ToUnixTimeSeconds(), PreferencesName);
    }

    private void Notify() => Changed?.Invoke();
}
