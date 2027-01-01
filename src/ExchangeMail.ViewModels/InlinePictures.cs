using ExchangeMail.Core.Ews;
using ExchangeMail.Core.Models;

namespace ExchangeMail.ViewModels;

/// <summary>The pictures inside a message or an event's description: attachments its HTML refers to by cid:.</summary>
public static class InlinePictures
{
    private const long MaxBytes = 15 * 1024 * 1024;

    /// <summary>
    /// Downloads the attachments <paramref name="html"/> refers to, as content id and data: URI (at most 15 MB in
    /// all). One that cannot be downloaded is left out: it should not prevent the text from showing.
    /// </summary>
    public static async Task<IReadOnlyList<(string ContentId, string Data)>> LoadAsync(EwsClient client, string html,
        IEnumerable<AttachmentInfo> attachments, CancellationToken ct)
    {
        var pictures = new List<(string ContentId, string Data)>();
        long loaded = 0;
        foreach (var attachment in attachments.Where(a => !a.IsItemAttachment && MailFormat.ReferencesContentId(html, a.ContentId)))
        {
            if (loaded + attachment.Size > MaxBytes) break;
            try
            {
                var content = await client.GetAttachmentAsync(attachment, ct);
                loaded += content.Content.Length;
                var type = content.ContentType ?? attachment.ContentType ?? "image/png";
                pictures.Add((attachment.ContentId!, $"data:{type};base64,{Convert.ToBase64String(content.Content)}"));
            }
            catch (EwsException)
            {
            }
        }
        return pictures;
    }
}
