using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using Android.Text;
using Android.Util;
using Android.Views;
using Android.Widget;
using Color = Android.Graphics.Color;
using Orientation = Android.Widget.Orientation;

namespace BarcodeLOC.Android;

[Activity(Label = "@string/app_name", MainLauncher = true,
          Theme = "@android:style/Theme.Material.Light.NoActionBar",
          WindowSoftInputMode = SoftInput.AdjustResize | SoftInput.StateVisible,
          // Handle rotation ourselves so typed values and the carousel position are kept.
          ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.ScreenLayout)]
public class MainActivity : Activity
{
    private const string WaPrefix = "KITWA";
    private const string InPrefix = "KITIN";
    private const int WildcardCount = 3;
    private const int MaxWildcardLength = 30;
    private const string PrefsName = "wildcards";
    private const int ScanSlot = 2; // Wildcard 3 can be filled by scanning with the camera
    private const int ScanRequest = 100;

    private EditText numberInput = null!;
    private TextView statusText = null!;
    private BarcodeView waBarcode = null!;
    private BarcodeView inBarcode = null!;
    private TextView waText = null!;
    private TextView inText = null!;

    private readonly string[] wildcards = new string[WildcardCount];
    private readonly BarcodeView[] wildcardBarcodes = new BarcodeView[WildcardCount];
    private readonly TextView[] wildcardTexts = new TextView[WildcardCount];
    private TextView wildcardTitle = null!;
    private TextView wildcardDots = null!;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        LoadWildcards();

        var content = new LinearLayout(this) { Orientation = Orientation.Vertical };
        content.SetPadding(Dp(16), Dp(16), Dp(16), Dp(16));

        var title = new TextView(this) { Text = "Barcode Creator", TextSize = 22 };
        title.SetTextColor(Color.Black);
        title.SetTypeface(null, TypefaceStyle.Bold);
        content.AddView(title);

        // Number input row
        var inputRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        inputRow.SetGravity(GravityFlags.CenterVertical);
        inputRow.SetPadding(0, Dp(12), 0, 0);
        var label = new TextView(this) { Text = "Kit number:", TextSize = 18 };
        label.SetTextColor(Color.Black);
        label.SetPadding(0, 0, Dp(10), 0);
        inputRow.AddView(label);

        numberInput = new EditText(this)
        {
            InputType = InputTypes.ClassNumber, // digits only
            TextSize = 18,
            Hint = "e.g. 123",
        };
        numberInput.SetSingleLine(true);
        numberInput.SetTextColor(Color.Black);
        numberInput.TextChanged += (_, _) => UpdateBarcodes();
        inputRow.AddView(numberInput, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        content.AddView(inputRow);

        statusText = new TextView(this) { TextSize = 14 };
        statusText.SetTextColor(Color.Gray);
        statusText.SetPadding(0, Dp(4), 0, Dp(8));
        content.AddView(statusText);

        (waBarcode, waText) = AddBarcodePanel(content);
        (inBarcode, inText) = AddBarcodePanel(content);

        AddWildcardCarousel(content);

        var scroll = new ScrollView(this);
        scroll.SetFitsSystemWindows(true); // keep content clear of the status and navigation bars
        scroll.SetBackgroundColor(Color.ParseColor("#F5F5F5"));
        scroll.AddView(content);
        SetContentView(scroll);

        UpdateBarcodes();
        numberInput.RequestFocus();
    }

    private (BarcodeView, TextView) AddBarcodePanel(LinearLayout parent)
    {
        var panel = CreateBarcodePanel(out var barcode, out var text);
        var lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        lp.SetMargins(0, Dp(8), 0, Dp(8));
        parent.AddView(panel, lp);
        return (barcode, text);
    }

    private LinearLayout CreateBarcodePanel(out BarcodeView barcode, out TextView text)
    {
        var panel = new LinearLayout(this) { Orientation = Orientation.Vertical };
        panel.SetBackgroundColor(Color.White);
        panel.SetPadding(Dp(12), Dp(12), Dp(12), Dp(12));

        barcode = new BarcodeView(this);
        panel.AddView(barcode, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Dp(110)));

        text = new TextView(this) { TextSize = 18, Typeface = Typeface.Monospace };
        text.SetTextColor(Color.Black);
        text.Gravity = GravityFlags.CenterHorizontal;
        text.SetPadding(0, Dp(6), 0, 0);
        panel.AddView(text, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        return panel;
    }

    private void UpdateBarcodes()
    {
        string number = numberInput.Text?.Trim() ?? string.Empty;

        if (number.Length == 0)
        {
            waBarcode.SetValue(null);
            inBarcode.SetValue(null);
            waText.Text = WaPrefix;
            inText.Text = InPrefix;
            statusText.Text = "Enter a number to generate barcodes.";
            return;
        }

        string waValue = WaPrefix + number;
        string inValue = InPrefix + number;
        waBarcode.SetValue(waValue);
        inBarcode.SetValue(inValue);
        waText.Text = waValue;
        inText.Text = inValue;
        statusText.Text = string.Empty;
    }

    // ---------------- Wildcard carousel ----------------

    private void AddWildcardCarousel(LinearLayout parent)
    {
        wildcardTitle = new TextView(this) { TextSize = 15 };
        wildcardTitle.SetTextColor(Color.ParseColor("#555555"));
        wildcardTitle.SetTypeface(null, TypefaceStyle.Bold);
        wildcardTitle.SetPadding(0, Dp(8), 0, 0);
        parent.AddView(wildcardTitle);

        var carousel = new PagerScrollView(this);
        for (int i = 0; i < WildcardCount; i++)
        {
            int index = i;
            var panel = CreateBarcodePanel(out wildcardBarcodes[i], out wildcardTexts[i]);

            // Tap ripple + tap to edit
            var ta = ObtainStyledAttributes(new[] { global::Android.Resource.Attribute.SelectableItemBackground });
            panel.Foreground = ta.GetDrawable(0);
            ta.Recycle();
            panel.Clickable = true;
            panel.Click += (_, _) =>
            {
                if (index == ScanSlot) ChooseScanOrType(index);
                else EditWildcard(index);
            };

            // Each page is inset slightly so neighbouring pages don't touch while swiping.
            var page = new FrameLayout(this);
            page.SetPadding(Dp(2), 0, Dp(2), 0);
            page.AddView(panel);
            carousel.AddPage(page);

            ShowWildcard(i);
        }

        var lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        lp.SetMargins(0, Dp(8), 0, Dp(4));
        parent.AddView(carousel, lp);

        wildcardDots = new TextView(this) { TextSize = 16, Gravity = GravityFlags.CenterHorizontal };
        wildcardDots.SetTextColor(Color.ParseColor("#555555"));
        parent.AddView(wildcardDots, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        var hint = new TextView(this) { Text = "Swipe left or right · tap a barcode to edit", TextSize = 12, Gravity = GravityFlags.CenterHorizontal };
        hint.SetTextColor(Color.Gray);
        parent.AddView(hint, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        carousel.PageChanged += UpdateWildcardIndicator;
        UpdateWildcardIndicator(0);
    }

    private void UpdateWildcardIndicator(int page)
    {
        wildcardTitle.Text = $"Wildcard {page + 1} of {WildcardCount}";
        wildcardDots.Text = string.Join("  ", Enumerable.Range(0, WildcardCount).Select(i => i == page ? "●" : "○"));
    }

    private void ShowWildcard(int index)
    {
        string value = wildcards[index];
        if (value.Length == 0)
        {
            wildcardBarcodes[index].SetValue(null);
            wildcardTexts[index].Text = index == ScanSlot ? "Tap to scan or type a value" : "Tap to set a value";
            wildcardTexts[index].SetTextColor(Color.Gray);
        }
        else
        {
            wildcardBarcodes[index].SetValue(value);
            wildcardTexts[index].Text = value;
            wildcardTexts[index].SetTextColor(Color.Black);
        }
    }

    private void EditWildcard(int index)
    {
        var input = new EditText(this)
        {
            Text = wildcards[index],
            InputType = InputTypes.ClassText | InputTypes.TextFlagNoSuggestions,
            Hint = "Type a value",
        };
        input.SetSingleLine(true);
        input.SetFilters(new IInputFilter[] { new InputFilterLengthFilter(MaxWildcardLength) });
        input.SetSelectAllOnFocus(true);

        var container = new FrameLayout(this);
        container.SetPadding(Dp(20), Dp(8), Dp(20), 0);
        container.AddView(input);

        var dialog = new AlertDialog.Builder(this)
            .SetTitle($"Wildcard {index + 1}")!
            .SetView(container)!
            .SetPositiveButton("Save", (IDialogInterfaceOnClickListener?)null)!
            .SetNegativeButton("Cancel", (IDialogInterfaceOnClickListener?)null)!
            .SetNeutralButton("Clear", (_, _) => SetWildcard(index, string.Empty))!
            .Create()!;
        dialog.Window?.SetSoftInputMode(SoftInput.StateVisible);
        dialog.Show();
        input.RequestFocus();

        // Replace the default Save handler so invalid input keeps the dialog open.
        dialog.GetButton((int)DialogButtonType.Positive)!.Click += (_, _) =>
        {
            string text = input.Text?.Trim() ?? string.Empty;
            if (!Code128.IsEncodable(text))
            {
                input.Error = "Only standard keyboard characters (letters, numbers, spaces, symbols).";
                return;
            }
            SetWildcard(index, text);
            dialog.Dismiss();
        };
    }

    private void ChooseScanOrType(int index)
    {
        new AlertDialog.Builder(this)
            .SetTitle($"Wildcard {index + 1}")!
            .SetItems(new[] { "Scan with camera", "Type it in", "Clear" }, (_, e) =>
            {
                switch (e.Which)
                {
                    case 0: StartActivityForResult(new Intent(this, typeof(ScanActivity)), ScanRequest); break;
                    case 1: EditWildcard(index); break;
                    case 2: SetWildcard(index, string.Empty); break;
                }
            })!
            .SetNegativeButton("Cancel", (IDialogInterfaceOnClickListener?)null)!
            .Show();
    }

    protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        base.OnActivityResult(requestCode, resultCode, data);
        if (requestCode != ScanRequest || resultCode != Result.Ok) return;

        string text = data?.GetStringExtra(ScanActivity.ResultExtra) ?? string.Empty;
        string? problem =
            text.Length == 0 ? "The barcode was empty." :
            !Code128.IsEncodable(text) ? "The barcode contains characters that can't be shown in a Code 128 barcode." :
            text.Length > MaxWildcardLength ? $"The barcode is {text.Length} characters long; the limit is {MaxWildcardLength}." :
            null;

        if (problem != null)
        {
            new AlertDialog.Builder(this)
                .SetTitle("Can't use this barcode")!
                .SetMessage(problem)!
                .SetPositiveButton("OK", (IDialogInterfaceOnClickListener?)null)!
                .Show();
            return;
        }

        SetWildcard(ScanSlot, text);
        Toast.MakeText(this, $"Scanned: {text}", ToastLength.Short)!.Show();
    }

    private void SetWildcard(int index, string value)
    {
        wildcards[index] = value;
        ShowWildcard(index);
        GetSharedPreferences(PrefsName, FileCreationMode.Private)!
            .Edit()!.PutString($"wildcard{index}", value)!.Apply();
    }

    private void LoadWildcards()
    {
        var prefs = GetSharedPreferences(PrefsName, FileCreationMode.Private)!;
        for (int i = 0; i < WildcardCount; i++)
        {
            string value = prefs.GetString($"wildcard{i}", string.Empty) ?? string.Empty;
            wildcards[i] = Code128.IsEncodable(value) ? value : string.Empty;
        }
    }

    private int Dp(float value) =>
        (int)TypedValue.ApplyDimension(ComplexUnitType.Dip, value, Resources!.DisplayMetrics);
}

/// <summary>
/// Horizontal carousel: each page is exactly as wide as the view. Follows the finger while
/// dragging, then snaps to the nearest page (or the next one if dragged far enough).
/// </summary>
public class PagerScrollView : HorizontalScrollView
{
    private const float SwipeThreshold = 0.15f; // fraction of the width needed to change page

    private readonly LinearLayout strip;
    private int startPage;

    public int CurrentPage { get; private set; }
    public event Action<int>? PageChanged;

    public PagerScrollView(Context context) : base(context)
    {
        HorizontalScrollBarEnabled = false;
        OverScrollMode = OverScrollMode.Never;
        strip = new LinearLayout(context) { Orientation = Orientation.Horizontal };
        AddView(strip, new ViewGroup.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
    }

    public void AddPage(View page) =>
        strip.AddView(page, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

    protected override void OnMeasure(int widthMeasureSpec, int heightMeasureSpec)
    {
        // Make every page exactly one view-width wide.
        int width = MeasureSpec.GetSize(widthMeasureSpec);
        for (int i = 0; i < strip.ChildCount; i++)
            strip.GetChildAt(i)!.LayoutParameters!.Width = width;
        base.OnMeasure(widthMeasureSpec, heightMeasureSpec);
    }

    protected override void OnSizeChanged(int w, int h, int oldw, int oldh)
    {
        base.OnSizeChanged(w, h, oldw, oldh);
        if (w != oldw)
            Post(() => ScrollTo(CurrentPage * Width, 0)); // stay on the same page after rotation
    }

    public override bool OnInterceptTouchEvent(MotionEvent? ev)
    {
        if (ev?.ActionMasked == MotionEventActions.Down)
            startPage = CurrentPage;
        return base.OnInterceptTouchEvent(ev);
    }

    public override bool OnTouchEvent(MotionEvent? e)
    {
        if (e?.ActionMasked == MotionEventActions.Down)
            startPage = CurrentPage;

        bool handled = base.OnTouchEvent(e);

        if (e != null && Width > 0 &&
            (e.ActionMasked == MotionEventActions.Up || e.ActionMasked == MotionEventActions.Cancel))
        {
            int delta = ScrollX - startPage * Width;
            int target = startPage;
            if (delta > Width * SwipeThreshold) target++;
            else if (delta < -Width * SwipeThreshold) target--;
            GoToPage(target);
        }
        return handled;
    }

    public void GoToPage(int page)
    {
        page = Math.Clamp(page, 0, Math.Max(0, strip.ChildCount - 1));
        SmoothScrollTo(page * Width, 0); // also overrides any fling started by the base class
        if (page != CurrentPage)
        {
            CurrentPage = page;
            PageChanged?.Invoke(page);
        }
    }
}

/// <summary>Draws a Code 128 barcode with whole-pixel bar widths so it stays crisp and scannable.</summary>
public class BarcodeView : View
{
    private readonly Paint barPaint = new() { Color = Color.Black, AntiAlias = false };
    private List<int>? widths;

    public BarcodeView(Context context) : base(context)
    {
        SetBackgroundColor(Color.White);
    }

    public void SetValue(string? text)
    {
        widths = string.IsNullOrEmpty(text) ? null : Code128.Encode(text);
        Invalidate();
    }

    protected override void OnDraw(Canvas canvas)
    {
        base.OnDraw(canvas);
        if (widths == null) return;

        int barModules = widths.Sum();
        int totalModules = barModules + Code128.QuietZoneModules * 2;
        int module = Math.Max(1, Width / totalModules); // integer pixels per module

        int x = (Width - barModules * module) / 2; // centered; leftover space is at least the quiet zone
        for (int i = 0; i < widths.Count; i++)
        {
            int w = widths[i] * module;
            if (i % 2 == 0) // even index = bar, odd = space
                canvas.DrawRect(x, 0, x + w, Height, barPaint);
            x += w;
        }
    }
}
