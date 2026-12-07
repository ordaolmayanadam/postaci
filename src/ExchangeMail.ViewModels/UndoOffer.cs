using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ExchangeMail.ViewModels;

/// <summary>
/// "“Kemal Aksoy” deleted · Undo" after deleting a contact or an event, as the mail list offers after a delete: the
/// item went to Deleted Items without a question, and Undo puts it back while the offer lasts
/// (<see cref="MainViewModel.UndoOffered"/>).
/// </summary>
public sealed partial class UndoOffer : ObservableObject
{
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
            await Task.Delay(MainViewModel.UndoOffered, ct);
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
