using FormBuilder.Mobile.Core.Accounts;

namespace FormBuilder.Mobile.Pages;

public partial class RegisterPage : SignInFormPage
{
	public RegisterPage(RegisterViewModel model)
	{
		InitializeComponent();
		BindingContext = model;
		model.LoadCommand.Execute(null);
	}
}
