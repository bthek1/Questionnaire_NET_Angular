using FormBuilder.Mobile.Core.Lists;

namespace FormBuilder.Mobile.Pages;

public partial class BatteriesPage : ListPage
{
	// The list of one organisation; the tab holds the list of all of them.
	public const string Route = "organisation-batteries";

	public BatteriesPage(BatteryListViewModel model)
	{
		InitializeComponent();
		Use(model, Rows);
	}
}
