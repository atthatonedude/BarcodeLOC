namespace BarcodeLOC.Hybrid;

// Inside the namespace so these Android types win over MAUI types of the same name.
using Android.App;
using Android.App.Job;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Provider;
using Android.Util;
using BarcodeLOC.Hybrid.Updates;
using MauiPlatform = Microsoft.Maui.ApplicationModel.Platform;
using MainThread = Microsoft.Maui.ApplicationModel.MainThread;

/// <summary>
/// Android side of self-updating (the shared logic is in Updates/UpdateManifest.cs and Updates/UpdateService.cs):
/// <list type="bullet">
/// <item>Opening the app checks for a new version (UpdateService). An optional update is offered in a banner;
///       a required one covers the app until it is installed.</item>
/// <item>A background job checks twice a day and downloads new versions. On Android 12 and newer it also installs
///       them without asking, once "Install unknown apps" is allowed for Barcode Creator and the app isn't on screen.</item>
/// </list>
/// Android itself refuses any APK that isn't signed with the same key as the installed app.
/// </summary>
internal static class AndroidUpdater
{
    public const string LogTag = "BarcodeUpdate";
    private const int JobId = 4201;
    private static readonly TimeSpan BackgroundInterval = TimeSpan.FromHours(12);

    /// <summary>The feed built into this APK; null for Debug builds and builds without the update key.</summary>
    public static readonly UpdateFeed? Feed = UpdateFeed.Load(typeof(AndroidUpdater).Assembly);

    public static bool IsEnabled => Feed != null;

    /// <summary>True while the main screen is in front (kept up to date from MauiProgram's lifecycle events).</summary>
    public static bool IsInForeground { get; set; }

    public static long InstalledVersionCode(Context context)
    {
        var info = GetPackageInfo(context);
        return OperatingSystem.IsAndroidVersionAtLeast(28) ? info.LongVersionCode : info.VersionCode;
    }

    public static string InstalledVersionName(Context context) => GetPackageInfo(context).VersionName ?? "?";

    private static PackageInfo GetPackageInfo(Context context) =>
        OperatingSystem.IsAndroidVersionAtLeast(33)
            ? context.PackageManager!.GetPackageInfo(context.PackageName!, PackageManager.PackageInfoFlags.Of(0L))!
            : context.PackageManager!.GetPackageInfo(context.PackageName!, 0)!;

    public static Task<UpdateManifest?> FetchManifestAsync(CancellationToken cancellationToken) =>
        UpdateClient.FetchManifestAsync(Feed ?? throw new InvalidOperationException("Updates are off in this build."), cancellationToken);

    /// <summary>Downloads (or reuses an already downloaded and checked) APK for the release.</summary>
    public static async Task<string> DownloadAsync(Context context, UpdateManifest manifest, IProgress<double>? progress,
                                                   CancellationToken cancellationToken)
    {
        string folder = Path.Combine(context.CacheDir!.AbsolutePath, "updates");
        string path = Path.Combine(folder, $"BarcodeCreator-{manifest.Version}.apk");

        if (await UpdateClient.IsDownloadedAsync(manifest.Android, path, cancellationToken))
        {
            progress?.Report(1);
            return path;
        }

        if (Directory.Exists(folder))
            foreach (string old in Directory.GetFiles(folder))
                UpdateClient.TryDelete(old);

        await UpdateClient.DownloadAsync(manifest.Android, path, progress, cancellationToken);
        return path;
    }

    /// <summary>Whether the user has allowed Barcode Creator to install apps ("Install unknown apps").</summary>
    public static bool CanInstallPackages(Context context) =>
        !OperatingSystem.IsAndroidVersionAtLeast(26) || context.PackageManager!.CanRequestPackageInstalls();

    /// <summary>
    /// Hands the APK to Android's installer. The result arrives in <see cref="InstallResultReceiver"/>; when it
    /// works, Android closes Barcode Creator and replaces it with the new version.
    /// </summary>
    public static void Install(Context context, string apkPath, bool inBackground)
    {
        var installer = context.PackageManager!.PackageInstaller;
        var parameters = new PackageInstaller.SessionParams(PackageInstallMode.FullInstall);
        parameters.SetAppPackageName(context.PackageName);
        if (OperatingSystem.IsAndroidVersionAtLeast(31))
            parameters.SetRequireUserAction((int)PackageInstallUserAction.NotRequired); // no confirmation when Android allows it

        int sessionId = installer.CreateSession(parameters);
        var session = installer.OpenSession(sessionId);
        try
        {
            long length = new FileInfo(apkPath).Length;
            using (var input = File.OpenRead(apkPath))
            using (var output = session.OpenWrite("BarcodeCreator.apk", 0, length))
            {
                input.CopyTo(output);
                session.Fsync(output);
            }

            var intent = new Intent(context, typeof(InstallResultReceiver))
                .PutExtra(InstallResultReceiver.ExtraInBackground, inBackground);
            var flags = PendingIntentFlags.UpdateCurrent;
            if (OperatingSystem.IsAndroidVersionAtLeast(31))
                flags |= PendingIntentFlags.Mutable; // Android adds the result to this intent
            var pending = PendingIntent.GetBroadcast(context, sessionId, intent, flags)!;
            session.Commit(pending.IntentSender!);
        }
        catch
        {
            session.Abandon();
            throw;
        }
        finally
        {
            session.Close();
        }
    }

    /// <summary>Opens the page where the user allows Barcode Creator to install updates.</summary>
    public static void OpenInstallSettings(Context context)
    {
        var intent = OperatingSystem.IsAndroidVersionAtLeast(26)
            ? new Intent(Settings.ActionManageUnknownAppSources, global::Android.Net.Uri.Parse("package:" + context.PackageName))
            : new Intent(Settings.ActionSecuritySettings);
        if (context is not Activity) intent.AddFlags(ActivityFlags.NewTask);
        try
        {
            context.StartActivity(intent);
        }
        catch (ActivityNotFoundException)
        {
            var settings = new Intent(Settings.ActionSettings);
            if (context is not Activity) settings.AddFlags(ActivityFlags.NewTask);
            context.StartActivity(settings);
        }
    }

    /// <summary>Makes sure the background check runs regularly, including after the phone restarts.</summary>
    public static void ScheduleBackgroundChecks(Context context)
    {
        if (!IsEnabled) return;
        try
        {
            var scheduler = (JobScheduler)context.GetSystemService(Context.JobSchedulerService)!;
            if (scheduler.GetPendingJob(JobId) != null) return;

            var job = new JobInfo.Builder(JobId, new ComponentName(context, Java.Lang.Class.FromType(typeof(UpdateJobService))))
                .SetPeriodic((long)BackgroundInterval.TotalMilliseconds)!
                .SetRequiredNetworkType(NetworkType.Any)!
                .SetPersisted(true)!
                .Build()!;
            scheduler.Schedule(job);
        }
        catch (Java.Lang.Exception ex)
        {
            Log.Warn(LogTag, $"Couldn't schedule background update checks: {ex.Message}");
        }
    }

    /// <summary>The background job's work: check, download, and install without asking when Android allows it.</summary>
    public static async Task RunBackgroundCheckAsync(Context context, CancellationToken cancellationToken)
    {
        if (!IsEnabled) return;
        var manifest = await FetchManifestAsync(cancellationToken);
        if (manifest == null || manifest.Check(InstalledVersionCode(context)) == UpdateKind.None) return;

        string apk = await DownloadAsync(context, manifest, null, cancellationToken);
        Log.Info(LogTag, $"Downloaded update {manifest.Version}");

        // Installing closes the app, so never while it's on screen; and before Android 12 installing always needs
        // a tap. In both cases the download is ready for the next time the app is opened.
        if (!OperatingSystem.IsAndroidVersionAtLeast(31) || !CanInstallPackages(context) || IsAppVisible()) return;
        Install(context, apk, inBackground: true);
    }

    private static bool IsAppVisible()
    {
        var info = new ActivityManager.RunningAppProcessInfo();
        ActivityManager.GetMyMemoryState(info);
        return info.Importance <= Importance.Visible;
    }

    /// <summary>A message for the user when Android didn't install the update.</summary>
    public static string DescribeFailure(PackageInstallStatus status, string? message) => status switch
    {
        PackageInstallStatus.FailureAborted => "The update was cancelled.",
        PackageInstallStatus.FailureStorage => "There isn't enough free storage to install the update.",
        PackageInstallStatus.FailureBlocked =>
            "Android blocked the update. On Samsung phones, check that Auto Blocker is off " +
            "(Settings > Security and privacy > Auto Blocker).",
        PackageInstallStatus.FailureConflict or PackageInstallStatus.FailureIncompatible =>
            "Android refused the update because it isn't signed with the same key as the installed app. " +
            "Uninstall Barcode Creator and install the new version by hand once (see RELEASING.md).",
        _ => $"The update couldn't be installed. {message}".Trim(),
    };
}

/// <summary>Connects <see cref="UpdateService"/> to Android.</summary>
internal sealed class AndroidUpdatePlatform : IUpdatePlatform
{
    private static Context Context => MauiPlatform.AppContext;

    public bool IsEnabled => AndroidUpdater.IsEnabled;
    public long InstalledVersionCode => AndroidUpdater.InstalledVersionCode(Context);
    public string InstalledVersion => AndroidUpdater.InstalledVersionName(Context);
    public bool CanInstall => AndroidUpdater.CanInstallPackages(Context);

    public Task<UpdateManifest?> FetchAsync(CancellationToken cancellationToken) => AndroidUpdater.FetchManifestAsync(cancellationToken);

    public Task<string> DownloadAsync(UpdateManifest manifest, IProgress<double> progress, CancellationToken cancellationToken) =>
        AndroidUpdater.DownloadAsync(Context, manifest, progress, cancellationToken);

    public void Install(string path) => AndroidUpdater.Install(Context, path, inBackground: false);

    public void OpenInstallSettings() => AndroidUpdater.OpenInstallSettings(MauiPlatform.CurrentActivity ?? Context);

    public void CloseApp() => MauiPlatform.CurrentActivity?.FinishAndRemoveTask();
}

/// <summary>Runs <see cref="AndroidUpdater.RunBackgroundCheckAsync"/> on Android's job scheduler.</summary>
[Service(Name = "com.barcodeloc.hybrid.UpdateJobService", Permission = "android.permission.BIND_JOB_SERVICE", Exported = true)]
public class UpdateJobService : JobService
{
    private CancellationTokenSource? cancel;

    public override bool OnStartJob(JobParameters? parameters)
    {
        cancel = new CancellationTokenSource();
        var token = cancel.Token;
        Task.Run(async () =>
        {
            try
            {
                await AndroidUpdater.RunBackgroundCheckAsync(this, token);
            }
            catch (Exception ex)
            {
                Log.Info(AndroidUpdater.LogTag, $"Background update check failed: {ex.Message}");
            }
            finally
            {
                if (!token.IsCancellationRequested) JobFinished(parameters, false);
            }
        });
        return true; // still working; JobFinished is called when done
    }

    public override bool OnStopJob(JobParameters? parameters)
    {
        cancel?.Cancel();
        return true; // try again later
    }
}

/// <summary>Receives the result of an install started by <see cref="AndroidUpdater.Install"/>.</summary>
[BroadcastReceiver(Exported = false)]
public class InstallResultReceiver : BroadcastReceiver
{
    public const string ExtraInBackground = "com.barcodeloc.hybrid.IN_BACKGROUND";

    public override void OnReceive(Context? context, Intent? intent)
    {
        if (context == null || intent == null) return;
        var status = (PackageInstallStatus)intent.GetIntExtra(PackageInstaller.ExtraStatus, (int)PackageInstallStatus.Failure);
        string? message = intent.GetStringExtra(PackageInstaller.ExtraStatusMessage);
        int sessionId = intent.GetIntExtra(PackageInstaller.ExtraSessionId, -1);
        bool inBackground = intent.GetBooleanExtra(ExtraInBackground, false);
        Log.Info(AndroidUpdater.LogTag, $"Install result: {status} {message}");

        if (status == PackageInstallStatus.PendingUserAction)
        {
            // Android wants the user to confirm ("Do you want to update this app?").
            if (!inBackground && AndroidUpdater.IsInForeground && MauiPlatform.CurrentActivity is { } activity &&
                GetConfirmIntent(intent) is { } confirm)
            {
                activity.StartActivity(confirm);
                return;
            }
            // Nobody is looking: drop this attempt. The app offers the update again when it is next opened.
            try { context.PackageManager!.PackageInstaller.AbandonSession(sessionId); }
            catch (Java.Lang.SecurityException) { }
            if (!inBackground) ReportFailure("The update was interrupted. Tap Try again to install it.");
            return;
        }

        // On success Android has already closed the app to replace it, so there is nothing to do.
        if (status != PackageInstallStatus.Success && !inBackground)
            ReportFailure(AndroidUpdater.DescribeFailure(status, message));
    }

    private static void ReportFailure(string text) =>
        MainThread.BeginInvokeOnMainThread(() =>
            (IPlatformApplication.Current?.Services.GetService(typeof(UpdateService)) as UpdateService)?.OnInstallFailed(text));

    private static Intent? GetConfirmIntent(Intent intent) =>
        OperatingSystem.IsAndroidVersionAtLeast(33)
            ? intent.GetParcelableExtra(Intent.ExtraIntent, Java.Lang.Class.FromType(typeof(Intent))) as Intent
            : intent.GetParcelableExtra(Intent.ExtraIntent) as Intent;
}
