using System.Net;

namespace Win_AirMap.Services;

public sealed class ApiFetchException : Exception
{
    public ApiFetchException(string message, HttpStatusCode? statusCode = null, int? retryAfterSeconds = null, Exception? innerException = null)
        : base(message, innerException)
    {
        StatusCode = statusCode;
        RetryAfterSeconds = retryAfterSeconds;
    }

    public HttpStatusCode? StatusCode { get; }
    public int? RetryAfterSeconds { get; }
}
