namespace FormBuilder.Mobile;

public partial class AppShell : Shell
{
	public AppShell()
	{
		InitializeComponent();
		Routing.RegisterRoute(Pages.TakePage.Route, typeof(Pages.TakePage));
	}
}
