using FormBuilder.Mobile.Core.Links;

namespace FormBuilder.Mobile.Pages;

public partial class OpenLinkPage : ContentPage
{
	private readonly OpenLinkViewModel _model;

	public OpenLinkPage(OpenLinkViewModel model)
	{
		InitializeComponent();
		BindingContext = _model = model;
	}

	protected override void OnAppearing()
	{
		base.OnAppearing();
		_model.ReturnCommand.Execute(null);
	}
}
