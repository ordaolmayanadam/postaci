using System.Net;
using System.Text;

namespace ExchangeMail.Demo;

/// <summary>
/// The demo's sign-in, without a network: Autodiscover finds the demo server for the demo mailbox's own domain
/// (autodiscover.&lt;domain&gt;) and no server for any other; the password "yanlis" or "wrong" is refused; every
/// step takes a moment, so the steps on the sign-in page can be seen. After signing in, requests go to the
/// <see cref="DemoEwsHandler"/>.
/// </summary>
public sealed class DemoLoginHandler(DemoEwsHandler mailbox, ICredentials credentials, TimeSpan? stepTime = null) : HttpMessageHandler
{
    private readonly TimeSpan _stepTime = stepTime ?? TimeSpan.FromSeconds(1.5);

    private readonly HttpMessageInvoker _mailbox = new(mailbox, disposeHandler: false);
    private bool _signedIn;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var url = request.RequestUri!;
        var refused = credentials.GetCredential(url, "Basic")?.Password is "yanlis" or "wrong";

        if (url.AbsolutePath.EndsWith("/autodiscover/autodiscover.xml", StringComparison.OrdinalIgnoreCase))
        {
            await Task.Delay(_stepTime, ct);
            var domain = mailbox.Mailbox.Me.Address[(mailbox.Mailbox.Me.Address.IndexOf('@') + 1)..];
            if (!url.Host.Equals("autodiscover." + domain, StringComparison.OrdinalIgnoreCase))
                throw new HttpRequestException($"No such host is known. ({url.Host}:443)");
            if (refused) return new HttpResponseMessage(HttpStatusCode.Unauthorized);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(AutodiscoverAnswer, Encoding.UTF8, "text/xml") };
        }

        if (url != DemoEwsHandler.EwsUrl) throw new HttpRequestException($"No such host is known. ({url.Host}:443)");
        if (!_signedIn)
        {
            await Task.Delay(_stepTime, ct);
            if (refused) return new HttpResponseMessage(HttpStatusCode.Unauthorized);
            _signedIn = true;
        }

        return await _mailbox.SendAsync(request, ct);
    }

    private static string AutodiscoverAnswer =>
        "<Autodiscover xmlns=\"http://schemas.microsoft.com/exchange/autodiscover/responseschema/2006\">"
        + "<Response xmlns=\"http://schemas.microsoft.com/exchange/autodiscover/outlook/responseschema/2006a\"><Account>"
        + $"<Protocol><Type>EXCH</Type><EwsUrl>{DemoEwsHandler.EwsUrl}</EwsUrl></Protocol>"
        + "</Account></Response></Autodiscover>";

    protected override void Dispose(bool disposing)
    {
        if (disposing) _mailbox.Dispose();
        base.Dispose(disposing);
    }
}
