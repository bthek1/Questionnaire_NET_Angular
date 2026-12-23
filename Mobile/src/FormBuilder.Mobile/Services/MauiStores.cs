using FormBuilder.Mobile.Core;
using FormBuilder.Mobile.Core.Session;

namespace FormBuilder.Mobile.Services;

public sealed class SecureSecretStore : ISecretStore
{
    public Task<string?> GetAsync(string key) => SecureStorage.Default.GetAsync(key);
    public Task SetAsync(string key, string value) => SecureStorage.Default.SetAsync(key, value);
    public void Remove(string key) => SecureStorage.Default.Remove(key);
}

public sealed class PreferenceSettings : ISettings
{
    public string? Get(string key) => Preferences.Default.Get<string?>(key, null);
    public void Set(string key, string value) => Preferences.Default.Set(key, value);
}
