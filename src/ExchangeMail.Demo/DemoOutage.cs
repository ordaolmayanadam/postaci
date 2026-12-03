namespace ExchangeMail.Demo;

/// <summary>
/// A network in front of the demo mailbox that goes down <paramref name="after"/> it was made (--demo-offline): the
/// mailbox loads, then stops answering, to show how a lost connection looks.
/// </summary>
public sealed class DemoOutage(HttpMessageHandler inner, TimeSpan after) : DelegatingHandler(inner)
{
    private readonly DateTimeOffset _downFrom = DateTimeOffset.Now + after;

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
        DateTimeOffset.Now >= _downFrom
            ? throw new HttpRequestException("No such host is known. (mail.demo.example:443)", null, null)
            : base.SendAsync(request, ct);
}
