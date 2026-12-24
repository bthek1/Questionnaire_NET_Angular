using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;

namespace FormBuilder.Mobile;

[Activity(Theme = "@style/Maui.SplashTheme", MainLauncher = true, LaunchMode = LaunchMode.SingleTop, ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density)]
// formbuilder://o/<tenant>/take/<token>: the web's share link path under the app's own scheme.
[IntentFilter([Intent.ActionView], Categories = [Intent.CategoryDefault, Intent.CategoryBrowsable], DataScheme = Core.Links.ShareLinkText.Scheme)]
public class MainActivity : MauiAppCompatActivity
{
}
