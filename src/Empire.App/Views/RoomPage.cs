using Empire.App.ViewModels;

namespace Empire.App.Views;

/// <summary>Base for in-room screens: activates the view model while visible and blocks the back gesture.</summary>
public abstract class RoomPage : ContentPage
{
    protected RoomPage(RoomViewModel viewModel)
    {
        BindingContext = viewModel;
        Shell.SetBackButtonBehavior(this, new BackButtonBehavior { IsVisible = false, IsEnabled = false });
        ToolbarItems.Add(new ToolbarItem { Text = "Leave", Command = viewModel.LeaveCommand, Order = ToolbarItemOrder.Primary });
        SemanticProperties.SetDescription(ToolbarItems[0], "Leave room");
    }

    protected RoomViewModel RoomViewModel => (RoomViewModel)BindingContext;

    protected override void OnAppearing()
    {
        base.OnAppearing();
        RoomViewModel.Activate();
    }

    protected override void OnDisappearing()
    {
        RoomViewModel.Deactivate();
        base.OnDisappearing();
    }
}
