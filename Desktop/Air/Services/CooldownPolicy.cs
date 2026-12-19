using System.Net;

namespace Win_AirMap.Services;

public static class CooldownPolicy
{
    public static int GetCooldownSeconds(Exception? exception, int failCount, int errorCooldownSeconds, int maxCooldownSeconds)
    {
        var baseCooldown = Math.Max(errorCooldownSeconds, 10);
        var maxCooldown = Math.Max(5, maxCooldownSeconds);
        var message = GetErrorText(exception);

        if (exception is ApiFetchException { RetryAfterSeconds: > 0 } apiRetry)
        {
            baseCooldown = apiRetry.RetryAfterSeconds!.Value;
        }
        else if (exception is ApiFetchException { StatusCode: HttpStatusCode.Forbidden })
        {
            baseCooldown = 1800;
        }
        else if (exception is ApiFetchException { StatusCode: (HttpStatusCode)429 })
        {
            baseCooldown = 120;
        }
        else if (message.Contains("timeout", StringComparison.OrdinalIgnoreCase)
            || message.Contains("timed out", StringComparison.OrdinalIgnoreCase)
            || message.Contains("タイムアウト", StringComparison.OrdinalIgnoreCase))
        {
            baseCooldown = 45;
        }
        else
        {
            baseCooldown = Math.Max(
                baseCooldown,
                Math.Min(maxCooldown, (int)(10 * Math.Pow(2, Math.Min(4, Math.Max(0, failCount))))));
        }

        return Math.Min(maxCooldown, Math.Max(5, baseCooldown));
    }

    public static string GetErrorText(Exception? exception)
    {
        var message = exception switch
        {
            null => "unknown error",
            ApiFetchException api => api.Message,
            _ => exception.Message
        };

        if (message.Length > 120)
        {
            message = message[..120] + "...";
        }

        return message;
    }
}
