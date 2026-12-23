namespace FormBuilder.Mobile.Core;

// Preferences in the app, a dictionary in tests. Not for secrets: see Session.ISecretStore.
public interface ISettings
{
    string? Get(string key);
    void Set(string key, string value);
}

// What the build decided: the default server, and whether plain http is allowed (debug only).
public sealed record BuildInfo(string DefaultServer, bool AllowPlainHttp);
