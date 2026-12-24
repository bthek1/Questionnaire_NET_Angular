using FormBuilder.Mobile.Core.Lists;

namespace FormBuilder.Mobile.Pages;

public partial class BatteriesPage : ListPage
{
	public BatteriesPage(BatteryListViewModel model)
	{
		InitializeComponent();
		Use(model, Rows);
	}
}
