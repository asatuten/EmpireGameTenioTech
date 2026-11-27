using Empire.App.ViewModels;

namespace Empire.App.Views;

public partial class RevealPage : RoomPage
{
    private readonly RevealViewModel _vm;

    public RevealPage(RevealViewModel vm) : base(vm)
    {
        InitializeComponent();
        _vm = vm;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        _vm.FinalSecond += OnFinalSecond;
    }

    protected override void OnDisappearing()
    {
        _vm.FinalSecond -= OnFinalSecond;
        base.OnDisappearing();
    }

    private async void OnFinalSecond(object? sender, EventArgs e)
    {
        CountdownLabel.TextColor = Application.Current?.RequestedTheme == AppTheme.Dark ? Color.FromArgb("#FF7A70") : Color.FromArgb("#B3261E");
        await CountdownLabel.ScaleToAsync(1.35, 120, Easing.CubicOut);
        await CountdownLabel.ScaleToAsync(1.0, 300, Easing.SpringOut);
    }
}
