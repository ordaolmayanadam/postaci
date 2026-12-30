using ExchangeMail.Core.Models;
using ExchangeMail.ViewModels;

namespace ExchangeMail.Core.Tests;

/// <summary>Sender photos, list density and the empty and loading states of the message list.</summary>
public class MessageListPolishTests
{
    private static MailSummary Summary(MailboxAddress? from) =>
        new(new EwsItemId("1", null), "Konu", from, "Mert Kaya", DateTimeOffset.Now, true, false, Importance.Normal, "", "IPM.Note");

    [Fact]
    public void A_row_shows_the_senders_photo_but_not_in_folders_that_list_recipients()
    {
        var from = new MailboxAddress("Ayşe Demir", "ayse@example.com");

        Assert.Equal("ayse@example.com", new MessageItemViewModel(Summary(from), showRecipients: false).PhotoAddress);
        Assert.Null(new MessageItemViewModel(Summary(from), showRecipients: true).PhotoAddress);
        // A conversation of several people has their names joined and no address.
        Assert.Null(new MessageItemViewModel(Summary(new MailboxAddress("Ayşe, Mert", "")), showRecipients: false).PhotoAddress);
    }

    [Fact]
    public void Density_and_photos_are_settings_that_start_comfortable_and_on()
    {
        var session = new MailSession(new FakeEwsServer().CreateClient(), new AccountSettings { Email = "ben@sirket.com" });
        var store = new SettingsStore(Path.Combine(Path.GetTempPath(), "postaci-tests-" + Guid.NewGuid().ToString("N")));
        var vm = new SettingsViewModel(session, store, new NullCredentials());

        Assert.Equal(1, vm.MessageDensityIndex);
        Assert.True(vm.ShowSenderPhotos);

        vm.MessageDensityIndex = 0;
        vm.ShowSenderPhotos = false;
        Assert.True(session.Preferences.CompactMessageList);
        Assert.False(session.Preferences.ShowSenderPhotos);
    }

    [Fact]
    public void The_preview_is_two_lines_or_one_and_the_compact_list_has_no_choice()
    {
        var session = new MailSession(new FakeEwsServer().CreateClient(), new AccountSettings { Email = "ben@sirket.com" });
        var store = new SettingsStore(Path.Combine(Path.GetTempPath(), "postaci-tests-" + Guid.NewGuid().ToString("N")));
        var vm = new SettingsViewModel(session, store, new NullCredentials());
        var changed = new List<string?>();
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        Assert.Equal(1, vm.PreviewLinesIndex); // two lines
        Assert.True(vm.CanChoosePreviewLines);

        vm.PreviewLinesIndex = 0;
        Assert.Equal(1, session.Preferences.PreviewLines);
        Assert.Equal(1, store.LoadPreferences().PreviewLines);
        Assert.Contains(nameof(SettingsViewModel.PreviewLinesIndex), changed);

        vm.MessageDensityIndex = 0;
        Assert.False(vm.CanChoosePreviewLines);
        Assert.Contains(nameof(SettingsViewModel.CanChoosePreviewLines), changed);
        Assert.Equal(1, session.Preferences.PreviewLines); // kept for when the list is comfortable again

        vm.PreviewLinesIndex = 1;
        Assert.Equal(2, session.Preferences.PreviewLines);
    }

    [Fact]
    public void An_empty_list_says_whether_a_search_found_nothing()
    {
        var vm = new MainViewModel(new MailSession(new FakeEwsServer().CreateClient(), new AccountSettings { Email = "ben@sirket.com" }));
        var changed = new List<string?>();
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        var folderGlyph = vm.EmptyListGlyph;

        Assert.Equal(Strings.Mail_Empty, vm.EmptyListText);
        vm.ActiveQuery = "rapor";

        Assert.Equal(Strings.Mail_NoSearchResults, vm.EmptyListText);
        Assert.NotEqual(folderGlyph, vm.EmptyListGlyph);
        Assert.Contains(nameof(MainViewModel.EmptyListText), changed);
    }

    [Fact]
    public void Placeholder_rows_show_only_while_an_empty_list_loads()
    {
        var vm = new MainViewModel(new MailSession(new FakeEwsServer().CreateClient(), new AccountSettings { Email = "ben@sirket.com" }));

        Assert.False(vm.ShowListSkeleton);
        vm.IsLoadingList = true;
        Assert.True(vm.ShowListSkeleton);
        Assert.False(vm.IsListEmpty);

        vm.Messages.Add(new MessageItemViewModel(Summary(null), showRecipients: false));
        Assert.False(vm.ShowListSkeleton); // a reload keeps the rows on screen
    }

    private sealed class NullCredentials : ICredentialStore
    {
        public string? GetPassword(string userName) => null;
        public void SavePassword(string userName, string password) { }
        public void RemovePassword(string userName) { }
    }
}
