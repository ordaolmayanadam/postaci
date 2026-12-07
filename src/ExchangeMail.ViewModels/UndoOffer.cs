using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ExchangeMail.ViewModels;

/// <summary>
/// "“Kemal Aksoy” deleted · Undo" after a delete or a move (mail, a contact, an event): it was done without a
/// question, and Undo puts it back while the offer lasts (<see cref="Lasts"/>).
/// </summary>
public sealed partial class UndoOffer : ObservableObject
{
    /// <summary>How long Undo is offered.</summary>
    public static readonly TimeSpan Lasts = TimeSpan.FromSeconds(10);

    private Func<Task>? _undo;
    private CancellationTokenSource? _cts;

    /// <summary>What was done ("“Kemal Aksoy” deleted") while it can be undone; else null.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOpen))]
    private string? _text;

    public bool IsOpen => Text is not null;

    /// <summary>Offers <paramref name="undo"/> under <paramref name="text"/>, in place of an earlier offer.</summary>
    public void Offer(string text, Func<Task> undo)
    {
        _cts?.Cancel();
        var cts = _cts = new CancellationTokenSource();
        _undo = undo;
        Text = text;
        _ = CloseLaterAsync(cts.Token);
    }

    private async Task CloseLaterAsync(CancellationToken ct)
    {
        try
        {
            await Task.Delay(Lasts, ct);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        Dismiss();
    }

    /// <summary>The offer goes (its time is up, or it was closed).</summary>
    [RelayCommand]
    public void Dismiss()
    {
        _cts?.Cancel();
        _undo = null;
        Text = null;
    }

    [RelayCommand]
    private async Task UndoAsync()
    {
        if (_undo is not { } undo) return;
        Dismiss();
        await undo();
    }
}
