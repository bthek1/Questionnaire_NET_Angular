using FormBuilder.Mobile.Core.Offline;
using FormBuilder.Mobile.Pages;

namespace FormBuilder.Mobile.Controls;

// The title of a page, the state of the sync and its button. The style of every page sets IsShown:
// a view can be in one place only, so one Shell.TitleView for all pages would leave the others empty.
public partial class SyncBar : Grid
{
	public static readonly BindableProperty IsShownProperty = BindableProperty.CreateAttached("IsShown", typeof(bool), typeof(SyncBar), false,
		propertyChanged: (page, _, shown) =>
		{
			if (page is ContentPage content && (bool)shown) Shell.SetTitleView(content, new SyncBar(content));
		});

	public static bool GetIsShown(BindableObject page) => (bool)page.GetValue(IsShownProperty);
	public static void SetIsShown(BindableObject page, bool value) => page.SetValue(IsShownProperty, value);

	public SyncBar(ContentPage page)
	{
		InitializeComponent();
		// The bar does not grow with the text size. Two lines of this size just fit; the Sync page has
		// the status in the size the person chose.
		if (TextSize.IsLarge)
		{
			Status.Padding = 0;
			PageTitle.FontSize = 15;
			StatusText.FontAutoScalingEnabled = false;
			StatusText.FontSize = 17;
		}
		PageTitle.SetBinding(Label.TextProperty, Binding.Create(static (ContentPage p) => p.Title, source: page));
		BindingContext = IPlatformApplication.Current?.Services.GetRequiredService<SyncService>();
	}

	private async void OnStatusTapped(object? sender, TappedEventArgs e)
	{
		if (Shell.Current.CurrentPage is not SyncPage) await Shell.Current.GoToAsync(SyncPage.Route);
	}
}
