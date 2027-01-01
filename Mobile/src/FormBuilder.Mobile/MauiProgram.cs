using System.Reflection;
using FormBuilder.Mobile.Core;
using FormBuilder.Mobile.Core.Accounts;
using FormBuilder.Mobile.Core.Api;
using FormBuilder.Mobile.Core.Batteries;
using FormBuilder.Mobile.Core.Links;
using FormBuilder.Mobile.Core.Lists;
using FormBuilder.Mobile.Core.Offline;
using FormBuilder.Mobile.Core.Session;
using FormBuilder.Mobile.Core.ViewModels;
using FormBuilder.Mobile.Pages;
using FormBuilder.Mobile.Services;
using Microsoft.Extensions.Logging;
using Microsoft.Maui.LifecycleEvents;

namespace FormBuilder.Mobile;

public static class MauiProgram
{
	public static MauiApp CreateMauiApp()
	{
		Timeline.Mark("program");
		var builder = MauiApp.CreateBuilder();
		builder.UseMauiApp<App>();
#if ANDROID
		FileChooser.Use();
#endif
		builder.ConfigureLifecycleEvents(events =>
		{
#if ANDROID
			// A saved state means Android rebuilt the activity: its link was opened already.
			events.AddAndroid(android => android
				.OnCreate((activity, saved) => { if (saved is null) PhoneLinks.Receive(activity.Intent?.DataString); })
				.OnNewIntent((_, intent) => PhoneLinks.Receive(intent?.DataString)));
#elif IOS
			// The first starts the app from a link, the second reaches the running app.
			events.AddiOS(ios => ios
				.SceneWillConnect((_, _, options) => PhoneLinks.Receive(options.UrlContexts))
				.SceneOpenUrl((_, contexts) => PhoneLinks.Receive(contexts)));
#endif
		});

#if DEBUG
		builder.Logging.AddDebug();
		builder.Services.AddHybridWebViewDeveloperTools();
#endif
#if DEBUG || MEASURE
		const bool plainHttp = true;
#else
		const bool plainHttp = false;
#endif
		var server = typeof(MauiProgram).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
			.FirstOrDefault(a => a.Key == "ServerUrl")?.Value ?? "";
		builder.Services.AddSingleton(new BuildInfo(server, AllowPlainHttp: plainHttp));
		builder.Services.AddSingleton<ISecretStore, SecureSecretStore>();
		builder.Services.AddSingleton<ISettings, PreferenceSettings>();
		builder.Services.AddSingleton<CookieJar>();
		builder.Services.AddSingleton(sp => new Connections(sp.GetRequiredService<CookieJar>(), PlatformHandler));
		builder.Services.AddSingleton(sp => new OfflineStore(Path.Combine(FileSystem.AppDataDirectory, "offline.db"),
			sp.GetRequiredService<ISecretStore>(), line => System.Diagnostics.Debug.WriteLine(line)));
		builder.Services.AddSingleton(sp => new Outbox(sp.GetRequiredService<Connections>(), sp.GetRequiredService<ISettings>(),
			sp.GetRequiredService<BuildInfo>(), sp.GetRequiredService<OfflineStore>(), line => System.Diagnostics.Debug.WriteLine(line)));
		builder.Services.AddSingleton(sp => new Downloader(sp.GetRequiredService<Connections>(), sp.GetRequiredService<ISettings>(),
			sp.GetRequiredService<BuildInfo>(), sp.GetRequiredService<OfflineStore>(), line => System.Diagnostics.Debug.WriteLine(line)));
		builder.Services.AddSingleton(sp => new SyncService(sp.GetRequiredService<Connections>(), sp.GetRequiredService<ISettings>(),
			sp.GetRequiredService<BuildInfo>(), sp.GetRequiredService<OfflineStore>(), sp.GetRequiredService<Outbox>(), sp.GetRequiredService<Downloader>()));
		builder.Services.AddTransient<SyncViewModel>();
		builder.Services.AddTransient<SyncPage>();
		builder.Services.AddTransient<KeptAnswersViewModel>();
		builder.Services.AddTransient<KeptAnswersPage>();
		builder.Services.AddTransient<HealthViewModel>();
		builder.Services.AddTransient<HealthPage>();
		builder.Services.AddTransient<FormListViewModel>();
		builder.Services.AddTransient<FormsPage>();
		builder.Services.AddTransient<TakePage>();
		builder.Services.AddTransient<BatteryListViewModel>();
		builder.Services.AddTransient<BatteriesPage>();
		builder.Services.AddTransient<BatteryViewModel>();
		builder.Services.AddTransient<TakeBatteryPage>();
		builder.Services.AddSingleton<OpenLinkViewModel>();
		builder.Services.AddTransient<OpenLinkPage>();
		builder.Services.AddSingleton(PhoneLinks.Inbox);
		builder.Services.AddSingleton<INavigator, ShellNavigator>();
		builder.Services.AddTransient<SurveyCheckPage>();
		builder.Services.AddTransient<AccountViewModel>();
		builder.Services.AddTransient<AccountPage>();
		builder.Services.AddTransient<SignInViewModel>();
		builder.Services.AddTransient<SignInPage>();
		builder.Services.AddTransient<RegisterViewModel>();
		builder.Services.AddTransient<RegisterPage>();
		builder.Services.AddTransient<ForgotPasswordViewModel>();
		builder.Services.AddTransient<ForgotPasswordPage>();
		builder.Services.AddTransient<ResetPasswordViewModel>();
		builder.Services.AddTransient<ResetPasswordPage>();

		return builder.Build();
	}

	// Android: the platform's own HTTP stack (TLS, proxies), with the app's cookie jar. iOS: .NET's
	// stack, the one the Core tests run on. The one of iOS keeps cookies of its own beside the jar.
	private static HttpMessageHandler PlatformHandler(System.Net.CookieContainer cookies) =>
#if ANDROID
		new Xamarin.Android.Net.AndroidMessageHandler { CookieContainer = cookies, UseCookies = true };
#else
		new SocketsHttpHandler { CookieContainer = cookies, UseCookies = true };
#endif
}
