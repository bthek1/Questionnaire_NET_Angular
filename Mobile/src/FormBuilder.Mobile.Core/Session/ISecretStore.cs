namespace FormBuilder.Mobile.Core.Session;

// SecureStorage in the app, a dictionary in tests.
public interface ISecretStore
{
    Task<string?> GetAsync(string key);
    Task SetAsync(string key, string value);
    void Remove(string key);
}
