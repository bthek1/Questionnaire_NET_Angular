using FormBuilder.Mobile.Core.Session;

namespace FormBuilder.Mobile;

public partial class App : Application
{
	private readonly CookieJar _jar;

	public App(CookieJar jar)
	{
		InitializeComponent();
		_jar = jar;
	}

	protected override Window CreateWindow(IActivationState? activationState)
	{
		// The saved cookies before the first request, so a restart stays signed in.
		_jar.LoadAsync().GetAwaiter().GetResult();
		return new Window(new AppShell());
	}
}
