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

/// <summary>
/// The server could not be reached or did not answer: no network, a dropped connection, a time-out, or a gateway
/// (502/503/504) in front of Exchange. Usually passes on its own, unlike an error the server reports.
/// </summary>
public sealed class EwsConnectionException(string message, Exception? inner = null) : EwsException(message, null, inner);

/// <summary>Autodiscover found no EWS address for the mailbox: the address has to be typed in.</summary>
public sealed class AutodiscoverNotFoundException(string message) : EwsException(message);
