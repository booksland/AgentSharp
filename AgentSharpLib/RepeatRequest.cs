namespace AgentSharpLib;

/// <summary>
/// A parsed "/repeat [n] &lt;string&gt;": run <see cref="Line"/> <see cref="Times"/> times, one after another, each time as if it had
/// been typed at the prompt. The line is a prompt or one of the commands in <see cref="Commands"/>. The /repeat line itself goes on the
/// record ahead of the runs (see <see cref="Record"/>): a local entry that takes no prompt number and is never sent to a provider.
/// </summary>
public sealed record RepeatRequest(int Times, string Line)
{
    public const int DefaultTimes = 2;

    /// <summary>What the record of a /repeat line starts with.</summary>
    public const string RecordPrefix = "Repeat: ";

    /// <summary>Records the typed line ("/repeat 3 /call ...") in <paramref name="history"/>; call it before the first run, so that
    /// a transcript shows it there and lists it with the questions.</summary>
    public static void Record(Agent.ConversationHistory history, string typedCommand) =>
        history.AddHandoffRecord(RecordPrefix + typedCommand.Trim());

    /// <summary>What <see cref="MaxTimes"/> is unless the app is told otherwise.</summary>
    public const int DefaultMaxTimes = 25;

    private static int _maxTimes = DefaultMaxTimes;

    /// <summary>The most times one /repeat may run its line, so that a typo cannot start a very long run: 25 unless the app was
    /// started with <c>--max-repeat</c> (or AGENT_MAX_REPEAT, or max_repeat in config.json). A /repeat that asks for more is refused.</summary>
    public static int MaxTimes
    {
        get => _maxTimes;
        set => _maxTimes = value >= 1 ? value : throw new ArgumentOutOfRangeException(nameof(value), "The most repeats must be at least 1.");
    }

    /// <summary>The commands that can be repeated. Each app's repeat dispatch must handle every one listed here.</summary>
    public static IReadOnlyList<string> Commands { get; } = ["/call"];

    public const string Usage = "/repeat [n] <prompt | /call ...> (n is how many times, default 2; at most 25 unless the app was started with --max-repeat)";

    /// <summary>
    /// The first word is n when it is a whole number; otherwise n is <see cref="DefaultTimes"/> and the whole argument is the line.
    /// False with a null <paramref name="error"/> when there is nothing to repeat (show <see cref="Usage"/>).
    /// </summary>
    public static bool TryParse(string? argument, out RepeatRequest? request, out string? error)
    {
        request = null;
        error = null;
        var text = (argument ?? "").Trim();
        var times = Math.Min(DefaultTimes, MaxTimes);
        var first = FirstWord(text);
        if (first.Length > 0 && (first.All(char.IsAsciiDigit) || (first[0] == '-' && first.Length > 1 && first[1..].All(char.IsAsciiDigit))))
        {
            if (!int.TryParse(first, out times) || times < 1 || times > MaxTimes)
            {
                error = $"The number of times must be from 1 to {MaxTimes} (start the app with --max-repeat <n> to change the maximum).";
                return false;
            }
            text = text[first.Length..].TrimStart();
        }
        if (text.Length == 0)
            return false;

        // "/? <query>" is a prompt written as a command, so it repeats like any prompt.
        if (CommandLineParser.ExpandAlias(text) == text
            && (text[0] == '!' || (text[0] == '/' && !Commands.Contains(FirstWord(text), StringComparer.OrdinalIgnoreCase))))
        {
            error = $"/repeat cannot run '{FirstWord(text)}': only prompts and {string.Join(", ", Commands)} can be repeated.";
            return false;
        }
        request = new RepeatRequest(times, text);
        return true;
    }

    /// <summary>
    /// Runs the line <see cref="Times"/> times, each one finished before the next starts. <paramref name="runOnce"/> returns false when
    /// its run was interrupted or failed, which stops the rest. Returns how many runs completed.
    /// </summary>
    public async Task<int> RunAsync(Func<string, Task<bool>> runOnce)
    {
        for (var done = 0; done < Times; done++)
            if (!await runOnce(Line))
                return done;
        return Times;
    }

    private static string FirstWord(string text)
    {
        var end = text.IndexOfAny([' ', '\t', '\r', '\n']);
        return end < 0 ? text : text[..end];
    }
}
