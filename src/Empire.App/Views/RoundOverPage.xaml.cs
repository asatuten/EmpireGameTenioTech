using Empire.App.ViewModels;

namespace Empire.App.Views;

public partial class RoundOverPage : RoomPage
{
    public RoundOverPage(RoundOverViewModel vm) : base(vm) => InitializeComponent();

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        Trophy.Scale = 0.3;
        await Trophy.ScaleToAsync(1.0, 700, Easing.SpringOut);
    }
}
