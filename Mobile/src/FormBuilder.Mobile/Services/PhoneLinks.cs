using FormBuilder.Mobile.Core.Links;

namespace FormBuilder.Mobile.Services;

// A formbuilder:// link from the phone opens on the Open link tab, so a link that fails shows its
// message there, as a pasted one does.
public static class PhoneLinks
{
	public const string Tab = "//open";

	public static LinkInbox Inbox(IServiceProvider services) => new(link => MainThread.InvokeOnMainThreadAsync(async () =>
	{
		var model = services.GetRequiredService<OpenLinkViewModel>();
		await Shell.Current.GoToAsync(Tab);
		model.Text = link;
		await model.OpenCommand.ExecuteAsync(null);
	}));

	// From the platform's start and new-intent events; the app may not have a window yet.
	public static void Receive(string? link) =>
		_ = IPlatformApplication.Current?.Services.GetRequiredService<LinkInbox>().ReceiveAsync(link);
}
