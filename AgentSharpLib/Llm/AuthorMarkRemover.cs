using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace AgentSharpLib.Llm;

/// <summary>
/// A client that takes the "[Written by ...]" lines off the front of each response. The application puts such a line on each earlier
/// answer in a called persona's copy of the conversation (<c>ConversationHistory.LabelAnswers</c>), and models copy it onto their own
/// replies although told not to. Removed here, it never reaches the screen, the history or the caller. Everything else passes through.
/// </summary>
internal sealed class AuthorMarkRemover(ILlmClient inner) : ILlmClient
{
    private const string Start = "[Written by ";
    private static readonly Regex Marks = new(@"^(\s*\[Written by [^\]\r\n]*\])+\s*", RegexOptions.Compiled);

    public string ProviderName => inner.ProviderName;
    public string ModelId => inner.ModelId;
    public TimeSpan StreamingTimeout => inner.StreamingTimeout;
    public TimeSpan NonStreamingTimeout => inner.NonStreamingTimeout;
    public string? LastRequestId => inner.LastRequestId;
    public string WebSearchUnavailableReason => inner.WebSearchUnavailableReason;
    public Uri? Endpoint => inner.Endpoint;

    public Task<long?> CountPromptTokensAsync(LlmRequest request, CancellationToken ct = default) => inner.CountPromptTokensAsync(request, ct);

    public Task<WebSearchAnswer?> AskWithWebSearchAsync(string systemPrompt, string question, int maxTokens,
        CancellationToken ct = default, Action<SearchProgress>? onProgress = null)
        => inner.AskWithWebSearchAsync(systemPrompt, question, maxTokens, ct, onProgress);

    public async Task<LlmResponse> SendAsync(LlmRequest request, CancellationToken ct = default)
    {
        var response = await inner.SendAsync(request, ct);
        var first = response.Message.Content.OfType<TextBlock>().FirstOrDefault();
        if (first is null || !Marks.IsMatch(first.Text)) return response;

        var text = Marks.Replace(first.Text, "");
        var content = response.Message.Content
            .Select(b => ReferenceEquals(b, first) ? text.Length > 0 ? first with { Text = text } : null : b)
            .OfType<ContentBlock>().ToList();
        return response with { Message = response.Message with { Content = content } };
    }

    public async IAsyncEnumerable<StreamEvent> StreamAsync(LlmRequest request, [EnumeratorCancellation] CancellationToken ct = default)
    {
        var held = "";          // the start of the response, while it may still be a mark
        var opening = true;     // nothing of the response's own text has been passed on yet
        var removed = false;    // a mark was taken off, so blank space that follows it goes too

        await foreach (var evt in inner.StreamAsync(request, ct))
        {
            if (opening && evt is TextDelta delta)
            {
                var text = held + delta.Text;
                removed |= Marks.IsMatch(text);
                held = Unmarked(text);
                if (removed) held = held.TrimStart();
                if (MayStillBeAMark(held)) continue;
                opening = false;
                yield return new TextDelta(held);
                held = "";
                continue;
            }
            // Something other than text: what was held is not going to grow into a mark.
            if (opening && evt is ToolUseStart or StreamDone)
            {
                if (held.Trim().Length > 0) yield return new TextDelta(held);
                held = "";
                opening = evt is not ToolUseStart;
            }
            yield return evt;
        }
        if (held.Trim().Length > 0) yield return new TextDelta(held);
    }

    // The text without the complete marks at its front, and without the blank space after them.
    private static string Unmarked(string text) => Marks.Replace(text, "");

    private static bool MayStillBeAMark(string text)
    {
        var start = text.TrimStart();
        return start.Length < Start.Length
            ? Start.StartsWith(start, StringComparison.Ordinal)
            : start.StartsWith(Start, StringComparison.Ordinal) && start.IndexOfAny([']', '\n']) < 0;
    }
}
