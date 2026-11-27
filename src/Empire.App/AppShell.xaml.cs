using Empire.App.Services;
using Empire.App.Views;

namespace Empire.App;

public partial class AppShell : Shell
{
    private readonly NavigationCoordinator _nav;

    public AppShell(NavigationCoordinator nav)
    {
        _nav = nav;
        InitializeComponent();
        Routing.RegisterRoute(NavigationCoordinator.Lobby, typeof(LobbyPage));
        Routing.RegisterRoute(NavigationCoordinator.Submit, typeof(SubmitPage));
        Routing.RegisterRoute(NavigationCoordinator.Reveal, typeof(RevealPage));
        Routing.RegisterRoute(NavigationCoordinator.Game, typeof(GamePage));
        Routing.RegisterRoute(NavigationCoordinator.RoundOver, typeof(RoundOverPage));
        Routing.RegisterRoute(NavigationCoordinator.History, typeof(HistoryPage));
        Routing.RegisterRoute(NavigationCoordinator.Settings, typeof(SettingsPage));
    }

    protected override void OnNavigating(ShellNavigatingEventArgs args)
    {
        base.OnNavigating(args);
        // Room screens follow the server's phase; don't let a back swipe pop them out from under the game.
        if (_nav.InRoom && !_nav.IsNavigating && args.Source is ShellNavigationSource.Pop or ShellNavigationSource.PopToRoot)
            args.Cancel();
    }
}
