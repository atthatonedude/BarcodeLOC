using BarcodeLOC.Services;

namespace BarcodeLOC;

public partial class MainPage : ContentPage
{
	private readonly BackButton backButton;

	public MainPage(BackButton backButton)
	{
		InitializeComponent();
		this.backButton = backButton;
	}

	// Android back button: close an open dialog first; only leave the app when nothing is open.
	protected override bool OnBackButtonPressed() => backButton.TryHandle() || base.OnBackButtonPressed();
}
