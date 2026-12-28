using AgentSharpLib.Transcripts;

namespace AgentSharp.Tests.Agent;

public class TranscriptOptionsHelpTests
{
    [Theory]
    [InlineData("--help")]
    [InlineData("-help")]
    [InlineData("-h")]
    [InlineData("/?")]
    [InlineData("-tools")]
    public void AWordMeantAsAnOption_IsNeverTakenAsTheFileName(string argument)
    {
        Assert.Null(TranscriptOptions.Parse(argument, out var name, out var error, allowStart: true));
        Assert.Equal("", name);
        Assert.NotNull(error);
    }
}
