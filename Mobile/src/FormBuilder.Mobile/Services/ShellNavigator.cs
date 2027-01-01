using FormBuilder.Mobile.Core;
using FormBuilder.Mobile.Core.Bridge;
using FormBuilder.Mobile.Pages;

namespace FormBuilder.Mobile.Services;

public sealed class ShellNavigator : INavigator
{
	public Task OpenFormAsync(ShareLink link, string title) =>
		Shell.Current.GoToAsync(TakePage.Route, new ShellNavigationQueryParameters { ["link"] = link, ["title"] = title });

	public Task OpenBatteryAsync(ShareLink link) =>
		Shell.Current.GoToAsync(TakeBatteryPage.Route, new ShellNavigationQueryParameters { ["link"] = link });

	public Task OpenKeptAnswersAsync(Core.Offline.UnsentRow row) =>
		Shell.Current.GoToAsync(KeptAnswersPage.Route, new ShellNavigationQueryParameters { ["row"] = row });

	public Task OpenFormListAsync(Guid tenant) => OpenListAsync(FormsPage.Route, tenant);

	public Task OpenBatteryListAsync(Guid tenant) => OpenListAsync(BatteriesPage.Route, tenant);

	// Their routes are the names of the screens.
	public static IReadOnlyDictionary<SignInScreen, Type> SignInPages { get; } = new Dictionary<SignInScreen, Type>
	{
		[SignInScreen.SignIn] = typeof(SignInPage),
		[SignInScreen.Register] = typeof(RegisterPage),
		[SignInScreen.ForgotPassword] = typeof(ForgotPasswordPage),
		[SignInScreen.ResetPassword] = typeof(ResetPasswordPage),
	};

	public Task OpenSignInAsync(SignInScreen screen, string email = "") =>
		Shell.Current.GoToAsync((Shell.Current.CurrentPage is SignInFormPage ? "../" : "") + screen,
			new ShellNavigationQueryParameters { ["email"] = email });

	// The person may have gone back while the server answered.
	public Task CloseSignInAsync() =>
		Shell.Current.CurrentPage is SignInFormPage ? Shell.Current.GoToAsync("..") : Task.CompletedTask;

	public async Task CloseFormsAsync()
	{
		await SurveyPage.CloseAllAsync();
		foreach (var tab in Shell.Current.Items.SelectMany(i => i.Items))
			if (tab.Navigation.NavigationStack.Count > 1) await tab.Navigation.PopToRootAsync(animated: false);
	}

	private static Task OpenListAsync(string route, Guid tenant) =>
		Shell.Current.GoToAsync(route, new ShellNavigationQueryParameters { ["tenant"] = tenant });
}
