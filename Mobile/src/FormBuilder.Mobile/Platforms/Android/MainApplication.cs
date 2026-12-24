using Android.App;
using Android.Runtime;

namespace FormBuilder.Mobile;

// Plain http only in debug builds and the one that measures, for the dev proxy at http://10.0.2.2 (ServerAddress refuses it in release).
#if DEBUG || MEASURE
[Application(UsesCleartextTraffic = true)]
#else
[Application]
#endif
public class MainApplication : MauiApplication
{
	public MainApplication(IntPtr handle, JniHandleOwnership ownership)
		: base(handle, ownership)
	{
	}

	protected override MauiApp CreateMauiApp() => MauiProgram.CreateMauiApp();
}
