using System.Text.RegularExpressions;

namespace AgentSharpLib.Context;

/// <summary>
/// Turns persona ids into what people read. The records kept in the history hold a persona as <c>@{id}</c> (see <see cref="Ref"/>),
/// so they still mean the same persona when names change or are shared; <see cref="Display"/> puts the display names in for output.
/// </summary>
public static partial class PersonaIds
{
    [GeneratedRegex(@"@\{([a-z0-9][a-z0-9_-]{0,31})\}")]
    private static partial Regex Token();

    /// <summary>How a record refers to the persona with this id.</summary>
    public static string Ref(string id) => "@{" + id + "}";

    /// <summary>The display name of the persona with this id, followed by its nickname in brackets when another persona has the same
    /// name; the id itself if no persona has it.</summary>
    public static string DisplayName(string id)
    {
        var catalog = PersonaRegistry.Current;
        if (catalog.Find(id) is not { } persona) return id;
        var shared = catalog.Personas.Any(p => p.Id != persona.Id && string.Equals(p.Name, persona.Name, StringComparison.OrdinalIgnoreCase));
        return shared ? $"{persona.Name} ({persona.Key})" : persona.Name;
    }

    /// <summary><paramref name="text"/> with each reference to a known persona replaced by its display name.</summary>
    public static string Display(string text) =>
        Token().Replace(text, m => PersonaRegistry.Current.Find(m.Groups[1].Value) is null ? m.Value : DisplayName(m.Groups[1].Value));

    /// <summary>The id in one side of a record, or null if it is not a reference (a custom system prompt, "no one").</summary>
    public static string? IdOf(string? text) =>
        Token().Match(text?.Trim() ?? "") is { Success: true } m && m.Length == m.Value.Length && m.Value == text!.Trim() ? m.Groups[1].Value : null;
}
