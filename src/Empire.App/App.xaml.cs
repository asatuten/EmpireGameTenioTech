using Empire.App.Services;

namespace Empire.App;

public partial class App : Application
{
    private readonly AppShell _shell;
    private readonly GameClient _client;

    public App(AppShell shell, AppSettings settings, GameClient client)
    {
        InitializeComponent();
        _shell = shell;
        _client = client;
        settings.ApplyTheme();
    }

    protected override Window CreateWindow(IActivationState? activationState)
    {
        var window = new Window(_shell);
        window.Resumed += async (_, _) => await _client.ResumeAsync();
        return window;
    }
}
