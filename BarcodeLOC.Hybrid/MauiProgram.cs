using BarcodeLOC.Hybrid.Services;
using BarcodeLOC.Hybrid.Updates;
using Microsoft.Extensions.Logging;
using Microsoft.Maui.LifecycleEvents;

namespace BarcodeLOC.Hybrid;

public static class MauiProgram
{
	public static MauiApp CreateMauiApp()
	{
		var builder = MauiApp.CreateBuilder();
		builder
			.UseMauiApp<App>()
			.ConfigureLifecycleEvents(events =>
			{
#if ANDROID
				events.AddAndroid(android => android
					// The camera scanner is its own screen; its result comes back through the main activity.
					.OnActivityResult((_, requestCode, resultCode, data) =>
						AndroidBarcodeScanner.OnActivityResult(requestCode, resultCode, data))
					// Updates: keep the twice-daily background check scheduled, and check when the app comes to the front.
					.OnCreate((activity, _) => AndroidUpdater.ScheduleBackgroundChecks(activity))
					.OnResume(activity =>
					{
						AndroidUpdater.IsInForeground = true;
						if (IPlatformApplication.Current?.Services.GetService(typeof(UpdateService)) is UpdateService updates)
							_ = updates.OnAppResumedAsync();
					})
					.OnPause(_ => AndroidUpdater.IsInForeground = false));
#endif
			});

		builder.Services.AddMauiBlazorWebView();

		builder.Services.AddSingleton<IWildcardStore>(new WildcardStore(Preferences.Default, LegacyWildcardFile()));
		builder.Services.AddSingleton<IKitPrefixStore>(new KitPrefixStore(Preferences.Default));
#if ANDROID
		builder.Services.AddSingleton<IBarcodeScanner, AndroidBarcodeScanner>();
#else
		builder.Services.AddSingleton<IBarcodeScanner, NoBarcodeScanner>();
#endif
		builder.Services.AddSingleton<BackButton>();
#if ANDROID
		builder.Services.AddSingleton<IUpdatePlatform, AndroidUpdatePlatform>();
#else
		builder.Services.AddSingleton<IUpdatePlatform>(new NoUpdatePlatform(AppInfo.Current.VersionString));
#endif
		builder.Services.AddSingleton(sp => new UpdateService(sp.GetRequiredService<IUpdatePlatform>(), Preferences.Default));
		builder.Services.AddSingleton(new AppDetails(AppInfo.Current.VersionString));

#if DEBUG
		builder.Services.AddBlazorWebViewDeveloperTools();
		builder.Logging.AddDebug();
#endif

		return builder.Build();
	}

	/// <summary>Where the original Windows app kept the wildcards; imported once on first run.</summary>
	private static string? LegacyWildcardFile()
	{
#if WINDOWS
		return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BarcodeLOC", "wildcards.json");
#else
		return null;
#endif
	}
}
