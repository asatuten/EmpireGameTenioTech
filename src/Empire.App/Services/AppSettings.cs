using System.Reflection;

namespace Empire.App.Services;

public enum ThemeChoice { System, Light, Dark }

/// <summary>User preferences persisted with <see cref="Preferences"/>.</summary>
public sealed class AppSettings(IPreferences preferences)
{
    private const string ServerUrlKey = "server_url";
    private const string DisplayNameKey = "display_name";
    private const string LastRoomKey = "last_room";
    private const string ThemeKey = "theme";

    /// <summary>
    /// Debug: local dev server (the iOS simulator shares the Mac's localhost).
    /// Release: the URL baked in with -p:EmpireServerUrl=..., if any.
    /// </summary>
    public static string DefaultServerUrl
    {
        get
        {
#if DEBUG
            return "http://localhost:5080";
#else
            var baked = typeof(AppSettings).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
                .FirstOrDefault(a => a.Key == "EmpireServerUrl")?.Value;
            return string.IsNullOrWhiteSpace(baked) ? "http://localhost:5080" : baked.TrimEnd('/');
#endif
        }
    }

    public string ServerUrl
    {
        get => preferences.Get(ServerUrlKey, DefaultServerUrl);
        set => preferences.Set(ServerUrlKey, value.Trim().TrimEnd('/'));
    }

    public void ResetServerUrl() => preferences.Remove(ServerUrlKey);

    public string DisplayName
    {
        get => preferences.Get(DisplayNameKey, "");
        set => preferences.Set(DisplayNameKey, value.Trim());
    }

    /// <summary>The room we were last in, so we can offer to rejoin after the app is killed.</summary>
    public string? LastRoomCode
    {
        get => preferences.Get<string?>(LastRoomKey, null);
        set { if (value is null) preferences.Remove(LastRoomKey); else preferences.Set(LastRoomKey, value); }
    }

    public ThemeChoice Theme
    {
        get => (ThemeChoice)preferences.Get(ThemeKey, (int)ThemeChoice.System);
        set { preferences.Set(ThemeKey, (int)value); ApplyTheme(); }
    }

    public void ApplyTheme()
    {
        if (Application.Current is { } app)
            app.UserAppTheme = Theme switch { ThemeChoice.Light => AppTheme.Light, ThemeChoice.Dark => AppTheme.Dark, _ => AppTheme.Unspecified };
    }
}
