namespace ExchangeMail.Core.Ews;

public class EwsException : Exception
{
    public EwsException(string message, string? responseCode = null, Exception? inner = null)
        : base(message, inner)
    {
        ResponseCode = responseCode;
    }

    /// <summary>EWS response code such as ErrorItemNotFound, if the server returned one.</summary>
    public string? ResponseCode { get; }
}

public sealed class EwsAuthenticationException(string message) : EwsException(message, "Unauthorized");

/// <summary>Autodiscover found no EWS address for the mailbox: the address has to be typed in.</summary>
public sealed class AutodiscoverNotFoundException(string message) : EwsException(message);
