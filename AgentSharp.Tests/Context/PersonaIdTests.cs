using AgentSharpLib.Context;

namespace AgentSharp.Tests.Context;

public class PersonaIdTests
{
    private static Persona Parse(string header)
    {
        Assert.True(PersonaFile.TryParse("nick", $"---\n{header}\n---\nprompt", PersonaSource.User, "nick.md", out var persona, out var error), error);
        return persona!;
    }

    [Fact]
    public void TheId_IsTheIdLine_ElseTheNickname()
    {
        Assert.Equal("nick", Parse("name: Some One").Id);
        var own = Parse("name: Some One\nid: p-001");
        Assert.Equal("p-001", own.Id);
        Assert.Equal("nick", own.Key);
    }

    [Fact]
    public void EveryBuiltInPersona_SaysItsId_WhichIsItsNickname_AndNoTwoShareOne()
    {
        var personas = PersonaCatalog.BuiltIn.Personas;

        Assert.All(personas, p => Assert.Equal(p.Key, p.Id));
        Assert.Equal(personas.Count, personas.Select(p => p.Id).Distinct().Count());
    }

    [Fact]
    public void TheSystemPrompt_StatesTheIdentifiers()
    {
        var prompt = new SystemPromptBuilder(new ProjectContext(Path.GetTempPath()), superPrompt: "cody").Build();

        Assert.Contains("- id: cody", prompt);
        Assert.Contains("- Display name: Cody Pando", prompt);
        Assert.Contains("- Nickname: cody", prompt);
        Assert.Contains("- Aliases: code", prompt);
    }

    [Fact]
    public void TwoPersonasWithOneName_AreToldApart_InOutput()
    {
        Assert.Equal("Erica Pando (erica2) > Ray Pando", PersonaIds.Display("@{erica2} > @{ray}"));
        Assert.Equal("Erica Pando (erica)", PersonaIds.DisplayName("erica"));
        Assert.Equal("@{nobody}", PersonaIds.Display("@{nobody}"));
    }
}
