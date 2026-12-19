namespace Win_AirMap.Services;

public sealed class ScheduleFetchException : Exception
{
    public ScheduleFetchException(string message, Exception? innerException = null)
        : base(message, innerException)
    {
    }
}
