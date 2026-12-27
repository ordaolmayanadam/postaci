using System.Diagnostics;
using System.Xml.Linq;
using ExchangeMail.Core.Ews;
using ExchangeMail.Core.Models;
using ExchangeMail.Demo;
using ExchangeMail.ViewModels;

namespace ExchangeMail.Core.Tests;

/// <summary>
/// Speed and a lost connection: requests sent side by side, read requests tried again after a dropped connection
/// (changes never), time limits, the lists of recently opened folders, the calm "no connection" line, and the
/// streaming connection starting over when the network comes back.
/// </summary>
public class SpeedAndConnectionTests
{
    private static readonly XNamespace T = FakeEwsServer.T;
    private static readonly XNamespace M = FakeEwsServer.M;
    private static readonly Uri Url = new("https://mail.test.local/EWS/Exchange.asmx");

    /// <summary>A network in front of the demo mailbox: logs each request with when it started and ended, can add a
    /// delay, and can be cut.</summary>
    private sealed class Network(HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        public List<(string Operation, long Start, long End)> Log { get; } = [];
        public TimeSpan Delay { get; set; }
        public bool Down { get; set; }
        /// <summary>When set, answers (or throws) in place of the mailbox.</summary>
        public Func<HttpResponseMessage>? Fault { get; set; }

        public IEnumerable<string> Operations { get { lock (Log) return Log.Select(l => l.Operation).ToList(); } }

        public (string Operation, long Start, long End) First(string operation)
        {
            lock (Log) return Log.First(l => l.Operation == operation);
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = await request.Content!.ReadAsStringAsync(ct);
            var op = XDocument.Parse(body).Root!.Elements().Last().Elements().First().Name.LocalName;
            var start = _clock.ElapsedMilliseconds;
            try
            {
                if (Down) throw new HttpRequestException("No such host is known.", null, null);
                if (Fault is { } fault) return fault();
                if (op != "GetStreamingEvents" && Delay > TimeSpan.Zero) await Task.Delay(Delay, ct);
                return await base.SendAsync(request, ct);
            }
            finally
            {
                lock (Log) Log.Add((op, start, _clock.ElapsedMilliseconds));
            }
        }
    }

    private static (EwsClient Client, Network Network, DemoMailbox Mailbox) Demo(TimeSpan delay = default)
    {
        var mailbox = new DemoMailbox("tr");
        var network = new Network(new DemoEwsHandler(mailbox)) { Delay = delay };
        var client = new EwsClient(DemoEwsHandler.EwsUrl, network) { ConnectionRetryDelays = [] };
        return (client, network, mailbox);
    }

    private static async Task<MainViewModel> LoadAsync(EwsClient client, DemoMailbox mailbox, bool conversations = false)
    {
        var vm = new MainViewModel(new MailSession(client, new AccountSettings { Email = mailbox.Me.Address },
            new UserPreferences { ConversationView = conversations }));
        await vm.InitializeAsync();
        await WaitUntil(() => vm.Messages.Count > 0 && !vm.IsLoadingList);
        return vm;
    }

    #region The request pipeline

    [Fact]
    public async Task A_read_is_sent_again_after_a_dropped_connection()
    {
        var server = new FakeEwsServer()
            .OnRaw("FindItem", () => throw new HttpRequestException("Connection reset", null, null))
            .OnRaw("FindItem", () => new HttpResponseMessage(System.Net.HttpStatusCode.GatewayTimeout))
            .On("FindItem", """<m:FindItemResponse><m:ResponseMessages><m:FindItemResponseMessage ResponseClass="Success"><m:ResponseCode>NoError</m:ResponseCode><m:RootFolder TotalItemsInView="0" IncludesLastItemInRange="true"><t:Items /></m:RootFolder></m:FindItemResponseMessage></m:ResponseMessages></m:FindItemResponse>""");
        using var client = new EwsClient(Url, server, disposeHandler: false) { ConnectionRetryDelays = [TimeSpan.Zero, TimeSpan.Zero] };
        var changes = new List<bool>();
        client.ReachabilityChanged += (_, reachable) => changes.Add(reachable);

        var page = await client.FindItemsAsync("F1", ct: TestContext.Current.CancellationToken);

        Assert.Empty(page.Items);
        Assert.Equal(3, server.Operations.Count());
        // Got through in the end: never reported as unreachable.
        Assert.True(client.IsReachable);
        Assert.Empty(changes);
        Assert.NotNull(client.LastContact);
    }

    [Fact]
    public async Task A_change_is_never_sent_twice_and_a_lost_connection_is_reported()
    {
        var server = new FakeEwsServer()
            .OnRaw("MoveItem", () => throw new HttpRequestException("Connection reset", null, null));
        using var client = new EwsClient(Url, server, disposeHandler: false) { ConnectionRetryDelays = [TimeSpan.Zero, TimeSpan.Zero] };
        var changes = new List<bool>();
        client.ReachabilityChanged += (_, reachable) => changes.Add(reachable);

        var ex = await Assert.ThrowsAsync<EwsConnectionException>(() =>
            client.MoveItemsAsync([new EwsItemId("I1", "C1")], "F2", TestContext.Current.CancellationToken));

        Assert.Single(server.Operations);
        Assert.StartsWith(Loc.Format(Strings.Ews_ServerUnreachable, ""), ex.Message);
        Assert.False(client.IsReachable);
        Assert.Equal([false], changes);
    }

    [Fact]
    public async Task A_server_error_is_not_a_lost_connection()
    {
        var server = new FakeEwsServer()
            .OnRaw("FindItem", () => new HttpResponseMessage(System.Net.HttpStatusCode.InternalServerError) { Content = new StringContent("<html>Error</html>") });
        using var client = new EwsClient(Url, server, disposeHandler: false) { ConnectionRetryDelays = [TimeSpan.Zero, TimeSpan.Zero] };

        var ex = await Assert.ThrowsAsync<EwsException>(() => client.FindItemsAsync("F1", ct: TestContext.Current.CancellationToken));

        Assert.IsNotType<EwsConnectionException>(ex);
        Assert.Single(server.Operations); // not tried again
        Assert.True(client.IsReachable);  // the server did answer
    }

    [Fact]
    public async Task A_read_gives_up_after_its_short_time_limit_but_a_change_waits_longer()
    {
        var (_, network, _) = Demo();
        network.Delay = TimeSpan.FromMilliseconds(400);
        using var client = new EwsClient(DemoEwsHandler.EwsUrl, network)
        {
            ReadTimeout = TimeSpan.FromMilliseconds(100),
            LongTimeout = TimeSpan.FromSeconds(10),
            ConnectionRetryDelays = [],
        };

        var ex = await Assert.ThrowsAsync<EwsConnectionException>(() => client.FindItemsAsync("inbox", ct: TestContext.Current.CancellationToken));
        Assert.Equal(Strings.Ews_Timeout, ex.Message);

        // Marking read is a change: it gets the long limit and gets through.
        await client.MarkAllReadAsync("inbox", TestContext.Current.CancellationToken);
        // So does a search, which can take a big mailbox's server a while.
        await client.FindItemsAsync("inbox", query: "rapor", ct: TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Cancelling_is_not_a_time_out()
    {
        var (client, network, _) = Demo(TimeSpan.FromSeconds(5));
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.FindItemsAsync("inbox", ct: cts.Token));
        Assert.True(client.IsReachable);
        Assert.Single(network.Operations);
    }

    [Fact]
    public async Task A_read_sent_again_is_traced_without_the_error_text()
    {
        // The error text can carry the server's name; the trace says only what happened.
        var server = new FakeEwsServer()
            .OnRaw("FindItem", () => throw new HttpRequestException("Connection reset (mail.secret.local:443)", null, null))
            .On("FindItem", EmptyFindItem);
        using var client = new EwsClient(Url, server, disposeHandler: false) { ConnectionRetryDelays = [TimeSpan.Zero] };
        var trace = new List<string>();
        client.Trace += trace.Add;

        await client.FindItemsAsync("F1", ct: TestContext.Current.CancellationToken);

        Assert.Equal(["FindItem: no answer (HttpRequestException), sending again in 0.0 s"], trace);
    }

    [Fact]
    public async Task A_busy_server_is_traced_with_its_wait()
    {
        var fault = $"""
            <s:Envelope xmlns:s="http://schemas.xmlsoap.org/soap/envelope/"><s:Body><s:Fault>
              <faultcode xmlns:a="{FakeEwsServer.T}">a:ErrorServerBusy</faultcode><faultstring>The server cannot service this request right now.</faultstring>
              <detail><e:ResponseCode xmlns:e="http://schemas.microsoft.com/exchange/services/2006/errors">ErrorServerBusy</e:ResponseCode>
                <t:MessageXml xmlns:t="{FakeEwsServer.T}"><t:Value Name="BackOffMilliseconds">10</t:Value></t:MessageXml></detail>
            </s:Fault></s:Body></s:Envelope>
            """;
        var server = new FakeEwsServer()
            .OnRaw("FindItem", () => FakeEwsServer.Xml(System.Net.HttpStatusCode.InternalServerError, fault))
            .On("FindItem", EmptyFindItem);
        using var client = new EwsClient(Url, server, disposeHandler: false);
        var trace = new List<string>();
        client.Trace += trace.Add;

        await client.FindItemsAsync("F1", ct: TestContext.Current.CancellationToken);

        Assert.Equal(["FindItem: server busy, sending again in 0.5 s"], trace); // the shortest wait taken
    }

    [Fact]
    public async Task Only_a_slow_answer_is_traced()
    {
        var (_, network, _) = Demo(TimeSpan.FromMilliseconds(150));
        using var client = new EwsClient(DemoEwsHandler.EwsUrl, network) { SlowAnswerTraced = TimeSpan.FromMilliseconds(100) };
        var trace = new List<string>();
        client.Trace += trace.Add;

        await client.FindItemsAsync("inbox", ct: TestContext.Current.CancellationToken);
        network.Delay = TimeSpan.Zero;
        await client.FindItemsAsync("inbox", ct: TestContext.Current.CancellationToken);

        Assert.Single(trace);
        Assert.StartsWith("FindItem answered after 0.", trace[0]);
    }

    #endregion

    #region Start-up and opening a message

    [Fact]
    public async Task At_start_up_the_folders_and_the_inbox_are_asked_for_at_once()
    {
        var (client, network, mailbox) = Demo(TimeSpan.FromMilliseconds(60));

        var vm = await LoadAsync(client, mailbox, conversations: true);

        var ids = network.First("GetFolder");
        var tree = network.First("FindFolder");
        var inbox = network.First("FindConversation");
        // All three were under way before the first of them came back.
        var firstEnd = new[] { ids.End, tree.End, inbox.End }.Min();
        Assert.True(new[] { ids.Start, tree.Start, inbox.Start }.Max() < firstEnd, string.Join("\n", network.Log));
        // The inbox was asked for by its well-known name, and its rows are the inbox's.
        Assert.Equal(WellKnownFolder.Inbox, vm.SelectedFolder!.WellKnown);
        Assert.Equal(mailbox.Messages.Where(m => m.FolderId == "inbox").Select(m => m.ConversationId).Distinct().Count(), vm.Messages.Count);
        Assert.Single(network.Operations, o => o == "FindConversation");
    }

    [Fact]
    public async Task The_inbox_asked_for_at_start_up_is_used_once()
    {
        var (client, network, mailbox) = Demo();
        var vm = await LoadAsync(client, mailbox);
        Assert.Single(network.Operations, o => o == "FindItem");
        var row = vm.Messages.First(m => !m.IsRead);

        // Read elsewhere; the list loaded again asks the server, not the answer from start-up.
        mailbox.Messages.Single(m => m.Id == row.Id.Id).IsRead = true;
        await vm.RefreshCommand.ExecuteAsync(null);
        await WaitUntil(() => !vm.IsLoadingList);

        Assert.True(vm.Messages.Single(m => m.Id.Id == row.Id.Id).IsRead);
    }

    [Fact]
    public async Task Opening_a_message_marks_it_read_while_reading_it()
    {
        var (client, network, mailbox) = Demo();
        var vm = await LoadAsync(client, mailbox);
        network.Delay = TimeSpan.FromMilliseconds(80);
        var unread = vm.Messages.First(m => !m.IsRead);

        vm.SelectedMessage = unread;
        await WaitUntil(() => vm.Current is not null && unread.IsRead);

        var mark = network.First("UpdateItem");
        var read = network.First("GetItem");
        Assert.True(read.Start < mark.End, string.Join("\n", network.Log));
        Assert.True(mailbox.Messages.Single(m => m.Id == unread.Id.Id).IsRead);
    }

    [Fact]
    public async Task A_conversation_slow_to_open_is_written_to_the_log_step_by_step_without_its_subject()
    {
        var (client, network, mailbox) = Demo();
        var vm = await LoadAsync(client, mailbox, conversations: true);
        vm.SlowOpenLogged = TimeSpan.FromMilliseconds(100);
        network.Delay = TimeSpan.FromMilliseconds(60);
        var row = vm.Messages.First(m => m.MessageCount > 1);
        var before = LogLength();

        vm.SelectedMessage = row;
        await WaitUntil(() => vm.Current is not null);

        var log = LogSince(before);
        Assert.Matches(@"Opening a conversation took \d+\.\d s: reading ahead \d+\.\d s, conversation \d+\.\d s, message \d+\.\d s, images \d+\.\d s, meeting \d+\.\d s", log);
        Assert.DoesNotContain(row.Subject, log);
    }

    [Fact]
    public async Task A_message_quick_to_open_is_not_logged()
    {
        var (client, _, mailbox) = Demo();
        var vm = await LoadAsync(client, mailbox, conversations: true);
        var before = LogLength();

        vm.SelectedMessage = vm.Messages.First(m => m.MessageCount > 1);
        await WaitUntil(() => vm.Current is not null);

        Assert.DoesNotContain("Opening a", LogSince(before));
    }

    private static long LogLength() => File.Exists(Diagnostics.LogPath) ? new FileInfo(Diagnostics.LogPath).Length : 0;

    private static string LogSince(long before)
    {
        if (!File.Exists(Diagnostics.LogPath)) return "";
        using var log = new FileStream(Diagnostics.LogPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        log.Seek(before, SeekOrigin.Begin);
        return new StreamReader(log).ReadToEnd();
    }

    #endregion

    #region Recently opened lists

    [Fact]
    public async Task A_folder_opened_again_shows_its_list_at_once_then_brings_it_up_to_date()
    {
        var (client, network, mailbox) = Demo();
        var vm = await LoadAsync(client, mailbox);
        var inbox = vm.SelectedFolder!;
        var rows = vm.Messages.ToList();

        vm.SelectedFolder = vm.Folders.First(f => f.WellKnown == WellKnownFolder.SentItems);
        await WaitUntil(() => !vm.IsLoadingList);

        // Meanwhile, in another client: one message read, one deleted, one moved in from elsewhere.
        var read = mailbox.Messages.First(m => m.FolderId == "inbox" && !m.IsRead);
        var deleted = mailbox.Messages.Last(m => m.FolderId == "inbox");
        var moved = mailbox.Messages.First(m => m.FolderId == "invoices");
        read.IsRead = true;
        mailbox.Messages.Remove(deleted);
        moved.FolderId = "inbox";
        network.Delay = TimeSpan.FromMilliseconds(150);

        vm.SelectedFolder = inbox;
        // At once, before the server answered: the same rows as when it was left.
        Assert.Equal(rows, vm.Messages);
        Assert.True(vm.IsLoadingList);

        await WaitUntil(() => !vm.IsLoadingList);
        Assert.True(vm.Messages.Single(m => m.Id.Id == read.Id).IsRead);
        Assert.DoesNotContain(vm.Messages, m => m.Id.Id == deleted.Id);
        // In its place by date, not on top.
        Assert.Equal(
            mailbox.Messages.Where(m => m.FolderId == "inbox").OrderByDescending(m => m.Received).Select(m => m.Id),
            vm.Messages.Select(m => m.Id.Id));
        // The rows that stayed are the same rows: nothing jumped.
        Assert.Same(rows[0], vm.Messages.First(m => m.Id.Id == rows[0].Id.Id));
    }

    [Fact]
    public async Task A_conversation_list_is_kept_too_and_a_search_is_not()
    {
        var (client, _, mailbox) = Demo();
        var vm = await LoadAsync(client, mailbox, conversations: true);
        var inbox = vm.SelectedFolder!;
        var rows = vm.Messages.ToList();
        var sent = vm.Folders.First(f => f.WellKnown == WellKnownFolder.SentItems);

        vm.SelectedFolder = sent;
        await WaitUntil(() => !vm.IsLoadingList);
        vm.SelectedFolder = inbox;
        Assert.Equal(rows, vm.Messages);
        await WaitUntil(() => !vm.IsLoadingList);
        Assert.Equal(rows.Select(r => r.Conversation!.ConversationId), vm.Messages.Select(r => r.Conversation!.ConversationId));

        // Search results are not the folder's list.
        vm.FilterUnread = true;
        await WaitUntil(() => !vm.IsLoadingList);
        var found = vm.Messages.ToList();
        vm.SelectedFolder = sent;
        await WaitUntil(() => !vm.IsLoadingList);
        vm.SelectedFolder = inbox;
        await WaitUntil(() => !vm.IsLoadingList && vm.Messages.Count > 0);
        Assert.DoesNotContain(vm.Messages, found.Contains);
    }

    #endregion

    #region No connection

    [Fact]
    public async Task Without_a_connection_a_list_says_so_quietly_and_loads_when_it_is_back()
    {
        var (client, network, mailbox) = Demo();
        var vm = await LoadAsync(client, mailbox);
        Assert.False(vm.IsOffline);

        network.Down = true;
        vm.SelectedFolder = vm.Folders.First(f => f.Id == "invoices");
        await WaitUntil(() => !vm.IsLoadingList);

        Assert.True(vm.IsOffline);
        Assert.Null(vm.ErrorMessage);
        // Not the inbox's rows under the invoices' name.
        Assert.Empty(vm.Messages);
        Assert.Equal(Strings.Mail_ListOffline, vm.EmptyListText);
        Assert.StartsWith(Loc.Format(Strings.Mail_OfflineSince, ""), vm.OfflineDetail);

        network.Down = false;
        await vm.ReconnectCommand.ExecuteAsync(null);

        Assert.False(vm.IsOffline);
        Assert.Equal(mailbox.Messages.Count(m => m.FolderId == "invoices"), vm.Messages.Count);
    }

    [Fact]
    public async Task Without_a_connection_a_kept_list_stays_on_screen()
    {
        var (client, network, mailbox) = Demo();
        var vm = await LoadAsync(client, mailbox);
        var inbox = vm.SelectedFolder!;
        var rows = vm.Messages.ToList();
        vm.SelectedFolder = vm.Folders.First(f => f.WellKnown == WellKnownFolder.SentItems);
        await WaitUntil(() => !vm.IsLoadingList);

        network.Down = true;
        vm.SelectedFolder = inbox;
        await WaitUntil(() => !vm.IsLoadingList);

        Assert.True(vm.IsOffline);
        Assert.Equal(rows, vm.Messages);
        Assert.Null(vm.ErrorMessage);
    }

    [Fact]
    public async Task An_action_that_fails_without_a_connection_still_says_so()
    {
        var (client, network, mailbox) = Demo();
        var vm = await LoadAsync(client, mailbox);

        network.Down = true;
        await vm.MarkFolderReadAsync(vm.SelectedFolder!);

        Assert.NotNull(vm.ErrorMessage); // it did not happen
        Assert.True(vm.SelectedFolder!.UnreadCount > 0);
    }

    [Fact]
    public async Task Starting_without_a_connection_loads_everything_once_it_is_back()
    {
        var (client, network, mailbox) = Demo();
        network.Down = true;
        var vm = new MainViewModel(new MailSession(client, new AccountSettings { Email = mailbox.Me.Address }, new UserPreferences()));
        await vm.InitializeAsync();

        Assert.True(vm.IsOffline);
        Assert.Null(vm.ErrorMessage);
        Assert.Empty(vm.Folders);
        Assert.Equal("", vm.OfflineDetail); // never reached: no "last updated"

        network.Down = false;
        await vm.ReconnectAsync();
        await WaitUntil(() => vm.Messages.Count > 0 && !vm.IsLoadingList);
        Assert.False(vm.IsOffline);
        Assert.NotEmpty(vm.Folders);
    }

    #endregion

    #region A secure connection that could not be made

    private const string EmptyFindItem = """<m:FindItemResponse><m:ResponseMessages><m:FindItemResponseMessage ResponseClass="Success"><m:ResponseCode>NoError</m:ResponseCode><m:RootFolder TotalItemsInView="0" IncludesLastItemInRange="true"><t:Items /></m:RootFolder></m:FindItemResponseMessage></m:ResponseMessages></m:FindItemResponse>""";

    /// <summary>The network went away in the middle of the TLS handshake (a VPN or Wi-Fi switching, waking up).</summary>
    private static HttpResponseMessage HandshakeCutOff() => throw new HttpRequestException(HttpRequestError.SecureConnectionError,
        "The SSL connection could not be established, see inner exception.",
        new IOException("Received an unexpected EOF or 0 bytes from the transport stream."));

    /// <summary>The server's certificate is not trusted: trying again would not help.</summary>
    private static HttpResponseMessage UntrustedCertificate() => throw new HttpRequestException(HttpRequestError.SecureConnectionError,
        "The SSL connection could not be established, see inner exception.",
        new System.Security.Authentication.AuthenticationException("The remote certificate is invalid because of errors in the certificate chain: UntrustedRoot"));

    [Fact]
    public async Task A_connection_cut_off_during_the_secure_handshake_is_a_lost_connection_and_tried_again()
    {
        var server = new FakeEwsServer().OnRaw("FindItem", HandshakeCutOff).On("FindItem", EmptyFindItem);
        using var client = new EwsClient(Url, server, disposeHandler: false) { ConnectionRetryDelays = [TimeSpan.Zero] };

        var page = await client.FindItemsAsync("F1", ct: TestContext.Current.CancellationToken);

        Assert.Empty(page.Items);
        Assert.Equal(2, server.Operations.Count());
    }

    [Fact]
    public async Task An_untrusted_certificate_is_not_a_lost_connection()
    {
        var server = new FakeEwsServer().OnRaw("FindItem", UntrustedCertificate);
        using var client = new EwsClient(Url, server, disposeHandler: false) { ConnectionRetryDelays = [TimeSpan.Zero] };

        var ex = await Assert.ThrowsAsync<EwsException>(() => client.FindItemsAsync("F1", ct: TestContext.Current.CancellationToken));

        Assert.IsNotType<EwsConnectionException>(ex);
        Assert.Single(server.Operations);
    }

    [Fact]
    public async Task A_check_cut_off_during_the_secure_handshake_goes_quietly_offline()
    {
        var (client, network, mailbox) = Demo();
        var vm = await LoadAsync(client, mailbox);

        network.Fault = HandshakeCutOff;
        await vm.SendReceiveCommand.ExecuteAsync(null);

        Assert.True(vm.IsOffline);
        Assert.Null(vm.ErrorMessage);
    }

    [Fact]
    public async Task A_failed_check_stops_being_reported_once_a_check_gets_through()
    {
        var (client, network, mailbox) = Demo();
        var vm = await LoadAsync(client, mailbox);

        network.Fault = UntrustedCertificate;
        await vm.SendReceiveCommand.ExecuteAsync(null);
        Assert.NotNull(vm.ErrorMessage);

        network.Fault = null;
        await vm.BackgroundRefreshAsync();
        Assert.Null(vm.ErrorMessage);
    }

    [Fact]
    public async Task A_check_that_fails_after_waking_is_written_to_the_log()
    {
        // The bar goes again with the next check that gets through, so the log is where it can still be read.
        var (client, network, mailbox) = Demo();
        var vm = await LoadAsync(client, mailbox);
        var before = File.Exists(Diagnostics.LogPath) ? new FileInfo(Diagnostics.LogPath).Length : 0;

        network.Fault = UntrustedCertificate;
        await vm.ReconnectAsync();

        using var log = new FileStream(Diagnostics.LogPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        log.Seek(before, SeekOrigin.Begin);
        Assert.Contains("Check for new mail: EwsException", new StreamReader(log).ReadToEnd());
    }

    [Fact]
    public async Task An_action_that_failed_is_still_reported_after_a_check_gets_through()
    {
        var (client, network, mailbox) = Demo();
        var vm = await LoadAsync(client, mailbox);

        network.Down = true;
        await vm.MarkFolderReadAsync(vm.SelectedFolder!);
        var error = vm.ErrorMessage;
        Assert.NotNull(error);

        network.Down = false;
        await vm.BackgroundRefreshAsync();
        Assert.Equal(error, vm.ErrorMessage); // it still did not happen
    }

    [Fact]
    public void The_log_keeps_the_inner_error_that_tells_a_certificate_from_a_cut_off_connection()
    {
        var marker = Guid.NewGuid().ToString("N");
        try
        {
            HandshakeCutOff();
        }
        catch (HttpRequestException ex)
        {
            Diagnostics.Log(marker, new EwsException("Could not reach the server: " + ex.Message, null, ex));
        }

        var log = File.ReadAllText(Diagnostics.LogPath);
        Assert.Contains("IOException: Received an unexpected EOF or 0 bytes from the transport stream.", log[log.IndexOf(marker, StringComparison.Ordinal)..]);
    }

    #endregion

    #region A refused password

    private static HttpResponseMessage Refused() => new(System.Net.HttpStatusCode.Unauthorized);

    [Fact]
    public async Task Once_the_password_is_refused_nothing_more_is_sent_so_the_account_is_not_locked()
    {
        var server = new FakeEwsServer().OnRaw("GetFolder", Refused);
        using var client = new EwsClient(Url, server, disposeHandler: false) { ConnectionRetryDelays = [TimeSpan.Zero] };
        var ct = TestContext.Current.CancellationToken;

        await Assert.ThrowsAsync<EwsAuthenticationException>(() => client.GetWellKnownFolderIdsAsync(ct));
        // Each of these would be one more wrong password for the domain controller to count.
        await Assert.ThrowsAsync<EwsAuthenticationException>(() => client.GetWellKnownFolderIdsAsync(ct));
        await Assert.ThrowsAsync<EwsAuthenticationException>(() => client.FindItemsAsync("F1", ct: ct));
        await Assert.ThrowsAsync<EwsAuthenticationException>(() => client.ReceiveStreamingEventsAsync("S1", 1, _ => { }, ct));

        Assert.Single(server.Operations);
        Assert.True(client.PasswordRefused);
    }

    [Fact]
    public async Task A_password_refused_on_the_streaming_connection_stops_the_other_requests_too()
    {
        var server = new FakeEwsServer().OnRaw("GetStreamingEvents", Refused);
        using var client = new EwsClient(Url, server, disposeHandler: false) { ConnectionRetryDelays = [TimeSpan.Zero] };
        var ct = TestContext.Current.CancellationToken;

        await Assert.ThrowsAsync<EwsAuthenticationException>(() => client.ReceiveStreamingEventsAsync("S1", 1, _ => { }, ct));
        await Assert.ThrowsAsync<EwsAuthenticationException>(() => client.FindItemsAsync("F1", ct: ct));

        Assert.Single(server.Operations);
    }

    [Fact]
    public async Task The_streaming_connection_stops_trying_once_the_password_is_refused()
    {
        var server = new FakeEwsServer().OnRaw("Subscribe", Refused);
        using var client = new EwsClient(Url, server, disposeHandler: false) { ConnectionRetryDelays = [TimeSpan.Zero] };
        var watcher = new MailboxWatcher(client) { FirstRetryDelay = TimeSpan.FromMilliseconds(1), MaxRetryDelay = TimeSpan.FromMilliseconds(1) };
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(5));

        await watcher.RunAsync(cts.Token);

        Assert.False(cts.IsCancellationRequested); // it ended on its own
        Assert.Single(server.Operations);
    }

    [Fact]
    public async Task Reminders_stop_checking_once_the_password_is_refused()
    {
        var server = new FakeEwsServer().OnRaw("GetReminders", Refused);
        using var client = new EwsClient(Url, server, disposeHandler: false) { ConnectionRetryDelays = [TimeSpan.Zero] };
        var watcher = new ReminderWatcher(client, () => []) { Interval = TimeSpan.FromMilliseconds(1) };
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(5));

        await watcher.RunAsync(cts.Token);

        Assert.False(cts.IsCancellationRequested);
        Assert.Single(server.Operations);
    }

    [Fact]
    public async Task A_refused_password_says_so_and_nothing_asks_the_server_again()
    {
        var (client, network, mailbox) = Demo();
        var vm = await LoadAsync(client, mailbox);

        network.Fault = Refused;
        await vm.BackgroundRefreshAsync();
        Assert.Equal(Strings.Mail_PasswordRefused, vm.ErrorMessage);
        Assert.False(vm.IsOffline);

        var sent = network.Operations.Count();
        await vm.BackgroundRefreshAsync();
        await vm.SendReceiveCommand.ExecuteAsync(null);
        await vm.ReconnectAsync();
        vm.SelectedFolder = vm.Folders.First(f => f.Id == "invoices");
        await WaitUntil(() => !vm.IsLoadingList);

        Assert.Equal(sent, network.Operations.Count());
        Assert.Equal(Strings.Mail_PasswordRefused, vm.ErrorMessage);
    }

    #endregion

    [Fact]
    public async Task Waking_up_starts_the_streaming_connection_over_at_once()
    {
        var (client, network, _) = Demo();
        var watcher = new MailboxWatcher(client) { FirstRetryDelay = TimeSpan.FromHours(1) };
        var batches = new List<int>();
        watcher.Changed += (_, events) => { lock (batches) batches.Add(events.Count); };
        using var cts = new CancellationTokenSource();
        var running = watcher.RunAsync(cts.Token);
        await WaitUntil(() => watcher.IsConnected);

        // A connection that may have died in sleep is dropped and made again; changes missed meanwhile are checked.
        watcher.Wake();
        await WaitUntil(() => network.Operations.Count(o => o == "Subscribe") == 2 && watcher.IsConnected);
        lock (batches) Assert.Equal([0], batches);

        // Waiting an hour after a failure: waking up does not wait.
        network.Down = true;
        watcher.Wake();
        await WaitUntil(() => !watcher.IsConnected && network.Operations.Count(o => o == "Subscribe") == 3);
        network.Down = false;
        watcher.Wake();
        await WaitUntil(() => watcher.IsConnected && network.Operations.Count(o => o == "Subscribe") == 4);

        await cts.CancelAsync();
        await running;
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        for (var i = 0; i < 150 && !condition(); i++) await Task.Delay(20);
        Assert.True(condition());
    }
}
