namespace FormBuilder.Mobile.Core;

// The origin that serves both APIs (`/api/auth` and the rest of `/api`), as the dev proxy does.
public sealed record ServerAddress(Uri Origin)
{
    // Debug builds may use plain http (the emulator reaches the host at http://10.0.2.2).
    // Release builds send the session cookie, so they refuse it.
    public static ServerAddress Parse(string text, bool allowPlainHttp)
    {
        if (!Uri.TryCreate(text.Trim(), UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
            throw new FormatException("Enter an address that starts with https://.");
        if (uri.Scheme == "http" && !allowPlainHttp)
            throw new FormatException("Only https:// addresses are allowed in this build.");
        return new ServerAddress(new Uri(uri.GetLeftPart(UriPartial.Authority)));
    }

    public override string ToString() => Origin.ToString().TrimEnd('/');
}
