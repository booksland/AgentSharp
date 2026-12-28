using AgentSharpApp.Ui;
using AgentSharpLib;

namespace AgentSharp.Tests.Ui;

public class RepeatRequestTests
{
    [Theory]
    [InlineData("/call ray hello", 2, "/call ray hello")]
    [InlineData("3 /call --blind world  tell a joke", 3, "/call --blind world  tell a joke")]
    [InlineData("tell a joke", 2, "tell a joke")]
    [InlineData("1 tell a joke", 1, "tell a joke")]
    [InlineData("3 5 jokes please", 3, "5 jokes please")]
    [InlineData("  4   /CALL ray hi ", 4, "/CALL ray hi")]
    [InlineData("/? agent frameworks", 2, "/? agent frameworks")]
    public void TryParse_ReadsTheCountAndTheLine(string argument, int times, string line)
    {
        Assert.True(RepeatRequest.TryParse(argument, out var request, out var error));
        Assert.Null(error);
        Assert.Equal(new RepeatRequest(times, line), request);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("3")]
    public void TryParse_WithNothingToRepeat_IsUsage(string? argument)
    {
        Assert.False(RepeatRequest.TryParse(argument, out _, out var error));
        Assert.Null(error);
    }

    [Theory]
    [InlineData("0 hello")]
    [InlineData("-2 hello")]
    [InlineData("99999999999 hello")]
    [InlineData("/save")]
    [InlineData("3 /exit")]
    [InlineData("2 /repeat 2 hello")]
    [InlineData("/callx ray hi")]
    [InlineData("!Get-Date")]
    public void TryParse_RefusesBadCountsAndOtherCommands(string argument)
    {
        Assert.False(RepeatRequest.TryParse(argument, out var request, out var error));
        Assert.Null(request);
        Assert.NotNull(error);
    }

    [Fact]
    public async Task TheMaximum_Is25_UnlessTheAppIsToldOtherwise()
    {
        Assert.True(RepeatRequest.TryParse("25 hi", out _, out _));
        Assert.False(RepeatRequest.TryParse("26 hi", out _, out var error));
        Assert.Contains("1 to 25", error);
        Assert.Contains("--max-repeat", error);

        var options = CommandLineParser.Parse(["--max-repeat", "200"], _ => null, "no-such-config.json").Options;
        Assert.Equal(200, options.MaxRepeat);
        Assert.Equal(7, CommandLineParser.Parse([], name => name == "AGENT_MAX_REPEAT" ? "7" : null, "no-such-config.json").Options.MaxRepeat);
        try
        {
            // The app's --max-repeat goes through the builder.
            await new AgentBuilder().WithLlmClient(new AgentSharp.Tests.Agent.FakeLlmClient()).WithoutProjectScan().WithoutMemory().WithOptions(options).BuildAsync();
            Assert.True(RepeatRequest.TryParse("200 hi", out _, out _));
            Assert.False(RepeatRequest.TryParse("201 hi", out _, out _));

            RepeatRequest.MaxTimes = 1;   // below the default count: a bare /repeat runs once
            Assert.True(RepeatRequest.TryParse("hi", out var request, out _));
            Assert.Equal(1, request!.Times);
        }
        finally { RepeatRequest.MaxTimes = RepeatRequest.DefaultMaxTimes; }
    }

    [Fact]
    public async Task RunAsync_RunsOneAfterAnother()
    {
        var log = new List<string>();
        var done = await new RepeatRequest(3, "x").RunAsync(async line =>
        {
            log.Add("start " + line);
            await Task.Yield();
            log.Add("end " + line);
            return true;
        });

        Assert.Equal(3, done);
        Assert.Equal(["start x", "end x", "start x", "end x", "start x", "end x"], log);
    }

    [Fact]
    public async Task RunAsync_StopsAtTheFirstRunThatDoesNotComplete()
    {
        var runs = 0;
        var done = await new RepeatRequest(5, "x").RunAsync(_ => Task.FromResult(++runs < 3));

        Assert.Equal(2, done);
        Assert.Equal(3, runs);
    }

    [Fact]
    public void TheMainApp_ParsesRepeat()
    {
        var command = CommandParser.Parse("/repeat 3 /call ray hi");

        Assert.Equal(CommandType.Repeat, command.Type);
        Assert.Equal("3 /call ray hi", command.Argument);
    }

    [Fact]
    public async Task ACommandLine_TakesAPromptNumber_IsListedFirst_SurvivesASave_AndIsNeverSent()
    {
        var history = new AgentSharpLib.Agent.ConversationHistory();
        history.AddCommand("/repeat 3 tell a joke");
        Assert.False(history.HasConversation);
        history.AddUserMessage("tell a joke");

        Assert.Equal(2, history.QuestionCount);
        Assert.Equal([false, true], history.Messages.Select(m => m.IsSent));

        var dir = Path.Combine(Path.GetTempPath(), "repeat-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var sessions = new AgentSharpLib.Memory.SessionManager(dir);
            var id = await sessions.SaveAsync(history, "cmd");
            var loaded = await sessions.LoadAsync(id!);
            Assert.Equal([false, true], loaded!.Messages.Select(m => m.IsSent));

            var text = File.ReadAllText(AgentSharpLib.Transcripts.ConversationTranscript.Write(loaded, "prompt", dir, "t.md"));
            var listed = text.IndexOf("- **Q1** /repeat 3 tell a joke", StringComparison.Ordinal);
            Assert.True(listed > 0);
            Assert.True(listed < text.IndexOf("- **Q2** tell a joke", StringComparison.Ordinal));
            Assert.DoesNotContain("## A1", text);   // the command has no answer of its own
        }
        finally { Directory.Delete(dir, true); }
    }
}
