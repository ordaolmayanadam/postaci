using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace ExchangeMail.App.Helpers;

/// <summary>
/// Directory photos decoded for display, by address (null: none), shared by every list and page that shows people:
/// each photo is decoded once and the same image is shown wherever that person appears.
/// </summary>
internal static class PhotoImages
{
    private static readonly Dictionary<string, ImageSource?> Decoded = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The photo when it was decoded already (then it can be shown at once, without waiting).</summary>
    public static bool TryGet(string address, out ImageSource? photo) => Decoded.TryGetValue(address, out photo);

    /// <summary>The photo of <paramref name="address"/>, fetched with <paramref name="fetch"/> and decoded the first time.</summary>
    public static async Task<ImageSource?> GetAsync(string address, Func<string, Task<byte[]?>> fetch)
    {
        if (Decoded.TryGetValue(address, out var photo)) return photo;
        photo = await DecodeAsync(await fetch(address));
        Decoded[address] = photo;
        return photo;
    }

    private static async Task<ImageSource?> DecodeAsync(byte[]? photo)
    {
        if (photo is null) return null;
        try
        {
            using var stream = new MemoryStream(photo);
            // Decoded at twice the 32 px rows show it at, for sharp edges on high DPI screens without the full size.
            var image = new BitmapImage { DecodePixelWidth = 64, DecodePixelType = DecodePixelType.Logical };
            await image.SetSourceAsync(stream.AsRandomAccessStream());
            return image;
        }
        catch (Exception)
        {
            return null; // an unreadable photo keeps the initials
        }
    }
}
