using System.Diagnostics;
using FormBuilder.Mobile.Core;
using FormBuilder.Mobile.Core.Api;
using FormBuilder.Mobile.Core.Bridge;

namespace FormBuilder.Mobile.Pages;

// One form, answered in the survey bundle. The web view is made once the link is known, so the
// bridge exists before the page says hello.
public sealed class TakePage(Connections connections, ISettings settings, BuildInfo build) : ContentPage, IQueryAttributable
{
	public const string Route = "take";

	private SurveyBridge? _bridge;
	private HybridWebView? _web;
	private Window? _window;
	private bool _onScreen = true;
	private bool _stopped;

	public void ApplyQueryAttributes(IDictionary<string, object> query)
	{
		if (_bridge is not null || query["link"] is not ShareLink link) return;
		Title = query.TryGetValue("title", out var title) ? title as string ?? "" : "";
		var web = new HybridWebView { HybridRoot = "wwwroot", AutomationId = "take-survey" };
		// The web view outlives this page for a moment: it still has to send its last events.
		HandlerProperties.SetDisconnectPolicy(web, HandlerDisconnectPolicy.Manual);
		var bridge = new SurveyBridge(connections.Saved(settings, build), link,
			message => Dispatcher.Dispatch(() => web.SendRawMessage(message)),
			line => Debug.WriteLine(line));
		// Raised on a WebView background thread; the bridge does its network work off it too.
		web.RawMessageReceived += (_, e) => _ = Task.Run(() => bridge.HandleAsync(e.Message ?? ""));
		(_bridge, _web) = (bridge, web);
		Content = web;
	}

	protected override void OnNavigatedTo(NavigatedToEventArgs args)
	{
		base.OnNavigatedTo(args);
		if (_window is not null || Window is not { } window) return;
		_window = window;
		window.Stopped += OnStopped;
		window.Resumed += OnResumed;
	}

	// Another tab, or a page on top of this one.
	protected override void OnAppearing()
	{
		base.OnAppearing();
		_onScreen = true;
		UpdateVisible();
	}

	protected override void OnDisappearing()
	{
		base.OnDisappearing();
		_onScreen = false;
		UpdateVisible();
	}

	private void OnStopped(object? sender, EventArgs e)
	{
		_stopped = true;
		UpdateVisible();
	}

	private void OnResumed(object? sender, EventArgs e)
	{
		_stopped = false;
		UpdateVisible();
	}

	private void UpdateVisible() => _bridge?.SetVisible(_onScreen && !_stopped);

	protected override async void OnNavigatedFrom(NavigatedFromEventArgs args)
	{
		base.OnNavigatedFrom(args);
		if (args.NavigationType is not (NavigationType.Pop or NavigationType.PopToRoot)) return;
		if (_window is not null)
		{
			_window.Stopped -= OnStopped;
			_window.Resumed -= OnResumed;
			_window = null;
		}
		var (bridge, web) = (_bridge, _web);
		(_bridge, _web) = (null, null);
		if (bridge is null) return;
		await bridge.CloseAsync();
		web?.Handler?.DisconnectHandler();
	}
}
