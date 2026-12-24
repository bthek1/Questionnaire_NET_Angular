using FormBuilder.Mobile.Core.Bridge;

namespace FormBuilder.Mobile.Core.Links;

public enum LinkKind { Form, Battery }

// What a pasted or opened link names. Tenant is null for a link from before issue #22, which the
// API looks up (/api/share-links/{token}).
public sealed record ParsedLink(LinkKind Kind, Guid? Tenant, Guid Token)
{
    public ShareLink? Link => Tenant is { } tenant ? new ShareLink(tenant, Token) : null;
}

// The web's respondent paths (lib/share-links.ts): /o/<tenant>/take/<token>,
// /o/<tenant>/take-battery/<token>, and the old /take/<token> and /take-battery/<token>. The
// host is ignored: the app asks its own server, which answers "not found" for another's token.
public static class ShareLinkText
{
    public const string Scheme = "formbuilder";

    public static ParsedLink? Parse(string? text)
    {
        var path = PathOf(text?.Trim() ?? "");
        if (path is null) return null;
        var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries).Select(Uri.UnescapeDataString).ToArray();
        return parts switch
        {
            ["o", var tenant, var kind, var token] when Kind(kind) is { } k
                && Guid.TryParse(tenant, out var t) && Guid.TryParse(token, out var g) => new ParsedLink(k, t, g),
            [var kind, var token] when Kind(kind) is { } k && Guid.TryParse(token, out var g) => new ParsedLink(k, null, g),
            _ => null,
        };
    }

    private static LinkKind? Kind(string segment) => segment switch
    {
        "take" => LinkKind.Form,
        "take-battery" => LinkKind.Battery,
        _ => null,
    };

    private static string? PathOf(string text)
    {
        if (text.StartsWith('/')) return Cut(text);
        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri)) return null;
        // formbuilder://o/<tenant>/take/<token> puts "o" in the host; formbuilder:///o/... does not.
        if (uri.Scheme == Scheme) return uri.Host + uri.AbsolutePath;
        return uri.Scheme is "https" or "http" ? uri.AbsolutePath : null;
    }

    private static string Cut(string path) => path.Split('?', '#')[0];
}
