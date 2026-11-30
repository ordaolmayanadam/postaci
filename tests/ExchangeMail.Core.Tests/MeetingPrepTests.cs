using ExchangeMail.Core.Models;
using ExchangeMail.ViewModels;

namespace ExchangeMail.Core.Tests;

/// <summary>Getting ready for a meeting: who is coming, which messages belong to it.</summary>
public class MeetingPrepTests
{
    private static Attendee A(string name, ResponseType response) => new(new MailboxAddress(name, name.ToLowerInvariant() + "@sirket.com"), response);

    [Fact]
    public void Attendance_counts_without_the_organizer_and_zeros()
    {
        Attendee[] attendees =
        [
            A("Can", ResponseType.Organizer), A("Elif", ResponseType.Accept), A("Ayşe", ResponseType.Accept),
            A("Mert", ResponseType.NoResponseReceived), A("Deniz", ResponseType.Unknown), A("Burak", ResponseType.Decline),
        ];
        Assert.Equal("2 kabul, 2 yanıt yok, 1 reddetti", MeetingPrep.AttendanceText(attendees));
        Assert.Null(MeetingPrep.AttendanceText([A("Can", ResponseType.Organizer)]));
    }

    [Fact]
    public void Attendance_as_pills()
    {
        Attendee[] attendees = [A("Can", ResponseType.Organizer), A("Elif", ResponseType.Accept), A("Ayşe", ResponseType.Tentative), A("Mert", ResponseType.Unknown)];
        var pills = MeetingPrep.AttendancePills(attendees);
        Assert.Equal([AttendanceKind.Accepted, AttendanceKind.Tentative, AttendanceKind.NoResponse], pills.Select(p => p.Kind));
        Assert.Equal(["1 kabul", "1 belirsiz", "1 yanıt yok"], pills.Select(p => p.Text));
        Assert.Empty(MeetingPrep.AttendancePills([A("Can", ResponseType.Organizer)]));
    }

    [Fact]
    public void Who_declined_and_who_has_not_answered()
    {
        Attendee[] attendees = [A("Burak", ResponseType.Decline), A("Mert", ResponseType.NoResponseReceived), A("Deniz", ResponseType.Unknown), A("Elif", ResponseType.Accept)];
        Assert.Equal("Reddeden: Burak · Yanıt yok: Mert, Deniz", MeetingPrep.PendingText(attendees));
        Assert.Null(MeetingPrep.PendingText([A("Elif", ResponseType.Accept)]));

        var many = Enumerable.Range(1, 9).Select(i => A("Kişi" + i, ResponseType.NoResponseReceived)).ToList();
        Assert.Equal("Yanıt yok: Kişi1, Kişi2, Kişi3, Kişi4, Kişi5, Kişi6 +3", MeetingPrep.PendingText(many));
    }

    [Theory]
    [InlineData("RE: FW: Haftalık satış", "Haftalık satış")]
    [InlineData("YNT: İLT: Bütçe", "Bütçe")]
    [InlineData("Re:Fwd:  Plan ", "Plan")]
    [InlineData("AW: WG: Treffen", "Treffen")]
    [InlineData("Haftalık satış", "Haftalık satış")]
    public void Subjects_lose_their_prefixes(string subject, string expected) => Assert.Equal(expected, MeetingPrep.CleanSubject(subject));

    [Fact]
    public void Queries()
    {
        Assert.Equal("subject:\"Haftalık satış\"", MeetingPrep.SubjectQuery("RE: Haftalık \"satış\""));
        Assert.Null(MeetingPrep.SubjectQuery("RE: "));
        Assert.Equal("from:(elif@sirket.com OR ayse@sirket.com)", MeetingPrep.PeopleQuery(["elif@sirket.com", "ayse@sirket.com"]));
        Assert.Null(MeetingPrep.PeopleQuery([]));
    }

    private static readonly DateTimeOffset Now = new(2026, 12, 2, 9, 0, 0, TimeSpan.FromHours(3));

    private static RelatedMessage M(string id, int daysAgo, WellKnownFolder folder = WellKnownFolder.Inbox) =>
        new(new MailSummary(new EwsItemId(id, null), id, null, "", Now.AddDays(-daysAgo), true, false, Importance.Normal, "", "IPM.Note"), folder);

    [Fact]
    public void Related_messages_merge_newest_first_without_duplicates_or_old_ones()
    {
        var merged = MeetingPrep.Merge(
            bySubject: [M("s1", 1), M("s2", 20, WellKnownFolder.SentItems), M("old", 40)],
            byPeople: [M("p1", 0), M("s1", 1), M("p2", 6), M("p-old", 8)],
            Now);

        Assert.Equal(["p1", "s1", "p2", "s2"], merged.Select(m => m.Mail.ItemId.Id));
    }

    [Fact]
    public void At_most_five_and_the_subject_ones_first_when_full()
    {
        var bySubject = Enumerable.Range(1, 4).Select(i => M("s" + i, i)).ToList();
        var byPeople = Enumerable.Range(0, 4).Select(i => M("p" + i, 0)).ToList();
        var merged = MeetingPrep.Merge(bySubject, byPeople, Now);
        Assert.Equal(5, merged.Count);
        Assert.Equal(4, merged.Count(m => m.Mail.ItemId.Id.StartsWith('s')));
    }
}

/// <summary>Searching the mailbox for a meeting's related messages.</summary>
public class MeetingPrepSearchTests
{
    private const string WellKnown = """
        <m:GetFolderResponse><m:ResponseMessages>
          <m:GetFolderResponseMessage ResponseClass="Success"><m:ResponseCode>NoError</m:ResponseCode><m:Folders><t:Folder><t:FolderId Id="ROOT" /></t:Folder></m:Folders></m:GetFolderResponseMessage>
          <m:GetFolderResponseMessage ResponseClass="Success"><m:ResponseCode>NoError</m:ResponseCode><m:Folders><t:Folder><t:FolderId Id="INBOX" /></t:Folder></m:Folders></m:GetFolderResponseMessage>
        </m:ResponseMessages></m:GetFolderResponse>
        """;

    private static string Found(params (string Id, string Received, string Class)[] items) => $"""
        <m:FindItemResponse><m:ResponseMessages><m:FindItemResponseMessage ResponseClass="Success"><m:ResponseCode>NoError</m:ResponseCode>
          <m:RootFolder IndexedPagingOffset="{items.Length}" TotalItemsInView="{items.Length}" IncludesLastItemInRange="true"><t:Items>
            {string.Concat(items.Select(i => $"<t:Message><t:ItemId Id=\"{i.Id}\" ChangeKey=\"ck\" /><t:Subject>{i.Id}</t:Subject><t:DateTimeReceived>{i.Received}</t:DateTimeReceived><t:ItemClass>{i.Class}</t:ItemClass><t:IsRead>true</t:IsRead></t:Message>"))}
          </t:Items></m:RootFolder>
        </m:FindItemResponseMessage></m:ResponseMessages></m:FindItemResponse>
        """;

    [Fact]
    public async Task Searches_by_subject_then_by_attendees_and_skips_invitations()
    {
        var server = new FakeEwsServer()
            .On("GetFolder", WellKnown)
            .On("FindItem", Found(("konu", "2026-11-30T08:00:00Z", "IPM.Note"), ("davet", "2026-11-29T08:00:00Z", "IPM.Schedule.Meeting.Request")))
            .On("FindItem", Found(("kisi", "2026-12-01T08:00:00Z", "IPM.Note")));
        var detail = new CalendarEventDetail(
            new CalendarEvent(new EwsItemId("E", null), "RE: Haftalık satış", DateTimeOffset.Now, DateTimeOffset.Now, false, "",
                new MailboxAddress("Can", "can@sirket.com"), ResponseType.Accept, true, false, false, FreeBusyStatus.Busy),
            "", true,
            [new Attendee(new MailboxAddress("Ben", "ben@sirket.com"), ResponseType.Accept), new Attendee(new MailboxAddress("Elif", "elif@sirket.com"), ResponseType.Accept)],
            []);

        var related = await MeetingPrep.FindRelatedAsync(server.CreateClient(), detail, "ben@sirket.com",
            new DateTimeOffset(2026, 12, 2, 9, 0, 0, TimeSpan.Zero), TestContext.Current.CancellationToken);

        Assert.Equal(["kisi", "konu"], related.Select(r => r.Mail.ItemId.Id));
        var queries = server.Requests.Where(r => r.Name.LocalName == "FindItem")
            .Select(r => (string)r.Descendants(System.Xml.Linq.XName.Get("QueryString", FakeEwsServer.M)).Single()).ToList();
        Assert.Equal("subject:\"Haftalık satış\"", queries[0]);
        Assert.Equal("from:(elif@sirket.com OR can@sirket.com)", queries[1]);
    }
}

/// <summary>The attendance pills name their styles in code; App.xaml must define every one.</summary>
public class AttendancePillStyleTests
{
    [Fact]
    public void Every_kind_has_its_styles_in_App_xaml()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "ExchangeMail.slnx"))) dir = dir.Parent;
        var xaml = File.ReadAllText(Path.Combine(dir!.FullName, "src", "ExchangeMail.App", "App.xaml"));
        foreach (var kind in Enum.GetValues<AttendanceKind>())
        {
            var pill = new AttendancePill(kind, "");
            Assert.Contains($"x:Key=\"{pill.PillStyle}\"", xaml);
            Assert.Contains($"x:Key=\"{pill.DotStyle}\"", xaml);
        }
    }
}
