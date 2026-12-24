using FormBuilder.Mobile.Core.Accounts;

namespace FormBuilder.Mobile.Pages;

public partial class SignInPage : SignInFormPage
{
	public SignInPage(SignInViewModel model)
	{
		InitializeComponent();
		BindingContext = model;
		model.LoadCommand.Execute(null);
	}
}
