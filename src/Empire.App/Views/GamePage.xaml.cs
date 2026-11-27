using Empire.App.ViewModels;

namespace Empire.App.Views;

public partial class GamePage : RoomPage
{
    private readonly GameViewModel _vm;
    private int _toastGeneration;

    public GamePage(GameViewModel vm) : base(vm)
    {
        InitializeComponent();
        _vm = vm;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        _vm.TurnStarted += OnTurnStarted;
        _vm.GuessResolved += OnGuessResolved;
        _vm.ToastRaised += OnToast;
    }

    protected override void OnDisappearing()
    {
        _vm.TurnStarted -= OnTurnStarted;
        _vm.GuessResolved -= OnGuessResolved;
        _vm.ToastRaised -= OnToast;
        base.OnDisappearing();
    }

    private async void OnTurnStarted(object? sender, EventArgs e)
    {
        TurnBanner.AbortAnimation("pop");
        await TurnBanner.ScaleToAsync(1.04, 120, Easing.CubicOut);
        await TurnBanner.ScaleToAsync(1.0, 260, Easing.SpringOut);
    }

    private async void OnGuessResolved(object? sender, bool correct)
    {
        if (correct)
        {
            // Absorption: the empire list contracts and springs back as the conquered empire folds in.
            EmpireList.Opacity = 0.5;
            await Task.WhenAll(EmpireList.FadeToAsync(1, 450), EmpireList.ScaleToAsync(0.96, 120));
            await EmpireList.ScaleToAsync(1.0, 380, Easing.SpringOut);
        }
        else
        {
            for (var i = 0; i < 2; i++)
            {
                await EmpireList.TranslateToAsync(-8, 0, 50);
                await EmpireList.TranslateToAsync(8, 0, 50);
            }
            await EmpireList.TranslateToAsync(0, 0, 50);
        }
    }

    private async void OnToast(object? sender, EventArgs e)
    {
        var generation = ++_toastGeneration;
        SemanticScreenReader.Default.Announce(_vm.ToastText);
        Toast.TranslationY = 20;
        await Task.WhenAll(Toast.FadeToAsync(1, 200), Toast.TranslateToAsync(0, 0, 250, Easing.CubicOut));
        await Task.Delay(4000);
        if (generation == _toastGeneration) await Toast.FadeToAsync(0, 400);
    }
}
