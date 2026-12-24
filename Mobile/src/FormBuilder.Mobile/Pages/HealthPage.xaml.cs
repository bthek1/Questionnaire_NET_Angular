using FormBuilder.Mobile.Core.ViewModels;

namespace FormBuilder.Mobile.Pages;

public partial class HealthPage : ContentPage
{
	public HealthPage(HealthViewModel model)
	{
		InitializeComponent();
		BindingContext = model;
	}

	private async void OnSurveyCheck(object? sender, EventArgs e) => await Shell.Current.GoToAsync(SurveyCheckPage.Route);
}
