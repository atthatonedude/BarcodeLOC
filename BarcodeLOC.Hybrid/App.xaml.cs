using BarcodeLOC.Hybrid.Services;

namespace BarcodeLOC.Hybrid;

public partial class App : Application
{
	private readonly BackButton backButton;

	public App(BackButton backButton)
	{
		InitializeComponent();
		this.backButton = backButton;
	}

	protected override Window CreateWindow(IActivationState? activationState)
	{
		var window = new Window(new MainPage(backButton)) { Title = "Barcode Creator" };

#if WINDOWS
		// A narrow, phone-like window in the middle of the screen, like the original Windows app.
		var display = DeviceDisplay.Current.MainDisplayInfo;
		double screenWidth = display.Width / display.Density, screenHeight = display.Height / display.Density;
		window.Width = 460;
		window.Height = screenHeight > 0 ? Math.Min(860, screenHeight - 80) : 860;
		window.MinimumWidth = 340;
		window.MinimumHeight = 400;
		if (screenWidth > 0)
		{
			window.X = Math.Max(0, (screenWidth - window.Width) / 2);
			window.Y = Math.Max(0, (screenHeight - window.Height) / 2);
		}
#endif

		return window;
	}
}
