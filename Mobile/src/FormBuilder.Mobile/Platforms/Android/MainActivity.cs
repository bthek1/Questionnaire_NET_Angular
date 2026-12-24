using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Content.Res;
using Android.OS;
using AndroidX.Core.View;

namespace FormBuilder.Mobile;

// SingleTask, not the template's SingleTop: with Android's file picker on top, a share link would start
// a second activity, and the shell of the first would never show the form.
[Activity(Theme = "@style/Maui.SplashTheme", MainLauncher = true, LaunchMode = LaunchMode.SingleTask, ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density)]
// formbuilder://o/<tenant>/take/<token>: the web's share link path under the app's own scheme.
[IntentFilter([Intent.ActionView], Categories = [Intent.CategoryDefault, Intent.CategoryBrowsable], DataScheme = Core.Links.ShareLinkText.Scheme)]
public class MainActivity : MauiAppCompatActivity
{
	protected override void OnCreate(Bundle? savedInstanceState)
	{
		base.OnCreate(savedInstanceState);
		UseLightStatusIcons();
	}

	public override void OnConfigurationChanged(Configuration newConfig)
	{
		base.OnConfigurationChanged(newConfig);
		UseLightStatusIcons();
	}

	// The bar is dark teal in both themes; the light theme would put dark icons on it.
	private void UseLightStatusIcons()
	{
		if (Window is { } window) WindowCompat.GetInsetsController(window, window.DecorView)!.AppearanceLightStatusBars = false;
	}
}
