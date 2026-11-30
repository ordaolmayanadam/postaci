using ExchangeMail.Core.Models;
using ExchangeMail.ViewModels;

namespace ExchangeMail.Core.Tests;

/// <summary>"Did you forget the attachment?": which words count, and which parts of the message are looked at.</summary>
public class AttachmentReminderTests
{
    [Theory]
    [InlineData("<p>Fiyat listesini ekte gönderiyorum.</p>", "ekte")]
    [InlineData("<p>Ekteki dosyaya bakar mısın?</p>", "Ekteki")]
    [InlineData("<p>Rapor EKLİDİR... rapor ekli.</p>", "ekli")]
    [InlineData("<p>Sözleşmeyi ek olarak gönderiyorum</p>", "ek olarak")]
    [InlineData("<p>Dosyayı iliştirdim.</p>", "iliştirdim")]
    [InlineData("<p>Please find the report attached.</p>", "attached")]
    [InlineData("<p>See the attachments</p>", "attachments")]
    [InlineData("<p>teklif ektedir</p>", "ektedir")]
    public void Finds_the_words(string html, string expected) =>
        Assert.Equal(expected, AttachmentReminder.Find("", html, ""));

    [Theory]
    [InlineData("<p>Ekim ayında görüşelim.</p>")]
    [InlineData("<p>Bir eksik var.</p>")]
    [InlineData("<p>Bir ek soru: yarın uygun musun?</p>")]
    [InlineData("<p>Teşekkürler</p>")]
    public void Ignores_other_words(string html) => Assert.Null(AttachmentReminder.Find("", html, ""));

    [Fact]
    public void The_subject_counts() => Assert.Equal("Ekte", AttachmentReminder.Find("Ekte fiyat listesi", "<p>Merhaba</p>", ""));

    [Fact]
    public void The_quoted_original_does_not_count()
    {
        const string reply = "<p>Tamam, teşekkürler.</p><div id=\"divRplyFwdMsg\"><b>Kimden:</b> Ali</div><div>Raporu ekte bulabilirsin.</div>";
        Assert.Null(AttachmentReminder.Find("YNT: Rapor", reply, ""));
        const string withRule = "<p>Tamam.</p><hr style=\"display:inline-block\"><div>Raporu ekte bulabilirsin.</div>";
        Assert.Null(AttachmentReminder.Find("", withRule, ""));
    }

    [Fact]
    public void The_signature_does_not_count()
    {
        const string signature = "<p>Elif Kaya<br>Ekli belgeler gizlidir.</p>";
        Assert.Null(AttachmentReminder.Find("", "<p>Merhaba,</p><p><br></p>" + signature, signature));
        Assert.Equal("ekte", AttachmentReminder.Find("", "<p>Dosya ekte.</p>" + signature, signature));
    }
}

/// <summary>The question at send time: when it is asked and what each answer does.</summary>
public class AttachmentReminderSendTests
{
    private const string Created = """
        <m:CreateItemResponse><m:ResponseMessages><m:CreateItemResponseMessage ResponseClass="Success"><m:ResponseCode>NoError</m:ResponseCode><m:Items /></m:CreateItemResponseMessage></m:ResponseMessages></m:CreateItemResponse>
        """;

    private static (ComposeViewModel Vm, FakeEwsServer Server, List<string> Asked) Compose(string body, bool reminder = true)
    {
        var server = new FakeEwsServer().On("CreateItem", Created);
        var session = new MailSession(server.CreateClient(), new AccountSettings { Email = "ben@sirket.com" }, new UserPreferences { AttachmentReminder = reminder });
        var vm = new ComposeViewModel(session, ComposeMode.New, null) { To = "a@sirket.com", Subject = "Fiyatlar" };
        vm.ReadBodyHtmlAsync = () => Task.FromResult(body);
        var asked = new List<string>();
        vm.AskAttachmentAsync = word => { asked.Add(word); return Task.FromResult(AttachmentChoice.Cancel); };
        return (vm, server, asked);
    }

    [Fact]
    public async Task Cancel_keeps_the_message()
    {
        var (vm, server, asked) = Compose("<p>Fiyat listesi ekte.</p>");
        await vm.SendCommand.ExecuteAsync(null);
        Assert.Equal(["ekte"], asked);
        Assert.DoesNotContain("CreateItem", server.Operations);
    }

    [Fact]
    public async Task Add_attachment_asks_the_window_and_does_not_send()
    {
        var (vm, server, _) = Compose("<p>Fiyat listesi ekte.</p>");
        vm.AskAttachmentAsync = _ => Task.FromResult(AttachmentChoice.AddAttachment);
        var requested = 0;
        vm.AttachRequested += (_, _) => requested++;
        await vm.SendCommand.ExecuteAsync(null);
        Assert.Equal(1, requested);
        Assert.DoesNotContain("CreateItem", server.Operations);
    }

    [Fact]
    public async Task Send_anyway_sends()
    {
        var (vm, server, _) = Compose("<p>Fiyat listesi ekte.</p>");
        vm.AskAttachmentAsync = _ => Task.FromResult(AttachmentChoice.SendAnyway);
        await vm.SendCommand.ExecuteAsync(null);
        Assert.Contains("CreateItem", server.Operations);
    }

    [Fact]
    public async Task Not_asked_with_an_attachment_or_when_turned_off()
    {
        var (vm, server, asked) = Compose("<p>Fiyat listesi ekte.</p>");
        vm.AddAttachment("fiyat.pdf", [1, 2, 3]);
        await vm.SendCommand.ExecuteAsync(null);
        Assert.Empty(asked);
        Assert.Contains("CreateItem", server.Operations);

        var (off, offServer, offAsked) = Compose("<p>Fiyat listesi ekte.</p>", reminder: false);
        await off.SendCommand.ExecuteAsync(null);
        Assert.Empty(offAsked);
        Assert.Contains("CreateItem", offServer.Operations);
    }
}
