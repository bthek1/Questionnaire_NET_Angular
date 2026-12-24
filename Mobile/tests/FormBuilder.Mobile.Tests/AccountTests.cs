using System.Net;
using FormBuilder.Mobile.Core;
using FormBuilder.Mobile.Core.Accounts;

namespace FormBuilder.Mobile.Tests;

// The texts are those of the web's sign-in and account pages (Frontend/auth, pages/account).
public class AccountTests
{
    private readonly FakeNavigator _navigator = new();

    private static HttpResponseMessage Problem(string detail, HttpStatusCode status = HttpStatusCode.BadRequest) =>
        FakeHandler.Json($$"""{"detail":"{{detail}}"}""", status);

    private static HttpResponseMessage Config(bool on) => FakeHandler.Json($$"""{"allowRegistration":{{(on ? "true" : "false")}}}""");

    private SignInViewModel SignIn(FakeServer s) => new(s.Connections, s.Settings, s.Build, _navigator);
    private RegisterViewModel Register(FakeServer s) => new(s.Connections, s.Settings, s.Build, _navigator);
    private ForgotPasswordViewModel Forgot(FakeServer s) => new(s.Connections, s.Settings, s.Build, _navigator);
    private ResetPasswordViewModel Reset(FakeServer s) => new(s.Connections, s.Settings, s.Build, _navigator);
    private AccountViewModel Account(FakeServer s) => new(s.Connections, s.Settings, s.Build, _navigator);

    [Theory]
    [InlineData("", "Enter your email.")]
    [InlineData("ann", "Enter a valid email address.")]
    [InlineData("ann@", "Enter a valid email address.")]
    [InlineData(" ann@example.com ", null)]
    public async Task Checks_the_email_before_sending(string text, string? error)
    {
        var server = new FakeServer(signedIn: false);
        var vm = SignIn(server);
        vm.Email.Text = text;
        await vm.SubmitCommand.ExecuteAsync(null);
        Assert.Equal(error, vm.Email.Error);
        Assert.Equal("Enter your password.", vm.Password.Error);
        Assert.Empty(server.Requests);
    }

    [Fact]
    public async Task A_message_follows_what_is_typed_after_the_first_submit()
    {
        var vm = Register(new FakeServer(signedIn: false));
        vm.Password.Text = "short";
        Assert.False(vm.Password.HasError);
        await vm.SubmitCommand.ExecuteAsync(null);
        Assert.Equal("Use at least 12 characters.", vm.Password.Error);
        vm.Password.Text = "";
        Assert.Equal("Choose a password.", vm.Password.Error);
        vm.Password.Text = "twelve chars";
        Assert.False(vm.Password.HasError);
    }

    [Fact]
    public async Task Signs_in_and_goes_back_to_the_screen_that_asked()
    {
        var server = new FakeServer(signedIn: false);
        var vm = SignIn(server);
        (vm.Email.Text, vm.Password.Text) = (" a@example.com ", " p ");
        Assert.Equal("Sign in", vm.SubmitLabel);
        await vm.SubmitCommand.ExecuteAsync(null);
        Assert.Equal("""{"email":"a@example.com","password":" p "}""", server.Requests.First().Body);
        Assert.True(server.Session.IsSignedIn);
        Assert.Equal(1, _navigator.Closed);
        Assert.False(vm.HasError || vm.IsBusy);
    }

    [Fact]
    public async Task Stays_on_the_sign_in_screen_with_the_message()
    {
        var server = new FakeServer(signedIn: false) { Answer = _ => Problem("Failed", HttpStatusCode.Unauthorized) };
        var vm = SignIn(server);
        (vm.Email.Text, vm.Password.Text) = ("a@example.com", "wrong");
        await vm.SubmitCommand.ExecuteAsync(null);
        Assert.Equal("Wrong email or password.", vm.Error);
        server.Answer = _ => throw new HttpRequestException("offline");
        await vm.SubmitCommand.ExecuteAsync(null);
        Assert.Equal("Could not reach the server.", vm.Error);
        server.Answer = _ => new(HttpStatusCode.OK);
        server.Email = null;
        await vm.SubmitCommand.ExecuteAsync(null);
        Assert.Equal("Could not sign in. Try again.", vm.Error);
        Assert.Equal(0, _navigator.Closed);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Offers_to_register_only_when_registration_is_on(bool on)
    {
        var server = new FakeServer(signedIn: false) { Answer = _ => Config(on) };
        var (signIn, register, account) = (SignIn(server), Register(server), Account(server));
        Assert.False(register.IsOn || register.IsOff);
        await signIn.LoadCommand.ExecuteAsync(null);
        await register.LoadCommand.ExecuteAsync(null);
        await account.LoadCommand.ExecuteAsync(null);
        Assert.Equal((on, on, !on, on), (signIn.CanRegister, register.IsOn, register.IsOff, account.CanRegister));
    }

    [Fact]
    public async Task No_answer_about_registration_reads_as_off()
    {
        var register = Register(new FakeServer(signedIn: false) { Answer = _ => new(HttpStatusCode.InternalServerError) });
        await register.LoadCommand.ExecuteAsync(null);
        Assert.True(register.IsOff);
    }

    [Fact]
    public async Task Registers_then_signs_in_with_the_same_details()
    {
        var server = new FakeServer(signedIn: false);
        var vm = Register(server);
        (vm.Email.Text, vm.Password.Text) = ("a@example.com", "a long password");
        await vm.SubmitCommand.ExecuteAsync(null);
        Assert.Equal(["POST /api/auth/register", FakeServer.Calls.Login, FakeServer.Calls.Token], server.Requests.Select(r => r.Call));
        Assert.Equal(1, _navigator.Closed);
    }

    [Fact]
    public async Task Shows_why_an_account_was_not_created()
    {
        var server = new FakeServer(signedIn: false)
        {
            Answer = _ => FakeHandler.Json("""{"errors":{"DuplicateUserName":["Username 'a@example.com' is already taken."]}}""", HttpStatusCode.BadRequest),
        };
        var vm = Register(server);
        (vm.Email.Text, vm.Password.Text) = ("a@example.com", "a long password");
        await vm.SubmitCommand.ExecuteAsync(null);
        Assert.Equal("Username 'a@example.com' is already taken.", vm.Error);
        Assert.Single(server.Requests);
    }

    [Fact]
    public async Task Sends_a_reset_code_and_leads_to_the_next_screen_with_the_email()
    {
        var server = new FakeServer(signedIn: false);
        var vm = Forgot(server);
        vm.Email.Text = "a@example.com ";
        await vm.SubmitCommand.ExecuteAsync(null);
        Assert.Equal(("POST /api/auth/forgotPassword", """{"email":"a@example.com"}"""), Assert.Single(server.Requests));
        Assert.True(vm.IsDone && !vm.IsOpen);
        Assert.Equal("If a@example.com has an account with a confirmed email, a reset code is on its way.", vm.SentText);
        await vm.ResetPasswordCommand.ExecuteAsync(null);
        Assert.Equal((SignInScreen.ResetPassword, "a@example.com"), (_navigator.SignIn.Single(), _navigator.SignInEmail));
    }

    [Fact]
    public async Task Resets_the_password_with_the_code()
    {
        var server = new FakeServer(signedIn: false) { Answer = _ => Problem("Invalid token.") };
        var vm = Reset(server);
        await vm.SubmitCommand.ExecuteAsync(null);
        Assert.Equal(("Enter your email.", "Paste the code from the email.", "Choose a password."), (vm.Email.Error, vm.Code.Error, vm.Password.Error));
        (vm.Email.Text, vm.Code.Text, vm.Password.Text) = ("a@example.com", " c0de\n", "a long password");
        await vm.SubmitCommand.ExecuteAsync(null);
        Assert.Equal("That code is wrong or has expired.", vm.Error);
        server.Answer = _ => new(HttpStatusCode.OK);
        await vm.SubmitCommand.ExecuteAsync(null);
        Assert.True(vm.IsDone && !vm.HasError);
        Assert.Contains("\"resetCode\":\"c0de\"", server.Requests.Last().Body);
        await vm.SignInCommand.ExecuteAsync(null);
        Assert.Equal((SignInScreen.SignIn, "a@example.com"), (_navigator.SignIn.Single(), _navigator.SignInEmail));
    }

    [Fact]
    public async Task The_sign_in_screen_leads_to_the_others()
    {
        var vm = SignIn(new FakeServer(signedIn: false));
        await vm.RegisterCommand.ExecuteAsync(null);
        await vm.ForgotPasswordCommand.ExecuteAsync(null);
        Assert.Equal([SignInScreen.Register, SignInScreen.ForgotPassword], _navigator.SignIn);
    }

    private static HttpResponseMessage Info(bool confirmed) =>
        FakeHandler.Json($$"""{"email":"a@example.com","isEmailConfirmed":{{(confirmed ? "true" : "false")}}}""");

    [Fact]
    public async Task The_account_shows_the_email_and_resends_its_confirmation()
    {
        var server = new FakeServer { Answer = r => r.Method == HttpMethod.Get ? Info(false) : new(HttpStatusCode.OK) };
        var vm = Account(server);
        Assert.False(vm.IsSignedIn || vm.IsSignedOut);
        await vm.LoadCommand.ExecuteAsync(null);
        Assert.Equal(("a@example.com", true, true), (vm.Email, vm.IsSignedIn, vm.CanResend));

        await vm.ResendCommand.ExecuteAsync(null);
        Assert.Equal(("POST /api/auth/resendConfirmationEmail", """{"email":"a@example.com"}"""), server.Requests.Last());
        Assert.True(vm.ShowsResent && !vm.CanResend);

        server.Answer = _ => Info(true);
        await vm.LoadCommand.ExecuteAsync(null);
        Assert.True(vm.IsConfirmed);
        Assert.False(vm.NeedsConfirmation || vm.ShowsResent);
    }

    [Fact]
    public async Task The_account_says_when_it_does_not_load_or_the_email_is_not_sent()
    {
        var server = new FakeServer { Answer = _ => new(HttpStatusCode.InternalServerError) };
        var vm = Account(server);
        await vm.LoadCommand.ExecuteAsync(null);
        Assert.Equal((true, "Could not load your account."), (vm.IsSignedIn, vm.LoadError));
        await vm.ResendCommand.ExecuteAsync(null);
        Assert.Equal(("The server answered 500.", false), (vm.LoadError, vm.IsResent));
    }

    [Fact]
    public async Task Changes_the_password()
    {
        var server = new FakeServer { Answer = r => r.Method == HttpMethod.Get ? Info(true) : Problem("Incorrect password.") };
        var vm = Account(server);
        await vm.LoadCommand.ExecuteAsync(null);
        await vm.SubmitCommand.ExecuteAsync(null);
        Assert.Equal(("Enter your current password.", "Choose a new password."), (vm.Current.Error, vm.Next.Error));
        (vm.Current.Text, vm.Next.Text) = ("wrong", "a long password");
        await vm.SubmitCommand.ExecuteAsync(null);
        Assert.Equal("Your current password is wrong.", vm.Error);
        server.Answer = _ => Info(true);
        await vm.SubmitCommand.ExecuteAsync(null);
        Assert.Equal((true, "", "", false), (vm.IsDone, vm.Current.Text, vm.Next.Text, vm.Next.HasError));
        Assert.Equal("""{"newPassword":"a long password","oldPassword":"wrong"}""", server.Requests.Last().Body);
    }

    [Fact]
    public async Task A_session_that_ended_leaves_the_account_for_the_sign_in_buttons()
    {
        var server = new FakeServer { Answer = _ => Info(true) };
        var vm = Account(server);
        await vm.LoadCommand.ExecuteAsync(null);
        (vm.Current.Text, vm.Next.Text) = ("old", "a long password");
        server.Email = null;
        server.Answer = r => r.RequestUri!.AbsolutePath.EndsWith("config") ? Config(true) : FakeHandler.Json(FakeServer.Expired, HttpStatusCode.Unauthorized);
        await vm.SubmitCommand.ExecuteAsync(null);
        Assert.Equal((true, true, "", null, false), (vm.IsSignedOut, vm.CanRegister, vm.Current.Text, vm.Error, vm.IsDone));
        await vm.SignInCommand.ExecuteAsync(null);
        await vm.RegisterCommand.ExecuteAsync(null);
        Assert.Equal([SignInScreen.SignIn, SignInScreen.Register], _navigator.SignIn);
    }

    [Fact]
    public async Task Signs_out_after_the_open_forms_are_closed()
    {
        var server = new FakeServer { Answer = _ => Info(true) };
        var vm = Account(server);
        await vm.LoadCommand.ExecuteAsync(null);
        var signedInAtClose = false;
        _navigator.FormsClosed = () => signedInAtClose = server.Session.IsSignedIn && server.Count(FakeServer.Calls.Logout) == 0;
        await vm.SignOutCommand.ExecuteAsync(null);
        Assert.True(signedInAtClose);
        Assert.Equal((false, true, false), (server.Session.IsSignedIn, vm.IsSignedOut, vm.IsSigningOut));
    }
}
