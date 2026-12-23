namespace FormBuilder.Mobile.Pages;

// Phase 1 of issue #29: SurveyJS renders inside the app and talks back over a raw message.
public partial class SurveyCheckPage : ContentPage
{
	public SurveyCheckPage()
	{
		InitializeComponent();
	}

	private void OnRawMessage(object? sender, HybridWebViewRawMessageReceivedEventArgs e) =>
		LastMessage.Text = e.Message;
}
