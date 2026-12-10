using ExchangeMail.Core.Ews;
using ExchangeMail.Core.Models;

namespace ExchangeMail.ViewModels;

/// <summary>
/// Keeps an EWS streaming subscription open so changes arrive within seconds instead of at the next poll.
/// Reconnects when the server closes the connection, subscribes again when the subscription is lost and backs off
/// while the server is unreachable; the regular poll keeps working the whole time as a safety net.
/// </summary>
public sealed class MailboxWatcher(EwsClient client)
{
    /// <summary>Exchange closes a streaming connection after this many minutes; we reconnect right away.</summary>
    public int ConnectionMinutes { get; init; } = 10;

    public TimeSpan FirstRetryDelay { get; init; } = TimeSpan.FromSeconds(15);
    public TimeSpan MaxRetryDelay { get; init; } = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Raised with each batch of events. An empty batch after a reconnect means changes may have been missed while
    /// disconnected, so the listener should refresh anyway.
    /// </summary>
    public event EventHandler<IReadOnlyList<MailboxEvent>>? Changed;

    public bool IsConnected { get; private set; }

    // Cancelled by Wake: ends the current connection or wait, not the watcher.
    private CancellationTokenSource? _round;

    /// <summary>
    /// The network came back or the computer woke up: connects again now instead of after the back-off, and drops a
    /// connection that may have died during sleep (it would otherwise wait for a server that is no longer there).
    /// </summary>
    public void Wake()
    {
        try { _round?.Cancel(); }
        catch (ObjectDisposedException) { }
    }

    public async Task RunAsync(CancellationToken ct)
    {
        var delay = FirstRetryDelay;
        var hadOutage = false;
        while (!ct.IsCancellationRequested)
        {
            using var round = CancellationTokenSource.CreateLinkedTokenSource(ct);
            _round = round;
            var woken = false;
            try
            {
                var subscription = await client.SubscribeToStreamingAsync(round.Token);
                IsConnected = true;
                Diagnostics.Log("Streaming notifications connected");
                if (hadOutage) Changed?.Invoke(this, []);
                hadOutage = false;
                delay = FirstRetryDelay;
                while (!round.IsCancellationRequested)
                    await client.ReceiveStreamingEventsAsync(subscription, ConnectionMinutes, events => Changed?.Invoke(this, events), round.Token);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (OperationCanceledException)
            {
                woken = true;
            }
            catch (EwsAuthenticationException ex)
            {
                // The password was refused: trying again could lock the account. Signing in again starts a new watcher.
                Diagnostics.Log("Streaming notifications stopped", ex);
                break;
            }
            catch (Exception ex) when (ex is EwsException or HttpRequestException or IOException)
            {
                // Lost subscription, server restart, network or a proxy that cuts long requests: try again later.
                Diagnostics.Log($"Streaming notifications (retry in {delay.TotalSeconds:0} s)", ex);
            }

            IsConnected = false;
            hadOutage = true;
            if (!woken)
            {
                try
                {
                    await Task.Delay(delay, round.Token);
                    delay = TimeSpan.FromTicks(Math.Min(delay.Ticks * 2, MaxRetryDelay.Ticks));
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    break;
                }
                catch (OperationCanceledException)
                {
                    woken = true;
                }
            }
            if (woken)
            {
                Diagnostics.Log("Streaming notifications: reconnecting now (network or wake-up)");
                delay = FirstRetryDelay;
            }
        }
        _round = null;
        IsConnected = false;
    }
}
