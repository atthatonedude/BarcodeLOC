using Android.App;
using Android.Content;
using BarcodeLOC.Hybrid.Services;

namespace BarcodeLOC.Hybrid;

/// <summary>Opens <see cref="ScanActivity"/> and hands its result back to the Blazor page.</summary>
public sealed class AndroidBarcodeScanner : IBarcodeScanner
{
    // Must fit in 16 bits (AndroidX activity restriction).
    private const int RequestCode = 0x5CA4;

    private static TaskCompletionSource<string?>? pending;

    public bool IsSupported => true;

    public Task<string?> ScanAsync()
    {
        var activity = Microsoft.Maui.ApplicationModel.Platform.CurrentActivity
            ?? throw new InvalidOperationException("The app is not in the foreground.");

        pending?.TrySetResult(null);
        var request = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        pending = request;
        try
        {
            activity.StartActivityForResult(new Intent(activity, typeof(ScanActivity)), RequestCode);
        }
        catch
        {
            pending = null;
            throw;
        }
        return request.Task;
    }

    /// <summary>Called for every activity result of the main activity (see MauiProgram).</summary>
    internal static void OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        if (requestCode != RequestCode)
            return;

        var request = pending;
        pending = null;
        request?.TrySetResult(resultCode == Result.Ok
            ? data?.GetStringExtra(ScanActivity.ResultExtra) ?? string.Empty
            : null);
    }
}
