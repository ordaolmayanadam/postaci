using ExchangeMail.Core.Ews;
using ExchangeMail.Core.Models;
using ExchangeMail.Demo;

namespace ExchangeMail.Core.Tests;

/// <summary>
/// --demo-incoming: mail arrives in the demo inbox and the streaming connection reports it, so long runs of the demo
/// see notifications and list updates like with a server; the arrived mail stays at a few messages.
/// </summary>
public class DemoArrivalTests
{
    [Fact]
    public async Task Arriving_mail_is_reported_on_the_streaming_connection()
    {
        var handler = new DemoEwsHandler(new DemoMailbox("tr"));
        using var client = new EwsClient(DemoEwsHandler.EwsUrl, handler);
        var subscription = await client.SubscribeToStreamingAsync(TestContext.Current.CancellationToken);
        var received = new TaskCompletionSource<IReadOnlyList<MailboxEvent>>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(10));

        var listening = client.ReceiveStreamingEventsAsync(subscription, 30, events => received.TrySetResult(events), cts.Token);
        await Task.Delay(200, cts.Token); // the connection is open
        handler.Arrive(keep: 5);

        var events = await received.Task.WaitAsync(cts.Token);
        Assert.Contains(events, e => e is { Kind: MailboxEventKind.NewMail, ParentFolderId: "inbox" });
        await cts.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => listening);
    }

    [Fact]
    public void Only_the_last_arrivals_stay()
    {
        var mailbox = new DemoMailbox("tr");
        var handler = new DemoEwsHandler(mailbox);
        var before = mailbox.Messages.Count;

        for (var i = 0; i < 12; i++) handler.Arrive(keep: 5);

        Assert.Equal(before + 5, mailbox.Messages.Count);
        var arrived = mailbox.Messages.Where(m => m.Subject.EndsWith(')')).Select(m => m.Subject).ToList();
        Assert.Contains(arrived, s => s.EndsWith("(12)"));
        Assert.DoesNotContain(arrived, s => s.EndsWith("(7)"));
        Assert.All(mailbox.Messages.Skip(before), m => Assert.False(m.IsRead));
    }
}
