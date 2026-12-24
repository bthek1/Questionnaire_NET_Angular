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
		// Closes a form that is open, or it would stay behind under its tab.
		await Shell.Current.Navigation.PopToRootAsync(animated: false);
		await Shell.Current.GoToAsync(Tab);
		model.Text = link;
		await model.OpenCommand.ExecuteAsync(null);
	}));

#if IOS
	public static bool Receive(Foundation.NSSet<UIKit.UIOpenUrlContext>? contexts)
	{
		if (contexts?.AnyObject?.Url.AbsoluteString is not { } link) return false;
		Receive(link);
		return true;
	}
#endif

	// From the platform's start and new-intent events; the app may not have a window yet.
	public static void Receive(string? link) =>
		_ = IPlatformApplication.Current?.Services.GetRequiredService<LinkInbox>().ReceiveAsync(link);
}
