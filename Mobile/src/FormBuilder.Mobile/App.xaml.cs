using Microsoft.Maui.Controls.PlatformConfiguration.AndroidSpecific;
using Application = Microsoft.Maui.Controls.Application;

namespace FormBuilder.Mobile;

public partial class App : Application
{
	private readonly Core.Links.LinkInbox _links;

	private readonly Core.Session.UserSession _session;

	public App(Core.Links.LinkInbox links, Core.Api.Connections connections)
	{
		InitializeComponent();
		_links = links;
		_session = connections.Session;
		// MAUI's default pans the window, and a web view under the keyboard then stays covered.
		On<Microsoft.Maui.Controls.PlatformConfiguration.Android>().UseWindowSoftInputModeAdjust(WindowSoftInputModeAdjust.Resize);
	}

	protected override Window CreateWindow(IActivationState? activationState)
	{
		var window = new Window(new AppShell(_links));
		window.Stopped += (_, _) => _session.SetVisible(false);
		window.Resumed += (_, _) => _session.SetVisible(true);
		return window;
	}
}
