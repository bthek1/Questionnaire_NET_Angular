namespace FormBuilder.Mobile.Pages;

// Phase 1 of issue #29: SurveyJS renders inside the app and talks back over a raw message.
public partial class SurveyCheckPage : ContentPage
{
	public SurveyCheckPage()
	{
		InitializeComponent();
	}

	// Android raises this on a WebView background thread; views may change only on the main thread.
	private void OnRawMessage(object? sender, HybridWebViewRawMessageReceivedEventArgs e) =>
		Dispatcher.Dispatch(() => LastMessage.Text = e.Message);
}
