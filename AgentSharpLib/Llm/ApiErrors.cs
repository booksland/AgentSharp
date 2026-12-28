using System.Text.Json;

namespace AgentSharpLib.Llm;

/// <summary>What the loop and the screen need from an error a provider's API answered with.</summary>
public static class ApiErrors
{
    private const string RetryAfterKey = "retry-after";

    /// <summary>The exception for a failed response: its status and whole body, and how long the provider says to wait, if it does.</summary>
    internal static HttpRequestException From(HttpResponseMessage response, string message)
    {
        var error = new HttpRequestException(message, null, response.StatusCode);
        var header = response.Headers.RetryAfter;
        if ((header?.Delta ?? header?.Date - DateTimeOffset.UtcNow) is { } wait && wait > TimeSpan.Zero)
            error.Data[RetryAfterKey] = wait;
        return error;
    }

    /// <summary>How long the provider asked to be left before the next request, or null if it did not say.</summary>
    public static TimeSpan? RetryAfter(Exception exception) => exception.Data[RetryAfterKey] as TimeSpan?;

    /// <summary>
    /// One line for the screen: the status and the provider's own sentence, in place of the response body and stack trace.
    /// Null for anything that is not an error a provider answered with.
    /// </summary>
    public static string? Summarize(Exception exception)
    {
        if (exception is not HttpRequestException { StatusCode: { } status } error) return null;
        var text = error.Message;
        var body = text.IndexOf('{');
        if (body >= 0)
        {
            try
            {
                using var json = JsonDocument.Parse(text[body..]);
                if (json.RootElement.TryGetProperty("error", out var detail) && detail.TryGetProperty("message", out var said)
                    && said.GetString() is { Length: > 0 } sentence)
                    text = sentence;
            }
            catch (Exception e) when (e is JsonException or InvalidOperationException) { } // not the usual shape: show it as it is
        }
        return $"HTTP {(int)status}: {text.ReplaceLineEndings(" ")}";
    }
}
