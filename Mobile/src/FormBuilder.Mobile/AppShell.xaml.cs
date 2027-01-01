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
		Routing.RegisterRoute(Pages.SyncPage.Route, typeof(Pages.SyncPage));
		Routing.RegisterRoute(Pages.KeptAnswersPage.Route, typeof(Pages.KeptAnswersPage));
		Routing.RegisterRoute(Pages.SurveyCheckPage.Route, typeof(Pages.SurveyCheckPage));
		foreach (var (screen, page) in Services.ShellNavigator.SignInPages) Routing.RegisterRoute(screen.ToString(), page);
		// A link that started the app waits until the shell can navigate.
		Loaded += (_, _) => Dispatcher.Dispatch(() => _ = links.ReadyAsync());
	}
}
