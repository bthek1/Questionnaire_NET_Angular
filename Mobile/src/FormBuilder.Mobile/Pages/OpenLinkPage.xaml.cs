using FormBuilder.Mobile.Core.Links;

namespace FormBuilder.Mobile.Pages;

public partial class OpenLinkPage : ContentPage
{
	public OpenLinkPage(OpenLinkViewModel model)
	{
		InitializeComponent();
		BindingContext = model;
	}
}
