using FormBuilder.Mobile.Core.Bridge;

namespace FormBuilder.Mobile.Core;

// Moves between screens; the app implements it with Shell routes.
public interface INavigator
{
    Task OpenFormAsync(ShareLink link, string title);
    Task OpenBatteryAsync(ShareLink link);

    // The public lists of one organisation.
    Task OpenFormListAsync(Guid tenant);
    Task OpenBatteryListAsync(Guid tenant);
}
