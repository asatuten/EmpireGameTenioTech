namespace Empire.App.Services;

/// <summary>A per-install GUID used to reclaim a seat after a disconnect.</summary>
public sealed class DeviceIdentity(ISecureStorage secureStorage, IPreferences preferences)
{
    private const string Key = "device_id";
    private string? _cached;

    public async Task<string> GetAsync()
    {
        if (_cached is not null) return _cached;
        try
        {
            _cached = await secureStorage.GetAsync(Key);
            if (_cached is null)
            {
                _cached = Guid.NewGuid().ToString("N");
                await secureStorage.SetAsync(Key, _cached);
            }
        }
        catch (Exception)
        {
            // SecureStorage can be unavailable (e.g. simulator without keychain entitlement); fall back to preferences.
            _cached = preferences.Get<string?>(Key, null);
            if (_cached is null)
            {
                _cached = Guid.NewGuid().ToString("N");
                preferences.Set(Key, _cached);
            }
        }
        return _cached;
    }
}
