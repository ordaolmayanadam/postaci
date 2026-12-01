using ExchangeMail.Core.Models;
using ExchangeMail.ViewModels;

namespace ExchangeMail.Core.Tests;

/// <summary>What the compose window asks about on closing and when it shows its attachment area.</summary>
public class ComposeWindowStateTests
{
    private static string Ok(string operation, string inner) =>
        $"""<m:{operation}Response><m:ResponseMessages><m:{operation}ResponseMessage ResponseClass="Success"><m:ResponseCode>NoError</m:ResponseCode>{inner}</m:{operation}ResponseMessage></m:ResponseMessages></m:{operation}Response>""";

    private static MailSession Session(FakeEwsServer? server = null) =>
        new((server ?? new FakeEwsServer()).CreateClient(), new AccountSettings { Email = "ben@sirket.com" });

    [Fact]
    public void Typed_recipients_subject_or_importance_count_as_changes_to_ask_about()
    {
        var vm = new ComposeViewModel(Session(), ComposeMode.New, null) { To = "ali@sirket.com" };
        Assert.False(vm.HasFieldChanges); // before the window filled its fields there is nothing to compare with

        vm.MarkFieldsSaved(); // the window opened with this (e.g. "New mail to" a person)
        Assert.False(vm.HasFieldChanges);

        vm.To = "Ali Veli <ali@sirket.com>"; // the pill only got its name
        Assert.False(vm.HasFieldChanges);

        vm.Subject = "Bütçe";
        Assert.True(vm.HasFieldChanges);
        vm.Subject = "";
        Assert.False(vm.HasFieldChanges);

        vm.Bcc = "ayse@sirket.com";
        Assert.True(vm.HasFieldChanges);
        vm.Bcc = "";

        vm.IsHighImportance = true;
        Assert.True(vm.HasFieldChanges);
    }

    [Fact]
    public async Task Saving_the_draft_makes_the_fields_unchanged_again()
    {
        var server = new FakeEwsServer()
            .On("CreateItem", Ok("CreateItem", """<m:Items><t:Message><t:ItemId Id="D1" ChangeKey="k1" /></t:Message></m:Items>"""))
            .On("GetItem", Ok("GetItem", """
                <m:Items><t:Message><t:ItemId Id="D1" ChangeKey="k2" /><t:Subject>Bütçe</t:Subject>
                  <t:Body BodyType="HTML">&lt;p&gt;x&lt;/p&gt;</t:Body><t:Attachments /><t:IsRead>true</t:IsRead></t:Message></m:Items>
                """));
        var vm = new ComposeViewModel(Session(server), ComposeMode.New, null);
        vm.ReadBodyHtmlAsync = () => Task.FromResult("<p>x</p>");
        vm.MarkFieldsSaved();
        vm.To = "ali@sirket.com";
        vm.Subject = "Bütçe";
        var saved = false;
        vm.DraftSaved += (_, _) => saved = true;

        await vm.SaveDraftCommand.ExecuteAsync(null);

        Assert.True(saved);
        Assert.False(vm.HasFieldChanges);
        Assert.StartsWith("Taslak kaydedildi · ", vm.InfoMessage);
    }

    [Fact]
    public void The_attachment_area_shows_only_with_something_in_it()
    {
        var vm = new ComposeViewModel(Session(), ComposeMode.New, null);
        Assert.False(vm.ShowsAttachmentArea);
        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        vm.AddAttachment("Bütçe.xlsx", [1, 2, 3]);

        Assert.True(vm.ShowsAttachmentArea);
        Assert.Contains(nameof(ComposeViewModel.ShowsAttachmentArea), raised);
        vm.RemoveAttachmentCommand.Execute(vm.Attachments[0]);
        Assert.False(vm.ShowsAttachmentArea);
    }

    [Fact]
    public void A_reply_shows_the_area_to_offer_the_originals_files()
    {
        var original = new MailDetail(
            new EwsItemId("O1", "k"), "Bütçe", new MailboxAddress("Ali Veli", "ali@sirket.com"), [new MailboxAddress("Ben", "ben@sirket.com")], [], [],
            DateTimeOffset.Now, DateTimeOffset.Now, "<p>Ekte.</p>", true, true, Importance.Normal,
            [new AttachmentInfo("A1", "Bütçe.xlsx", "application/vnd.ms-excel", null, 1200, false, false)]);

        var vm = new ComposeViewModel(Session(), ComposeMode.Reply, original);

        Assert.True(vm.CanAddOriginalAttachments);
        Assert.True(vm.ShowsAttachmentArea);
    }
}
