namespace FormBuilder.Mobile.Core.Bridge;

// What a file question accepts, as the phone's file picker wants it. The page gives the `accept`
// attribute of the input: extensions (".pdf"), MIME types ("image/*"), or both.
public static class FileAccept
{
    public const string Anything = "*/*";

    // `typeOf` gives the MIME type of an extension without its dot, or null. An unknown extension
    // means every file: the page itself refuses a wrong one, but a hidden file cannot be chosen.
    public static string[] MimeTypes(IEnumerable<string>? accept, Func<string, string?> typeOf)
    {
        var types = new List<string>();
        foreach (var item in (accept ?? []).SelectMany(a => a.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)))
        {
            var type = item.StartsWith('.') ? typeOf(item[1..].ToLowerInvariant()) : item.Contains('/') ? item : null;
            if (type is null) return [Anything];
            if (!types.Contains(type)) types.Add(type);
        }
        return types.Count == 0 ? [Anything] : [.. types];
    }
}
