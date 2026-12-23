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

	public void ApplyQueryAttributes(IDictionary<string, object> query)
	{
		if (_bridge is not null || query["link"] is not ShareLink link) return;
		Title = query.TryGetValue("title", out var title) ? title as string ?? "" : "";
		var web = new HybridWebView { HybridRoot = "wwwroot", AutomationId = "take-survey" };
		_bridge = new SurveyBridge(connections.Saved(settings, build), link,
			message => Dispatcher.Dispatch(() => web.SendRawMessage(message)),
			line => Debug.WriteLine(line));
		// Raised on a WebView background thread; the bridge does its network work off it too.
		web.RawMessageReceived += (_, e) => _ = Task.Run(() => _bridge.HandleAsync(e.Message ?? ""));
		Content = web;
	}

	protected override void OnNavigatedFrom(NavigatedFromEventArgs args)
	{
		base.OnNavigatedFrom(args);
		if (args.NavigationType is NavigationType.Pop or NavigationType.PopToRoot)
		{
			_bridge?.Dispose();
			_bridge = null;
		}
	}
}
