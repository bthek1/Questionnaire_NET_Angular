using FormBuilder.Mobile.Core;
using FormBuilder.Mobile.Core.Api;
using FormBuilder.Mobile.Core.Bridge;

namespace FormBuilder.Mobile.Pages;

// The survey bundle with its fixed sample: SurveyJS renders inside the app and talks back. A
// bridge without a form answers the page's hello with the sample and passes no request.
public partial class SurveyCheckPage : ContentPage
{
	public const string Route = "survey-check";

	private readonly SurveyBridge _bridge;

	public SurveyCheckPage(Connections connections, ISettings settings, BuildInfo build)
	{
		InitializeComponent();
		_bridge = new SurveyBridge(connections.Saved(settings, build), null,
			message => Dispatcher.Dispatch(() => Survey.SendRawMessage(message)));
	}

	// Android raises this on a WebView background thread; views may change only on the main thread.
	private void OnRawMessage(object? sender, HybridWebViewRawMessageReceivedEventArgs e)
	{
		Dispatcher.Dispatch(() => LastMessage.Text = e.Message);
		_ = Task.Run(() => _bridge.HandleAsync(e.Message ?? ""));
	}
}
