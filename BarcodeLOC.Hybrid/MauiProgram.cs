using BarcodeLOC.Hybrid.Services;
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
				// The camera scanner is its own screen; its result comes back through the main activity.
				events.AddAndroid(android => android.OnActivityResult(
					(_, requestCode, resultCode, data) => AndroidBarcodeScanner.OnActivityResult(requestCode, resultCode, data)));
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
