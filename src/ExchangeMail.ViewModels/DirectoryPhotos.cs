using ExchangeMail.Core.Ews;

namespace ExchangeMail.ViewModels;

/// <summary>
/// Company directory photos by address, shared by the message list and the contacts page: each address is looked up
/// once per session, a few at a time.
/// </summary>
public sealed class DirectoryPhotos(EwsClient client)
{
    private readonly Dictionary<string, Task<byte[]?>> _photos = new(StringComparer.OrdinalIgnoreCase);

    // A list asks for many people at once; a few lookups at a time keep the server unhurried.
    private readonly SemaphoreSlim _lookups = new(4);

    /// <summary>The photo of <paramref name="address"/>, or null (outside the company, no photo, error).</summary>
    public Task<byte[]?> GetAsync(string? address)
    {
        if (string.IsNullOrWhiteSpace(address) || !address.Contains('@')) return Task.FromResult<byte[]?>(null);
        if (!_photos.TryGetValue(address, out var photo)) _photos[address] = photo = FetchAsync(address);
        return photo;
    }

    private async Task<byte[]?> FetchAsync(string address)
    {
        await _lookups.WaitAsync();
        try
        {
            return (await client.GetDirectoryPersonAsync(address))?.Photo;
        }
        catch (EwsException)
        {
            return null;
        }
        finally
        {
            _lookups.Release();
        }
    }
}
