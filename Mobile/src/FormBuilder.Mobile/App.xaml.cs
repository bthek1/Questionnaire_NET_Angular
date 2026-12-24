using Microsoft.Maui.Controls.PlatformConfiguration.AndroidSpecific;
using Application = Microsoft.Maui.Controls.Application;

namespace FormBuilder.Mobile;

public partial class App : Application
{
	private readonly Core.Links.LinkInbox _links;

	public App(Core.Links.LinkInbox links)
	{
		InitializeComponent();
		_links = links;
		// MAUI's default pans the window, and a web view under the keyboard then stays covered.
		On<Microsoft.Maui.Controls.PlatformConfiguration.Android>().UseWindowSoftInputModeAdjust(WindowSoftInputModeAdjust.Resize);
	}

	protected override Window CreateWindow(IActivationState? activationState) => new(new AppShell(_links));
}
