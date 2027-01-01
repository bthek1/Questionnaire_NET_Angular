using Microsoft.Maui.Controls.PlatformConfiguration.AndroidSpecific;
using Application = Microsoft.Maui.Controls.Application;

namespace FormBuilder.Mobile;

public partial class App : Application
{
	private readonly Core.Links.LinkInbox _links;

	private readonly Core.Session.UserSession _session;

	private readonly Core.Offline.SyncService _sync;

	public App(Core.Links.LinkInbox links, Core.Api.Connections connections, Core.Offline.SyncService sync)
	{
		InitializeComponent();
		_links = links;
		_session = connections.Session;
		_sync = sync;
		// MAUI's default pans the window, and a web view under the keyboard then stays covered.
		On<Microsoft.Maui.Controls.PlatformConfiguration.Android>().UseWindowSoftInputModeAdjust(WindowSoftInputModeAdjust.Resize);
	}

	protected override Window CreateWindow(IActivationState? activationState)
	{
		var window = new Window(new AppShell(_links));
		window.Stopped += (_, _) => Show(false);
		window.Resumed += (_, _) => Show(true);
		Connectivity.Current.ConnectivityChanged += (_, e) => _sync.NetworkChanged(e.NetworkAccess != NetworkAccess.None);
		_sync.Announced += text => Dispatcher.Dispatch(() => SemanticScreenReader.Announce(text));
		_ = _sync.SyncAsync();
		return window;
	}

	private void Show(bool visible)
	{
		_session.SetVisible(visible);
		_sync.SetVisible(visible);
	}
}
