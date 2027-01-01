using System.Diagnostics;
using FormBuilder.Mobile.Core;
using FormBuilder.Mobile.Core.Accounts;
using FormBuilder.Mobile.Core.Api;
using FormBuilder.Mobile.Core.Bridge;
using FormBuilder.Mobile.Core.Offline;
using FormBuilder.Mobile.Controls;
using FormBuilder.Mobile.Services;

namespace FormBuilder.Mobile.Pages;

// A screen that shows a form in the survey bundle, and tells it when the app hides or closes it.
public abstract class SurveyPage(Connections connections, ISettings settings, BuildInfo build, INavigator navigator, Outbox outbox) : ContentPage
{
	private static readonly List<SurveyPage> Open = [];

	private readonly SignInReturn _signIn = new(navigator, connections.Session);
	private readonly Outbox _outbox = outbox;
	private SurveyBridge? _bridge;
	private HybridWebView? _web;
	private Window? _window;
	private bool _onScreen = true;
	private bool _stopped;

	// Made once the link is known, so the bridge exists before the page says hello.
	protected View ShowForm(ShareLink link, bool slot = false, Action? submitted = null)
	{
		Timeline.Mark("open");
		var web = new HybridWebView { HybridRoot = "wwwroot", AutomationId = "take-survey" };
		// The web view outlives this page for a moment: it still has to send its last events.
		HandlerProperties.SetDisconnectPolicy(web, HandlerDisconnectPolicy.Manual);
		var bridge = new SurveyBridge(connections.Saved(settings, build), link,
			message => Dispatcher.Dispatch(() =>
			{
				Timeline.Mark("app", message);
				web.SendRawMessage(message);
			}),
			line => Debug.WriteLine(line), slot, _outbox);
		bridge.PageMessage += type =>
		{
			if (type == "submitted" && submitted is not null) Dispatcher.Dispatch(submitted);
			if (type == "sign-in") Dispatcher.Dispatch(() => _ = _signIn.AskAsync());
		};
		bridge.Prefetch();
		Open.Add(this);
		// Raised on a WebView background thread; the bridge does its network work off it too.
		web.RawMessageReceived += (_, e) =>
		{
			Timeline.Mark("page", e.Message);
			_ = Task.Run(() => bridge.HandleAsync(e.Message ?? ""));
		};
		(_bridge, _web) = (bridge, web);
		UpdateVisible();
		// The web view gets smaller when the keyboard opens, so the page scrolls to the question. A
		// web view has no SafeAreaEdges of its own.
		var survey = new ContentView { Content = web, SafeAreaEdges = new SafeAreaEdges(SafeAreaRegions.None, SafeAreaRegions.None, SafeAreaRegions.None, SafeAreaRegions.SoftInput) };
		// The form works on, but answers exist only on the screen until they are sent.
		var warning = new ErrorLabel { Text = "This phone cannot save your answers. Stay online until you have completed the form.", Margin = new Thickness(16, 8), AutomationId = "cannot-save" };
		warning.SetBinding(IsVisibleProperty, Binding.Create(static (OfflineStore s) => s.Failed, source: _outbox.Store));
		var layout = new Grid { RowDefinitions = [new(GridLength.Auto), new(GridLength.Star)] };
		layout.Add(warning);
		layout.Add(survey, row: 1);
		return layout;
	}

	protected bool HasForm => _bridge is not null;

	protected void ShowNext(ShareLink link) => _bridge?.Open(link);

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
		if (_signIn.Succeeded()) _bridge?.SignedIn();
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

	// The page is popped: nothing may start a new form in it.
	protected bool IsClosed { get; private set; }

	protected override async void OnNavigatedFrom(NavigatedFromEventArgs args)
	{
		base.OnNavigatedFrom(args);
		if (args.NavigationType is not (NavigationType.Pop or NavigationType.PopToRoot)) return;
		IsClosed = true;
		if (_window is not null)
		{
			_window.Stopped -= OnStopped;
			_window.Resumed -= OnResumed;
			_window = null;
		}
		await CloseFormAsync();
	}

	// Before signing out: a private form sends its last events with the session.
	public static Task CloseAllAsync() => Task.WhenAll(Open.ToList().Select(async p =>
	{
		await p.CloseFormAsync();
		// The outbox sends them. Offline they stay on the phone, and signing out does not wait for that.
		await p._outbox.RunAsync().WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
	}));

	private async Task CloseFormAsync()
	{
		Open.Remove(this);
		var (bridge, web) = (_bridge, _web);
		(_bridge, _web) = (null, null);
		if (bridge is null) return;
		await bridge.CloseAsync();
		web?.Handler?.DisconnectHandler();
	}
}
