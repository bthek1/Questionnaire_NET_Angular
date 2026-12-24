using FormBuilder.Mobile.Core.Accounts;

namespace FormBuilder.Mobile.Pages;

// What the four sign-in screens share: the email that the screen before it passed on.
public abstract class SignInFormPage : ContentPage, IQueryAttributable
{
	public void ApplyQueryAttributes(IDictionary<string, object> query)
	{
		if (BindingContext is SignInForm form && query.TryGetValue("email", out var email)) form.Email.Text = email as string ?? "";
	}
}
