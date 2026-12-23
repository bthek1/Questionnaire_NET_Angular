using FormBuilder.Mobile.Core.ViewModels;

namespace FormBuilder.Mobile.Pages;

public partial class HealthPage : ContentPage
{
	public HealthPage(HealthViewModel model)
	{
		InitializeComponent();
		BindingContext = model;
	}
}
