using Empire.App.ViewModels;

namespace Empire.App.Views;

public partial class LobbyPage : RoomPage
{
    public LobbyPage(LobbyViewModel vm) : base(vm) => InitializeComponent();
}
