using ExchangeMail.Core.Models;
using ExchangeMail.ViewModels;

namespace ExchangeMail.Core.Tests;

/// <summary>Getting ready for a meeting: who is coming.</summary>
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
