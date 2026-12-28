using System.Net;
using AgentSharpLib.Agent;
using AgentSharpLib.Llm;
using AgentSharpLib.Safety;
using AgentSharpLib.Tools;

namespace AgentSharp.Tests.Agent;

public class RateLimitTests
{
    private static HttpRequestException Limited() => new(
        "Anthropic API error 429 Too Many Requests: {\"type\":\"error\",\"error\":{\"type\":\"rate_limit_error\",\"message\":\"Too many tokens.\"}}",
        null, HttpStatusCode.TooManyRequests);

    private static (AgentLoop Loop, List<TimeSpan> Waits) NewLoop(ILlmClient llm)
    {
        var waits = new List<TimeSpan>();
        var loop = new AgentLoop(llm, new ToolRegistry(), new ApprovalGate(), "system prompt")
        {
            RateLimitDelay = (wait, _) => { waits.Add(wait); return Task.CompletedTask; }
        };
        return (loop, waits);
    }

    [Fact]
    public async Task ARateLimit_IsWaitedOut_AndTheModelIsNotTold()
    {
        var llm = new FakeStreamingLlmClient();
        for (var i = 0; i < 4; i++) llm.EnqueueThrow(Limited());   // more than the three tries other errors get
        llm.Enqueue(new TextDelta("Done."), new StreamDone("end_turn"));
        var (loop, waits) = NewLoop(llm);

        Assert.Equal("Done.", await loop.RunTurnStreamingAsync("hi"));

        Assert.Equal(4, waits.Count);
        Assert.Single(llm.Requests[^1].Messages);
    }

    [Fact]
    public async Task ARateLimitThatDoesNotPass_StopsTheTurn()
    {
        var llm = new FakeLlmClient();
        for (var i = 0; i <= AgentLoop.MaxRateLimitWaits; i++) llm.EnqueueThrow(Limited());
        var (loop, waits) = NewLoop(llm);

        await loop.RunTurnNonStreamingAsync("hi");

        Assert.Equal(AgentLoop.MaxRateLimitWaits, waits.Count);
        Assert.Equal(AgentLoop.MaxRateLimitWaits + 1, llm.CallCount);
    }

    [Fact]
    public void Summarize_GivesTheProvidersSentence()
    {
        Assert.Equal("HTTP 429: Too many tokens.", ApiErrors.Summarize(Limited()));
        Assert.Null(ApiErrors.Summarize(new IOException("dropped")));
    }
}
