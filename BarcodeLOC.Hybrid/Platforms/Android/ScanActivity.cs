namespace BarcodeLOC.Hybrid;

// Inside the namespace so these Android types win over the MAUI types of the same name (View, Button, Paint, Image...).
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using Android.Hardware.Camera2;
using Android.Hardware.Camera2.Params;
using Android.Media;
using Android.OS;
using Android.Util;
using Android.Views;
using Android.Widget;
using Color = Android.Graphics.Color;
using Size = Android.Util.Size;

/// <summary>
/// Full-screen camera scanner (a native Android screen shown over the Blazor UI).
/// Everything runs on the phone: frames come from the built-in camera (Camera2) and are decoded
/// by ZXing.Net, which is compiled into the app. Nothing is sent anywhere — the app does not
/// have internet permission. Returns the scanned text in <see cref="ResultExtra"/>.
/// </summary>
[Activity(Label = "Scan barcode",
          Theme = "@android:style/Theme.Material.NoActionBar.Fullscreen",
          ScreenOrientation = ScreenOrientation.Portrait)]
public class ScanActivity : Activity, TextureView.ISurfaceTextureListener
{
    public const string ResultExtra = "barcode";
    private const int CameraPermissionRequest = 1;

    private TextureView preview = null!;
    private HandlerThread? cameraThread;
    private Handler? cameraHandler;
    private CameraDevice? camera;
    private CameraCaptureSession? session;
    private ImageReader? imageReader;
    private Size? frameSize;
    private bool cameraOpening;
    private volatile bool done;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);

        var root = new FrameLayout(this);
        root.SetBackgroundColor(Color.Black);

        preview = new TextureView(this) { SurfaceTextureListener = this };
        root.AddView(preview, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
        root.AddView(new ScanGuideView(this), new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));

        var hint = new TextView(this) { Text = "Point the camera at a barcode", TextSize = 18, Gravity = GravityFlags.Center };
        hint.SetTextColor(Color.White);
        hint.SetShadowLayer(4, 0, 0, Color.Black);
        var hintLp = new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent,
                                                  GravityFlags.Top | GravityFlags.CenterHorizontal);
        hintLp.TopMargin = Dp(72);
        root.AddView(hint, hintLp);

        var cancel = new Button(this) { Text = "Cancel" };
        cancel.Click += (_, _) => Close(null);
        var cancelLp = new FrameLayout.LayoutParams(Dp(160), ViewGroup.LayoutParams.WrapContent,
                                                    GravityFlags.Bottom | GravityFlags.CenterHorizontal);
        cancelLp.BottomMargin = Dp(64); // clear of the navigation bar
        root.AddView(cancel, cancelLp);

        SetContentView(root);
    }

    protected override void OnResume()
    {
        base.OnResume();
        if (done) return;
        StartCameraThread();

        if (CheckSelfPermission(global::Android.Manifest.Permission.Camera) != Permission.Granted)
            RequestPermissions(new[] { global::Android.Manifest.Permission.Camera }, CameraPermissionRequest);
        else if (preview.IsAvailable)
            OpenCamera();
    }

    protected override void OnPause()
    {
        CloseCamera();
        StopCameraThread();
        base.OnPause();
    }

    public override void OnRequestPermissionsResult(int requestCode, string[] permissions, Permission[] grantResults)
    {
        base.OnRequestPermissionsResult(requestCode, permissions, grantResults);
        if (requestCode != CameraPermissionRequest) return;

        if (grantResults.Length > 0 && grantResults[0] == Permission.Granted)
        {
            if (preview.IsAvailable) OpenCamera();
        }
        else
        {
            Fail("Camera permission is needed to scan barcodes. You can still type the value in.");
        }
    }

    // ---------------- Camera setup ----------------

    private void OpenCamera()
    {
        if (camera != null || cameraOpening || done || cameraHandler == null) return;

        try
        {
            var manager = (CameraManager)GetSystemService(CameraService)!;
            string? cameraId = null;
            StreamConfigurationMap? map = null;
            foreach (string id in manager.GetCameraIdList())
            {
                var info = manager.GetCameraCharacteristics(id);
                if ((info.Get(CameraCharacteristics.LensFacing!) as Java.Lang.Integer)?.IntValue() == (int)LensFacing.Back)
                {
                    cameraId = id;
                    map = info.Get(CameraCharacteristics.ScalerStreamConfigurationMap!) as StreamConfigurationMap;
                    break;
                }
            }
            if (cameraId == null || map == null)
            {
                Fail("No back camera was found on this phone.");
                return;
            }

            frameSize = ChooseFrameSize(map.GetOutputSizes((int)ImageFormatType.Yuv420888) ?? Array.Empty<Size>());
            imageReader = ImageReader.NewInstance(frameSize.Width, frameSize.Height, ImageFormatType.Yuv420888, 2);
            imageReader.SetOnImageAvailableListener(new FrameDecoder(this), cameraHandler);
            ConfigureTransform(preview.Width, preview.Height);

            cameraOpening = true;
            manager.OpenCamera(cameraId, new CameraStateCallback(this), cameraHandler);
        }
        catch (Exception ex)
        {
            cameraOpening = false;
            Fail("Could not start the camera: " + ex.Message);
        }
    }

    /// <summary>Picks a frame size near 1280x720: sharp enough for barcodes, small enough to decode quickly.</summary>
    private static Size ChooseFrameSize(Size[] sizes)
    {
        const long target = 1280L * 720L;
        var usable = sizes.Where(s => s.Width <= 1920 && s.Height <= 1080).ToArray();
        if (usable.Length == 0) usable = sizes;
        return usable.OrderBy(s => Math.Abs((long)s.Width * s.Height - target)).FirstOrDefault() ?? new Size(1280, 720);
    }

    private void OnCameraOpened(CameraDevice device)
    {
        cameraOpening = false;
        if (done || cameraHandler == null || imageReader == null || frameSize == null || preview.SurfaceTexture == null)
        {
            device.Close();
            return;
        }
        camera = device;

        try
        {
            preview.SurfaceTexture.SetDefaultBufferSize(frameSize.Width, frameSize.Height);
            var previewSurface = new Surface(preview.SurfaceTexture);
            var request = device.CreateCaptureRequest(CameraTemplate.Preview);
            request.AddTarget(previewSurface);
            request.AddTarget(imageReader.Surface!);
            request.Set(CaptureRequest.ControlAfMode!, Java.Lang.Integer.ValueOf((int)ControlAFMode.ContinuousPicture));

#pragma warning disable CA1422 // Simple session API is deprecated on Android 11+ but still supported, and works back to Android 7.
            device.CreateCaptureSession(new List<Surface> { previewSurface, imageReader.Surface! },
                                        new SessionCallback(this, request), cameraHandler);
#pragma warning restore CA1422
        }
        catch (Exception ex)
        {
            Fail("Could not start the camera: " + ex.Message);
        }
    }

    private void OnSessionConfigured(CameraCaptureSession newSession, CaptureRequest.Builder request)
    {
        if (camera == null) { newSession.Close(); return; }
        session = newSession;
        try
        {
            newSession.SetRepeatingRequest(request.Build(), null, cameraHandler);
        }
        catch (Exception ex)
        {
            Fail("Could not start the camera: " + ex.Message);
        }
    }

    private void CloseCamera()
    {
        session?.Close();
        session = null;
        camera?.Close();
        camera = null;
        imageReader?.Close();
        imageReader = null;
        cameraOpening = false;
    }

    private void StartCameraThread()
    {
        if (cameraThread != null) return;
        cameraThread = new HandlerThread("BarcodeCamera");
        cameraThread.Start();
        cameraHandler = new Handler(cameraThread.Looper!);
    }

    private void StopCameraThread()
    {
        cameraThread?.QuitSafely();
        try { cameraThread?.Join(); } catch (Java.Lang.InterruptedException) { }
        cameraThread = null;
        cameraHandler = null;
    }

    /// <summary>Scales the preview to fill the screen without stretching (center crop).</summary>
    private void ConfigureTransform(int viewWidth, int viewHeight)
    {
        if (frameSize == null || viewWidth == 0 || viewHeight == 0) return;
        // In portrait the camera image is shown rotated, so its on-screen size is height x width.
        float bufferWidth = frameSize.Height, bufferHeight = frameSize.Width;
        float scale = Math.Max(viewWidth / bufferWidth, viewHeight / bufferHeight);
        var matrix = new Matrix();
        matrix.SetScale(bufferWidth * scale / viewWidth, bufferHeight * scale / viewHeight, viewWidth / 2f, viewHeight / 2f);
        preview.SetTransform(matrix);
    }

    // ---------------- Results ----------------

    private void OnBarcodeFound(string text)
    {
        if (done) return;
        done = true;
        RunOnUiThread(() =>
        {
            var data = new Intent();
            data.PutExtra(ResultExtra, text);
            Close(data);
        });
    }

    private void Fail(string message)
    {
        done = true;
        RunOnUiThread(() =>
        {
            Toast.MakeText(this, message, ToastLength.Long)!.Show();
            Close(null);
        });
    }

    private void Close(Intent? data)
    {
        done = true;
        if (IsFinishing) return;
        SetResult(data == null ? Result.Canceled : Result.Ok, data);
        Finish();
    }

    private int Dp(float value) =>
        (int)TypedValue.ApplyDimension(ComplexUnitType.Dip, value, Resources!.DisplayMetrics);

    // ---------------- TextureView.ISurfaceTextureListener ----------------

    public void OnSurfaceTextureAvailable(SurfaceTexture surface, int width, int height)
    {
        if (CheckSelfPermission(global::Android.Manifest.Permission.Camera) == Permission.Granted)
            OpenCamera();
    }

    public void OnSurfaceTextureSizeChanged(SurfaceTexture surface, int width, int height) => ConfigureTransform(width, height);

    public bool OnSurfaceTextureDestroyed(SurfaceTexture surface) => true;

    public void OnSurfaceTextureUpdated(SurfaceTexture surface) { }

    // ---------------- Callbacks ----------------

    private sealed class CameraStateCallback(ScanActivity owner) : CameraDevice.StateCallback
    {
        public override void OnOpened(CameraDevice camera) => owner.OnCameraOpened(camera);

        public override void OnDisconnected(CameraDevice camera)
        {
            camera.Close();
            owner.camera = null;
            owner.cameraOpening = false;
        }

        public override void OnError(CameraDevice camera, CameraError error)
        {
            camera.Close();
            owner.camera = null;
            owner.Fail($"The camera reported an error ({error}).");
        }
    }

    private sealed class SessionCallback(ScanActivity owner, CaptureRequest.Builder request) : CameraCaptureSession.StateCallback
    {
        public override void OnConfigured(CameraCaptureSession session) => owner.OnSessionConfigured(session, request);

        public override void OnConfigureFailed(CameraCaptureSession session) => owner.Fail("Could not configure the camera.");
    }

    /// <summary>Decodes camera frames on the camera thread. Only the brightness (Y) channel is needed.</summary>
    private sealed class FrameDecoder(ScanActivity owner) : Java.Lang.Object, ImageReader.IOnImageAvailableListener
    {
        private readonly ZXing.BarcodeReaderGeneric reader = new()
        {
            AutoRotate = false,
            Options = new ZXing.Common.DecodingOptions
            {
                TryHarder = true,
                PossibleFormats = new List<ZXing.BarcodeFormat>
                {
                    ZXing.BarcodeFormat.CODE_128, ZXing.BarcodeFormat.CODE_39, ZXing.BarcodeFormat.CODE_93,
                    ZXing.BarcodeFormat.EAN_13, ZXing.BarcodeFormat.EAN_8, ZXing.BarcodeFormat.UPC_A,
                    ZXing.BarcodeFormat.UPC_E, ZXing.BarcodeFormat.ITF, ZXing.BarcodeFormat.CODABAR,
                    ZXing.BarcodeFormat.QR_CODE, ZXing.BarcodeFormat.DATA_MATRIX,
                },
            },
        };

        private byte[] raw = Array.Empty<byte>();
        private byte[] luminance = Array.Empty<byte>();
        private byte[] rotated = Array.Empty<byte>();

        public void OnImageAvailable(ImageReader? imageReader)
        {
            var image = imageReader?.AcquireLatestImage();
            if (image == null) return;

            int width, height;
            try
            {
                if (owner.done) return;
                width = image.Width;
                height = image.Height;

                var plane = image.GetPlanes()![0];
                var buffer = plane.Buffer!;
                int rowStride = plane.RowStride;
                int length = buffer.Remaining();
                if (raw.Length < length) raw = new byte[length];
                buffer.Get(raw, 0, length);

                if (luminance.Length != width * height)
                {
                    luminance = new byte[width * height];
                    rotated = new byte[width * height];
                }
                for (int y = 0; y < height; y++)
                    Buffer.BlockCopy(raw, y * rowStride, luminance, y * width, width);
            }
            finally
            {
                image.Close(); // free the frame for the camera before the (slower) decode
            }

            // Try the frame as-is, then rotated 90°, so barcodes are found whichever way the phone is held.
            var result = reader.Decode(new ZXing.PlanarYUVLuminanceSource(luminance, width, height, 0, 0, width, height, false));
            if (result == null)
            {
                Rotate90(luminance, rotated, width, height);
                result = reader.Decode(new ZXing.PlanarYUVLuminanceSource(rotated, height, width, 0, 0, height, width, false));
            }

            if (!string.IsNullOrEmpty(result?.Text))
                owner.OnBarcodeFound(result.Text);
        }

        private static void Rotate90(byte[] source, byte[] target, int width, int height)
        {
            for (int y = 0; y < height; y++)
            {
                int row = y * width;
                int column = height - 1 - y;
                for (int x = 0; x < width; x++)
                    target[x * height + column] = source[row + x];
            }
        }
    }
}

/// <summary>Dims the screen outside an aiming box and draws a red guide line through it.</summary>
internal sealed class ScanGuideView : View
{
    private readonly Paint dim = new() { Color = Color.Argb(140, 0, 0, 0) };
    private readonly Paint frame = new() { Color = Color.White, StrokeWidth = 6 };
    private readonly Paint line = new() { Color = Color.Red, StrokeWidth = 4 };

    public ScanGuideView(Context context) : base(context)
    {
        frame.SetStyle(Paint.Style.Stroke);
    }

    protected override void OnDraw(Canvas canvas)
    {
        base.OnDraw(canvas);
        float boxWidth = Width * 0.85f, boxHeight = Math.Min(Height * 0.3f, boxWidth * 0.6f);
        float left = (Width - boxWidth) / 2, top = (Height - boxHeight) / 2;
        float right = left + boxWidth, bottom = top + boxHeight;

        canvas.DrawRect(0, 0, Width, top, dim);
        canvas.DrawRect(0, bottom, Width, Height, dim);
        canvas.DrawRect(0, top, left, bottom, dim);
        canvas.DrawRect(right, top, Width, bottom, dim);
        canvas.DrawRect(left, top, right, bottom, frame);
        canvas.DrawLine(left + 16, (top + bottom) / 2, right - 16, (top + bottom) / 2, line);
    }
}
