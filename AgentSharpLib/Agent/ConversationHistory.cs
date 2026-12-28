using AgentSharpLib.Transcripts;
using AgentSharpLib.Context;
using System.Text.Json;
using AgentSharpLib.Llm;

namespace AgentSharpLib.Agent;

/// <summary>
/// Manages the append-only conversation history.
/// This is the primary state of the agent -- no separate state machine needed.
/// Every LLM call, tool call, and result accumulates here.
/// </summary>
public enum TokenCountKind { Estimated, Calibrated, Actual }

public class ConversationHistory
{
    private readonly List<ChatMessage> _messages = new();

    public IReadOnlyList<ChatMessage> Messages => _messages;
    public int Count => _messages.Count;

    /// <summary>
    /// How many questions the user has asked so far -- user messages with typed text,
    /// not tool results. It is the number of Q&amp;A pairs a transcript would show, so
    /// the next question is <c>QuestionCount + 1</c>.
    /// </summary>
    public int QuestionCount
        => PromptOffset + _messages.Count(IsPrompt);

    /// <summary>
    /// Prompts (typed, loop-generated and checkpoint) that /trim has dropped from the front of
    /// this history. Prompt numbers keep counting from here, so they never go backwards.
    /// </summary>
    public int PromptOffset { get; private set; }

    /// <summary>Turns that /trim has dropped from the front of this history.</summary>
    public int TurnOffset { get; private set; }

    /// <summary>
    /// The id of the saved session holding this conversation as it was before its latest /trim, or null if
    /// it was never trimmed (or was trimmed with nowhere to save). That session carries the pointer from
    /// the trim before, so the saved sessions chain backwards. Nothing checks that the file still exists.
    /// </summary>
    public string? PreviousSessionId { get; set; }

    internal static bool IsPrompt(ChatMessage m)
        => m.Role == MessageRole.User && m.Content.OfType<TextBlock>().Any(b => b.Text.Length > 0);

    /// <summary>Puts back the counts saved with a session (zero for a session never trimmed).</summary>
    public void RestoreOffsets(int prompts, int turns)
    {
        PromptOffset = Math.Max(prompts, 0);
        TurnOffset = Math.Max(turns, 0);
    }

    private long _realPromptTokens;
    private long _estimatedTokensThen;
    private long _overheadThen;

    /// <summary>
    /// Records the provider's own token count for the prompt just sent (this history as it stood), so the
    /// character-based estimate can be anchored to a real figure.
    /// </summary>
    /// <param name="realPromptTokens">The whole request: system prompt, tool definitions and messages.</param>
    /// <param name="overheadTokens">An estimate of the system prompt and tool definitions alone. They are a fixed
    /// ~15,000 tokens that do not grow with the conversation, so they must not be scaled with it; passing them
    /// lets <see cref="TokenScale"/> be measured on the messages only.</param>
    public void RecordPromptUsage(long realPromptTokens, long overheadTokens = 0)
    {
        var estimate = HistoryCompactor.EstimateTokens(_messages);
        if (realPromptTokens <= 0 || estimate <= 0) return;
        _realPromptTokens = realPromptTokens;
        _estimatedTokensThen = estimate;
        _overheadThen = Math.Max(overheadTokens, 0);
        _countAtRecord = SentCount;
    }

    private int _countAtRecord = -1;

    /// <summary>How many messages would be sent to a provider: the history less the local records (/trim, handoff, /status), which change nothing the provider counts.</summary>
    private int SentCount => _messages.Count(m => m.IsSent);

    /// <summary>
    /// How big the conversation is in tokens: the provider's own count of the last request when nothing
    /// has been added since (Actual), that count plus the growth since, estimated (Calibrated), or the
    /// characters / 4 estimate when no real count has been seen yet (Estimated). The real count includes
    /// the system prompt and tool definitions; the estimate covers the messages only.
    ///
    /// Calibrated is the real count plus the change in the message estimate times <see cref="TokenScale"/>,
    /// never the whole estimate times a ratio: that ratio is the real count (with its fixed system prompt and
    /// tools) over a message estimate that is tiny early on -- 15,000 over the 3 tokens of "who are you" is
    /// about 5,000 -- and multiplying the first reply by it reported a 2.5-million-token, 251% full context.
    /// </summary>
    public (long Tokens, TokenCountKind Kind) ContextTokens()
    {
        var estimate = HistoryCompactor.EstimateTokens(_messages);
        if (TokenScale is not { } scale) return (estimate, TokenCountKind.Estimated);
        if (SentCount == _countAtRecord) return (_realPromptTokens, TokenCountKind.Actual);
        return (Math.Max(0, (long)(_realPromptTokens + (estimate - _estimatedTokensThen) * scale)), TokenCountKind.Calibrated);
    }

    /// <summary>
    /// Real tokens per estimated message token, or null until a real count has been recorded. Measured on the
    /// messages only (the recorded overhead is taken off the real count first) and kept between
    /// <see cref="MinTokenScale"/> and <see cref="MaxTokenScale"/>, so a conversation too short to measure
    /// anything from cannot produce an absurd ratio.
    /// </summary>
    public double? TokenScale => _estimatedTokensThen > 0
        ? Math.Clamp((double)(_realPromptTokens - _overheadThen) / _estimatedTokensThen, MinTokenScale, MaxTokenScale)
        : null;

    /// <summary>The range real tokens per estimated token can plausibly be in; the estimate is within a factor of two either way.</summary>
    public const double MinTokenScale = 0.5, MaxTokenScale = 2.0;

    /// <summary>
    /// How many turns have been started: typed prompts and /save, /load checkpoints. Loop-generated
    /// (sys) prompts continue the turn they came from. Derived from the history, so a restored
    /// conversation carries its turn count with it.
    /// </summary>
    public int TurnCount
        => TurnOffset + _messages.Count(m => IsPrompt(m) && m.Kind != PromptKind.Sys);

    public void AddUserMessage(string text, PromptKind kind = PromptKind.Std)
        => Add(ChatMessage.UserText(text, kind));

    /// <summary>Records a command line that changes what happens next, as a numbered prompt that is never sent (see <see cref="ChatMessage.LocalOnly"/>).</summary>
    public void AddCommand(string commandLine)
        => Add(ChatMessage.UserText(commandLine.Trim()) with { LocalOnly = true });

    /// <summary>Whether there is anything besides recorded command lines, so worth saving automatically.</summary>
    public bool HasConversation => _messages.Any(m => !m.LocalOnly);

    public void AddCompactionNote(string text)
        => Add(ChatMessage.AssistantCompaction(text));

    public void AddStatusRecord(string text)
        => Add(ChatMessage.AssistantStatus(text));

    public void AddHandoffRecord(string text)
        => Add(ChatMessage.AssistantHandoff(text));

    public void AddAssistantError(string text)
        => Add(ChatMessage.AssistantError(text));

    public void AddAssistantMessage(ChatMessage message)
        => Add(message);

    public void AddAssistantMessage(IReadOnlyList<ContentBlock> content)
        => Add(new ChatMessage
        {
            Role = MessageRole.Assistant,
            Content = content
        });

    public void AddToolResults(IEnumerable<ToolResultBlock> results)
        => Add(ChatMessage.ToolResults(results));

    /// <summary>Appends a new message, stamping it with the current time unless it already has one, and a prompt with its number.</summary>
    private void Add(ChatMessage message)
    {
        if (IsPrompt(message)) message = message with { Number = QuestionCount + 1 };   // the number the console shows for it
        _messages.Add(message.Timestamp is null ? message with { Timestamp = DateTimeOffset.Now } : message);
    }

    /// <summary>
    /// Appends a message read back from a saved session exactly as it was, keeping its
    /// original timestamp -- or none, for a session saved before timestamps were recorded.
    /// </summary>
    public void AddRestored(ChatMessage message)
        => _messages.Add(message);

    /// <summary>
    /// A separate history holding the first <paramref name="count"/> messages of this one (all of them by default), with the same
    /// prompt and turn numbering plus <paramref name="extraPrompts"/>, so a conversation that runs on the copy numbers its prompts
    /// as if the messages added to this one since were there. Changes to the copy never reach this history.
    /// </summary>
    public ConversationHistory Copy(int? count = null, int extraPrompts = 0)
    {
        var copy = new ConversationHistory { PreviousSessionId = PreviousSessionId };
        foreach (var message in _messages.Take(count ?? _messages.Count))
            copy.AddRestored(message);
        copy.RestoreOffsets(PromptOffset + extraPrompts, TurnOffset + extraPrompts);
        return copy;
    }

    /// <summary>Blanks what was saved to a persona's private memory, as it appears in the <c>remember</c> calls of this conversation,
    /// for a copy handed to a persona that may not read other personas' private memory.</summary>
    public void WithholdPrivateMemories()
    {
        static bool Private(ContentBlock block) =>
            block is ToolUseBlock { Name: "remember" } use && use.Input.ValueKind == JsonValueKind.Object &&
            // No scope counts too: under --privatememory that is a private save, and elsewhere the entry is in shared memory anyway.
            (!use.Input.TryGetProperty("scope", out var scope) || scope.ValueKind != JsonValueKind.String || scope.GetString() == "persona");

        var blank = JsonSerializer.SerializeToElement(new { entry = "(private memory, withheld)", scope = "persona" });
        for (var i = 0; i < _messages.Count; i++)
            if (_messages[i].Content.Any(Private))
                _messages[i] = _messages[i] with { Content = _messages[i].Content.Select(b => Private(b) ? (ContentBlock)((ToolUseBlock)b with { Input = blank }) : b).ToList() };
    }

    /// <summary>
    /// Marks each earlier answer with who wrote it ("[Written by Ray Pando]", with "(you)" for <paramref name="reader"/>'s own), for a copy
    /// handed to a called persona: the handoff and return records that say who was speaking are not sent to the model, so without this it
    /// cannot tell its own answers from the others'. The speaker is found by replaying those records. Returns how many were marked.
    /// </summary>
    /// <param name="current">The persona in charge, for a history with no handoff or return record.</param>
    /// <param name="reader">The persona the copy is for.</param>
    public int LabelAnswers(string current, string reader)
    {
        (string? From, string? To)? Record(ChatMessage m) => m.Role == MessageRole.Assistant && m.Kind == PromptKind.Hnd
            ? ConversationTranscript.ParseHandoffRecord(string.Join("", m.Content.OfType<TextBlock>().Select(b => b.Text))) : null;

        var speaker = _messages.Select(Record).FirstOrDefault(r => r is not null)?.From ?? current;
        var fresh = true;   // nothing labelled since the last prompt or change of speaker
        var labelled = 0;
        for (var i = 0; i < _messages.Count; i++)
        {
            var message = _messages[i];
            if (Record(message) is { } switched) { speaker = switched.To ?? speaker; fresh = true; continue; }
            if (IsPrompt(message)) { fresh = true; continue; }
            if (!fresh || message.Role != MessageRole.Assistant || message.Kind.IsLocalRecord() || message.Kind == PromptKind.Err) continue;
            var text = message.Content.OfType<TextBlock>().FirstOrDefault();
            if (text is null) continue;

            var mine = string.Equals(speaker, reader, StringComparison.OrdinalIgnoreCase);
            var mark = $"[Written by {SystemPromptBuilder.ResolveAgentName(speaker)}{(mine ? " (you)" : "")}]\n";
            _messages[i] = message with { Content = message.Content.Select(b => ReferenceEquals(b, text) ? (ContentBlock)(text with { Text = mark + text.Text }) : b).ToList() };
            fresh = false;
            labelled++;
        }
        return labelled;
    }

    public void Clear()
    {
        _messages.Clear();
        PromptOffset = TurnOffset = 0;
        PreviousSessionId = null;
        _realPromptTokens = _estimatedTokensThen = 0;
        _countAtRecord = -1;
    }

    /// <summary>
    /// Removes every message added after <paramref name="count"/>. Used to roll
    /// back a turn that was cancelled partway through (e.g. Ctrl+C), so the
    /// interrupted user message and any partial assistant/tool-result messages
    /// don't linger in history.
    /// </summary>
    public void TruncateTo(int count)
    {
        if (count < _messages.Count)
            _messages.RemoveRange(count, _messages.Count - count);
    }

    /// <summary>Removes the first <paramref name="count"/> messages (the oldest), keeping prompt and turn numbering going. Used by /trim.</summary>
    public void DropFirst(int count)
    {
        if (count <= 0) return;
        count = Math.Min(count, _messages.Count);
        var dropped = _messages.Take(count).Where(IsPrompt).ToList();
        PromptOffset += dropped.Count;
        TurnOffset += dropped.Count(m => m.Kind != PromptKind.Sys);
        _messages.RemoveRange(0, count);
        _countAtRecord = -1;
    }

    /// <summary>
    /// Get the last assistant text response.
    /// </summary>
    public string? GetLastAssistantText()
        => _messages.LastOrDefault(m => m.Role == MessageRole.Assistant && !m.Kind.IsLocalRecord())?.GetText();
}
