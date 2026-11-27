using Empire.App.ViewModels;

namespace Empire.App.Views;

public partial class HomePage : ContentPage
{
    private readonly HomeViewModel _vm;

    public HomePage(HomeViewModel vm)
    {
        InitializeComponent();
        BindingContext = _vm = vm;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        _vm.Refresh();
        Crown.Rotation = -8;
        await Crown.RotateToAsync(0, 600, Easing.SpringOut);
        await _vm.TryAutoJoinAsync();
    }
}
