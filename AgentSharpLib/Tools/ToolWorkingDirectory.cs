namespace AgentSharpLib.Tools;

/// <summary>
/// The folder the current conversation's tools work in. Normally the process's working directory. A called Pando Intellectual gets an
/// output folder of its own (see <see cref="Use"/>), so those answering at the same time cannot overwrite each other's files: what it
/// writes by a relative path goes there, and its shell commands start there. What it reads or edits by a relative path is taken from
/// its own folder if it is there, else from the project (the process's working directory). Absolute paths are used as they are.
/// The settings flow with the async call, so parallel conversations (and their sub-agents) each see their own.
/// </summary>
public static class ToolWorkingDirectory
{
    private static readonly AsyncLocal<string?> Own = new();
    private static readonly AsyncLocal<bool> EditsProject = new();
    private static readonly AsyncLocal<Func<string, bool>?> Withheld = new();

    /// <summary>What a tool says when asked for something this conversation may not read.</summary>
    public const string WithheldMessage = "Not available in this answer: it was asked for without memory or history, so earlier memory, " +
                                          "transcripts and other personas' files cannot be read, and no shell command can be run.";

    /// <summary>True while this conversation has something it may not read (see <see cref="Withhold"/>).</summary>
    public static bool Restricted => Withheld.Value is not null;

    /// <summary>Keeps the files <paramref name="hidden"/> answers true for (by full path) from being read, listed or searched in this async
    /// flow, sub-agents included, until the result is disposed; this conversation's own output folder stays readable. Null lifts it.</summary>
    public static IDisposable Withhold(Func<string, bool>? hidden)
    {
        var previous = Withheld.Value;
        Withheld.Value = hidden;
        return new Both(new Nothing(), () => Withheld.Value = previous);
    }

    /// <summary>True if this conversation may not read <paramref name="fullPath"/>.</summary>
    public static bool IsWithheld(string fullPath) =>
        Withheld.Value is { } hidden && !(Own.Value is { } own && IsWithin(fullPath, own)) && hidden(fullPath);

    /// <summary>True if <paramref name="path"/> is <paramref name="folder"/> or lies beneath it.</summary>
    public static bool IsWithin(string path, string folder) =>
        (Path.TrimEndingDirectorySeparator(path) + Path.DirectorySeparatorChar)
            .StartsWith(Path.TrimEndingDirectorySeparator(folder) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    private sealed class Nothing : IDisposable
    {
        public void Dispose() { }
    }

    /// <summary>This conversation's own output folder, or null when it has none.</summary>
    public static string? OwnFolder => Own.Value;

    /// <summary>The folder relative paths are written against: this conversation's own, else the process's working directory.</summary>
    public static string Current => Own.Value ?? Directory.GetCurrentDirectory();

    /// <summary>Makes <paramref name="folder"/> the working folder for this async flow until the result is disposed. Null changes nothing.</summary>
    /// <param name="editsProject">Whether writing by a relative path to a file the project already has changes that file rather than
    /// making a copy in the folder: true for the persona in charge, false for one answering a call. Null keeps the caller's setting.</param>
    public static IDisposable Use(string? folder, bool? editsProject = null)
    {
        var previous = Own.Value;
        var edited = EditsProject.Value;
        if (folder is not null) Own.Value = Path.GetFullPath(folder);
        if (editsProject is { } edits) EditsProject.Value = edits;
        return new Both(new Restore(Own, previous), () => EditsProject.Value = edited);
    }

    /// <summary>
    /// Output folders are only made when a file goes into them, but a shell command needs its folder to exist before it can start there.
    /// This makes <paramref name="folder"/> if it is this conversation's own and missing, and on disposal takes away
    /// whatever it made that is still empty.
    /// </summary>
    public static IDisposable Materialize(string folder)
    {
        var made = new List<string>();   // deepest first
        var full = Path.GetFullPath(folder);
        if (string.Equals(full, Own.Value, StringComparison.OrdinalIgnoreCase))
        {
            for (var dir = full; dir is not null && !Directory.Exists(dir); dir = Path.GetDirectoryName(dir))
                made.Add(dir);
            if (made.Count > 0) Directory.CreateDirectory(full);
        }
        return new RemoveEmpty(made);
    }

    private sealed class RemoveEmpty(List<string> made) : IDisposable
    {
        public void Dispose()
        {
            foreach (var dir in made)
            {
                try { Directory.Delete(dir, recursive: false); }   // refuses a folder with anything in it
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return; }
            }
        }
    }

    /// <summary>The full path to create or overwrite.</summary>
    public static string ResolveForWrite(string path)
    {
        var own = Path.GetFullPath(path, Path.GetFullPath(Current));
        if (!EditsProject.Value || Own.Value is null || Path.IsPathRooted(path) || Path.Exists(own)) return own;
        var project = Path.GetFullPath(path);
        return File.Exists(project) ? project : own;
    }

    /// <summary>The full path to read, list, search or edit: in this conversation's own folder if it exists there, else in the
    /// project, else (not found) in its own folder. "." is the project, which holds the own folder too.</summary>
    /// <exception cref="UnauthorizedAccessException">The path is one this conversation may not read.</exception>
    public static string ResolveExisting(string path)
    {
        var found = Find(path);
        return IsWithheld(found) ? throw new UnauthorizedAccessException(WithheldMessage) : found;
    }

    private static string Find(string path)
    {
        if (Own.Value is null) return Path.GetFullPath(path);
        var own = ResolveForWrite(path);
        if (Path.IsPathRooted(path)) return own;
        var project = Path.GetFullPath(path);
        if (path is "." or "./" or ".\\") return project;
        if (File.Exists(own) || Directory.Exists(own)) return own;
        return File.Exists(project) || Directory.Exists(project) ? project : own;
    }

    private sealed class Both(IDisposable first, Action then) : IDisposable
    {
        public void Dispose() { first.Dispose(); then(); }
    }

    private sealed class Restore(AsyncLocal<string?> setting, string? previous) : IDisposable
    {
        public void Dispose() => setting.Value = previous;
    }
}
