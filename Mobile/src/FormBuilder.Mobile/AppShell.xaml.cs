namespace FormBuilder.Mobile;

public partial class AppShell : Shell
{
	public AppShell(Core.Links.LinkInbox links)
	{
		InitializeComponent();
		Routing.RegisterRoute(Pages.TakePage.Route, typeof(Pages.TakePage));
		Routing.RegisterRoute(Pages.TakeBatteryPage.Route, typeof(Pages.TakeBatteryPage));
		Routing.RegisterRoute(Pages.FormsPage.Route, typeof(Pages.FormsPage));
		Routing.RegisterRoute(Pages.BatteriesPage.Route, typeof(Pages.BatteriesPage));
		// A link that started the app waits until the shell can navigate.
		Loaded += (_, _) => Dispatcher.Dispatch(() => _ = links.ReadyAsync());
	}
}
