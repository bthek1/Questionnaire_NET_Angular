using FormBuilder.Mobile.Core;
using FormBuilder.Mobile.Core.Session;

namespace FormBuilder.Mobile.Services;

public sealed class SecureSecretStore : ISecretStore
{
#if IOS
    // iOS keeps the keychain of an app that was removed, and a new install would still be signed in.
    // The preferences go with the app.
    public SecureSecretStore()
    {
        const string installed = "installed";
        if (Preferences.Default.ContainsKey(installed)) return;
        SecureStorage.Default.RemoveAll();
        Preferences.Default.Set(installed, true);
    }

#endif
    public Task<string?> GetAsync(string key) => SecureStorage.Default.GetAsync(key);
    public Task SetAsync(string key, string value) => SecureStorage.Default.SetAsync(key, value);
    public void Remove(string key) => SecureStorage.Default.Remove(key);
}

public sealed class PreferenceSettings : ISettings
{
    public string? Get(string key) => Preferences.Default.Get<string?>(key, null);
    public void Set(string key, string value) => Preferences.Default.Set(key, value);
}
