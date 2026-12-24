using FormBuilder.Mobile.Core.Accounts;

namespace FormBuilder.Mobile.Pages;

public partial class ResetPasswordPage : SignInFormPage
{
	public ResetPasswordPage(ResetPasswordViewModel model)
	{
		InitializeComponent();
		BindingContext = model;
	}
}
