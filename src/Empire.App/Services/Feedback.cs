namespace Empire.App.Services;

/// <summary>Haptics and dialogs behind one seam so view models stay testable and platform-neutral.</summary>
public sealed class Feedback(IHapticFeedback haptics)
{
    public void YourTurn() => Try(() => haptics.Perform(HapticFeedbackType.LongPress));

    public async void CorrectGuess()
    {
        Try(() => haptics.Perform(HapticFeedbackType.LongPress));
        await Task.Delay(120);
        Try(() => haptics.Perform(HapticFeedbackType.LongPress));
    }

    public void WrongGuess() => Try(() => haptics.Perform(HapticFeedbackType.Click));

    public Task AlertAsync(string title, string message) =>
        Shell.Current?.DisplayAlertAsync(title, message, "OK") ?? Task.CompletedTask;

    public Task<bool> ConfirmAsync(string title, string message, string accept, string cancel = "Cancel") =>
        Shell.Current?.DisplayAlertAsync(title, message, accept, cancel) ?? Task.FromResult(false);

    private static void Try(Action a)
    {
        try { a(); } catch { /* haptics unsupported on this device */ }
    }
}
