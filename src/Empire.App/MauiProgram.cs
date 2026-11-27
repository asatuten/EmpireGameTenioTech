using CommunityToolkit.Maui;
using Empire.App.Services;
using Empire.App.ViewModels;
using Empire.App.Views;

namespace Empire.App;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder();
        builder
            .UseMauiApp<App>()
            .UseMauiCommunityToolkit()
            .ConfigureFonts(fonts =>
            {
                fonts.AddFont("OpenSans-Regular.ttf", "OpenSansRegular");
                fonts.AddFont("OpenSans-Semibold.ttf", "OpenSansSemibold");
            });

        var s = builder.Services;
        s.AddSingleton(Preferences.Default);
        s.AddSingleton(SecureStorage.Default);
        s.AddSingleton(HapticFeedback.Default);
        s.AddSingleton(Share.Default);

        s.AddSingleton<AppSettings>();
        s.AddSingleton<DeviceIdentity>();
        s.AddSingleton<GameClient>();
        s.AddSingleton<HistoryStore>();
        s.AddSingleton<Feedback>();
        s.AddSingleton<NavigationCoordinator>();
        s.AddSingleton<AppShell>();

        s.AddTransient<HomeViewModel>().AddTransient<HomePage>();
        s.AddTransient<LobbyViewModel>().AddTransient<LobbyPage>();
        s.AddTransient<SubmitViewModel>().AddTransient<SubmitPage>();
        s.AddTransient<RevealViewModel>().AddTransient<RevealPage>();
        s.AddTransient<GameViewModel>().AddTransient<GamePage>();
        s.AddTransient<RoundOverViewModel>().AddTransient<RoundOverPage>();
        s.AddTransient<HistoryViewModel>().AddTransient<HistoryPage>();
        s.AddTransient<SettingsViewModel>().AddTransient<SettingsPage>();

        return builder.Build();
    }
}
