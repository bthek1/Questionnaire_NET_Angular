using FormBuilder.Mobile.Core.Accounts;

namespace FormBuilder.Mobile.Pages;

public partial class ForgotPasswordPage : SignInFormPage
{
	public ForgotPasswordPage(ForgotPasswordViewModel model)
	{
		InitializeComponent();
		BindingContext = model;
	}
}
