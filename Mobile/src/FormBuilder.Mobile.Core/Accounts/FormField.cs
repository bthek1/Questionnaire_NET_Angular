using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.ComponentModel;

namespace FormBuilder.Mobile.Core.Accounts;

// A text field with its validation message. It shows one from the first submit on, and then
// follows what is typed.
public sealed partial class FormField(params (Func<string, bool> IsValid, string Message)[] rules) : ObservableObject
{
    // The backend's rule (NIST SP 800-63B): length only, no character classes.
    public const int MinPassword = 12;

    private bool _checked;

    [ObservableProperty]
    public partial string Text { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    public partial string? Error { get; private set; }

    public bool HasError => Error is not null;

    public bool Check()
    {
        _checked = true;
        Error = rules.FirstOrDefault(r => !r.IsValid(Text)).Message;
        return Error is null;
    }

    public void Reset()
    {
        _checked = false;
        Text = "";
        Error = null;
    }

    partial void OnTextChanged(string value)
    {
        if (_checked) Check();
    }

    public static FormField Email() => new(
        (t => t.Trim() != "", "Enter your email."),
        (t => EmailPattern.IsMatch(t.Trim()), "Enter a valid email address."));

    public static FormField Required(string message) => new((t => t.Trim() != "", message));

    // Not trimmed: a space is part of a password.
    public static FormField Password(string message) => new((t => t != "", message));

    public static FormField NewPassword(string message) => new(
        (t => t != "", message),
        (t => t.Length >= MinPassword, $"Use at least {MinPassword} characters."));

    // The pattern of Angular's email validator, so both apps accept the same addresses.
    [GeneratedRegex(@"^(?=.{1,254}$)(?=.{1,64}@)[a-zA-Z0-9!#$%&'*+/=?^_`{|}~-]+(?:\.[a-zA-Z0-9!#$%&'*+/=?^_`{|}~-]+)*@[a-zA-Z0-9](?:[a-zA-Z0-9-]{0,61}[a-zA-Z0-9])?(?:\.[a-zA-Z0-9](?:[a-zA-Z0-9-]{0,61}[a-zA-Z0-9])?)*$")]
    private static partial Regex EmailPattern { get; }
}
