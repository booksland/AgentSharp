using AgentSharpLib.Agent;
using AgentSharpLib.Llm;
using AgentSharpLib.Transcripts;

namespace AgentSharp.Tests.Ui;

public class TranscriptNoHandoffTests
{
    [Fact]
    public void Parse_ReadsNoHandoff()
    {
        var options = TranscriptOptions.Parse("notes.md --nohandoff", out var name, out _);

        Assert.Equal("notes.md", name);
        Assert.True(options!.OmitHandoffs);
        Assert.False(TranscriptOptions.Parse("notes.md", out _, out _)!.OmitHandoffs);
    }

    [Fact]
    public void NoHandoff_LeavesOutHandoffAndReturnEntries_AndExtraBlankLines()
    {
        var history = new ConversationHistory();
        history.AddUserMessage("first\n\n\n\nsecond");
        history.AddHandoffRecord("Handoff: Ray Pando -> Andy Pando (help). PI stack: Ray Pando > Andy Pando (current)");
        history.AddHandoffRecord("Referral: Andy Pando -> Ray Pando (pass)");
        history.AddHandoffRecord("Return: Andy Pando -> Ray Pando. PI stack: Ray Pando (current)");
        var dir = Path.Combine(Path.GetTempPath(), "nohandoff-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string Write(TranscriptOptions? options) => File.ReadAllText(ConversationTranscript.Write(history, "prompt", dir, "t.md", options: options)).Replace("\r\n", "\n");

            var full = Write(null);
            Assert.Contains("Handoff: Ray Pando", full);
            Assert.Contains("Return: Andy Pando", full);
            Assert.Contains("first\n\n\n\nsecond", full);

            var trimmed = Write(new TranscriptOptions(OmitHandoffs: true));
            Assert.DoesNotContain("Handoff:", trimmed);
            Assert.DoesNotContain("Return:", trimmed);
            Assert.DoesNotContain("## H1\n\n## H1", trimmed);
            Assert.Single(System.Text.RegularExpressions.Regex.Matches(trimmed, "(?m)^## H1$"));   // the referral's
            Assert.Contains("Referral: Andy Pando", trimmed);
            Assert.Contains("first\n\nsecond", trimmed);
            Assert.DoesNotContain("\n\n\n", trimmed);
        }
        finally { Directory.Delete(dir, true); }
    }
}
