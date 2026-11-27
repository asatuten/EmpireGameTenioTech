using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Empire.App.Services;

namespace Empire.App.ViewModels;

public sealed partial class SettingsViewModel(AppSettings settings, DeviceIdentity identity) : ObservableObject
{
    public IReadOnlyList<string> ThemeOptions { get; } = ["Match system", "Light", "Dark"];

    [ObservableProperty] public partial string ServerUrl { get; set; } = settings.ServerUrl;
    [ObservableProperty] public partial string? Status { get; set; }
    [ObservableProperty] public partial bool IsTesting { get; set; }
    [ObservableProperty] public partial int ThemeIndex { get; set; } = (int)settings.Theme;
    [ObservableProperty] public partial string DeviceId { get; set; } = "";

    public string DefaultUrl => AppSettings.DefaultServerUrl;
    public string Version => $"Version {AppInfo.Current.VersionString} ({AppInfo.Current.BuildString})";

    public async Task LoadAsync()
    {
        var id = await identity.GetAsync();
        DeviceId = $"Device ID: {id[..8]}…";
    }

    partial void OnThemeIndexChanged(int value)
    {
        if (value >= 0) settings.Theme = (ThemeChoice)value;
    }

    [RelayCommand]
    private void Save()
    {
        if (!Uri.TryCreate(ServerUrl.Trim(), UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
        {
            Status = "Enter a full URL, like https://empire.example.com";
            return;
        }
        settings.ServerUrl = uri.ToString();
        ServerUrl = settings.ServerUrl;
        Status = "Saved. New rooms will use this server.";
    }

    [RelayCommand]
    private void Reset()
    {
        settings.ResetServerUrl();
        ServerUrl = settings.ServerUrl;
        Status = "Reset to the default server.";
    }

    [RelayCommand]
    private async Task TestAsync()
    {
        IsTesting = true;
        Status = null;
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(6) };
            var response = await http.GetAsync(ServerUrl.Trim().TrimEnd('/') + "/health");
            Status = response.IsSuccessStatusCode ? "✓ Server is reachable." : $"Server answered {(int)response.StatusCode}.";
        }
        catch (Exception ex)
        {
            Status = $"✗ Couldn't reach server: {ex.Message}";
        }
        finally { IsTesting = false; }
    }
}
