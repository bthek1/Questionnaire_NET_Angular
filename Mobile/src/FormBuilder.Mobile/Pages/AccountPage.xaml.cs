using FormBuilder.Mobile.Core.Accounts;

namespace FormBuilder.Mobile.Pages;

public partial class AccountPage : ContentPage
{
	private readonly AccountViewModel _model;

	public AccountPage(AccountViewModel model)
	{
		InitializeComponent();
		BindingContext = _model = model;
	}

	protected override void OnAppearing()
	{
		base.OnAppearing();
		_model.LoadCommand.Execute(null);
	}
}
