namespace FormBuilder.Mobile;

public partial class App : Application
{
	private readonly Core.Links.LinkInbox _links;

	public App(Core.Links.LinkInbox links)
	{
		InitializeComponent();
		_links = links;
	}

	protected override Window CreateWindow(IActivationState? activationState) => new(new AppShell(_links));
}
