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

	public Task OpenFormListAsync(Guid tenant) => OpenListAsync(FormsPage.Route, tenant);

	public Task OpenBatteryListAsync(Guid tenant) => OpenListAsync(BatteriesPage.Route, tenant);

	private static Task OpenListAsync(string route, Guid tenant) =>
		Shell.Current.GoToAsync(route, new ShellNavigationQueryParameters { ["tenant"] = tenant });
}
