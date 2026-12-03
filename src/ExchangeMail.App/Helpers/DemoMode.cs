using ExchangeMail.ViewModels;
#if DEBUG
using ExchangeMail.Core.Ews;
using ExchangeMail.Demo;
#endif

namespace ExchangeMail.App.Helpers;

/// <summary>
/// Debug builds started with --demo open a made-up mailbox instead of signing in, for screenshots. Its settings live
/// in a folder of their own, so the real account is neither read nor changed. Optional: --demo-language=tr|en,
/// --demo-theme=light|dark, --demo-login (stays on the sign-in page, which has no saved account there) and
/// --demo-offline (the mailbox stops answering 8 seconds after start) and --demo-incoming=seconds (a new message
/// arrives that often, the oldest of the arrived ones goes, for long runs; no notifications then). Release builds have
/// no demo mailbox and ignore the arguments. --demo-memory-log=file adds a line "time,MB" every 20 seconds with the
/// managed memory left after a full collection, to tell a leak from garbage not yet collected.
/// </summary>
internal static class DemoMode
{
    private static readonly string[] Arguments = Environment.GetCommandLineArgs();

#if DEBUG
    public static bool IsRequested { get; } = Arguments.Contains("--demo");
    public static bool ShowsLogin { get; } = IsRequested && Arguments.Contains("--demo-login");
#else
    public static bool IsRequested => false;
    public static bool ShowsLogin => false;
#endif

    public static void ApplyTo(UserPreferences preferences)
    {
        if (Value("--demo-language") is { } language) preferences.Language = language;
        if (Value("--demo-theme") is { } theme && Enum.TryParse<AppTheme>(theme, ignoreCase: true, out var parsed)) preferences.Theme = parsed;
        // Arriving demo mail would put a notification on the desktop every few seconds for as long as it runs.
        if (Value("--demo-incoming") is not null) preferences.ShowNotifications = false;
    }

#if DEBUG
    /// <summary>Delivers the arriving mail of --demo-incoming; kept here so it is not collected.</summary>
    private static Timer? _arrivals;

    /// <summary>Writes the managed memory in use to the file of --demo-memory-log every 20 seconds.</summary>
    private static Timer? _memoryLog;

    public static MailSession CreateSession(UserPreferences preferences)
    {
        var mailbox = new DemoMailbox(Loc.Current);
        var account = new AccountSettings { Email = mailbox.Me.Address, EwsUrl = DemoEwsHandler.EwsUrl.ToString() };
        var demo = new DemoEwsHandler(mailbox);
        HttpMessageHandler handler = demo;
        if (Arguments.Contains("--demo-offline")) handler = new DemoOutage(handler, TimeSpan.FromSeconds(8));
        if (int.TryParse(Value("--demo-incoming"), out var seconds) && seconds > 0)
        {
            var every = TimeSpan.FromSeconds(seconds);
            _arrivals = new Timer(_ => demo.Arrive(keep: 5), null, every, every);
        }
        if (Value("--demo-memory-log") is { Length: > 0 } log)
        {
            // What stays after a full collection: grows only with what is really kept, not with garbage not yet collected.
            _memoryLog = new Timer(_ => File.AppendAllText(log,
                FormattableString.Invariant($"{DateTime.Now:HH:mm:ss},{GC.GetTotalMemory(forceFullCollection: true) / 1048576.0:0.0}\n")),
                null, TimeSpan.Zero, TimeSpan.FromSeconds(20));
        }
        return new MailSession(new EwsClient(DemoEwsHandler.EwsUrl, handler), account, preferences);
    }
#endif

    /// <summary>
    /// With --demo-login, the sign-in page connects to the demo mailbox without a network (see DemoLoginHandler: its
    /// own domain is found, the password "yanlis" is refused); null otherwise, for the real server.
    /// </summary>
    public static Func<System.Net.ICredentials, HttpMessageHandler>? LoginHandlers()
    {
#if DEBUG
        if (!ShowsLogin) return null;
        var mailbox = new DemoEwsHandler(new DemoMailbox(Loc.Current));
        return credentials => new DemoLoginHandler(mailbox, credentials);
#else
        return null;
#endif
    }

    private static string? Value(string name) =>
        Arguments.FirstOrDefault(a => a.StartsWith(name + "=", StringComparison.Ordinal))?[(name.Length + 1)..];
}
