using System.Reflection;
using FormBuilder.Mobile.Core;
using FormBuilder.Mobile.Core.Api;
using FormBuilder.Mobile.Core.Lists;
using FormBuilder.Mobile.Core.Session;
using FormBuilder.Mobile.Core.ViewModels;
using FormBuilder.Mobile.Pages;
using FormBuilder.Mobile.Services;
using Microsoft.Extensions.Logging;

namespace FormBuilder.Mobile;

public static class MauiProgram
{
	public static MauiApp CreateMauiApp()
	{
		var builder = MauiApp.CreateBuilder();
		builder.UseMauiApp<App>();

#if DEBUG
		builder.Logging.AddDebug();
		builder.Services.AddHybridWebViewDeveloperTools();
		const bool debug = true;
#else
		const bool debug = false;
#endif
		var server = typeof(MauiProgram).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
			.FirstOrDefault(a => a.Key == "ServerUrl")?.Value ?? "";
		builder.Services.AddSingleton(new BuildInfo(server, AllowPlainHttp: debug));
		builder.Services.AddSingleton<ISecretStore, SecureSecretStore>();
		builder.Services.AddSingleton<ISettings, PreferenceSettings>();
		builder.Services.AddSingleton<CookieJar>();
		builder.Services.AddSingleton(sp => new Connections(sp.GetRequiredService<CookieJar>(), PlatformHandler));
		builder.Services.AddTransient<HealthViewModel>();
		builder.Services.AddTransient<HealthPage>();
		builder.Services.AddTransient<FormListViewModel>();
		builder.Services.AddTransient<FormsPage>();
		builder.Services.AddTransient<TakePage>();
		builder.Services.AddSingleton<INavigator, ShellNavigator>();
		builder.Services.AddTransient<SurveyCheckPage>();

		return builder.Build();
	}

	// The platform's own HTTP stack (TLS, proxies), with the app's cookie jar.
	private static HttpMessageHandler PlatformHandler(System.Net.CookieContainer cookies) =>
#if ANDROID
		new Xamarin.Android.Net.AndroidMessageHandler { CookieContainer = cookies, UseCookies = true };
#else
		new SocketsHttpHandler { CookieContainer = cookies, UseCookies = true };
#endif
}
