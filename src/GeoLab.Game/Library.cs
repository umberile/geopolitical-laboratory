using System.Globalization;
using GeoLab.Engine.Core;
using GeoLab.Simulation.Scenario;
using GeoLab.Simulation.Timelines;

namespace GeoLab.Game;

/// <summary>A scenario that can be started, or the reason it cannot.</summary>
internal sealed record ScenarioEntry(string Name, ScenarioFile? Scenario, string Problem);

/// <summary>A saved simulation that can be opened, or the reason it cannot.</summary>
internal sealed record SaveEntry(string Path, string Name, bool Automatic, DateTime Saved, SaveSummary? Summary, string Problem);

/// <summary>Finds the scenarios and saves on disk. Broken files are listed with an explanation.</summary>
internal sealed class Library(string scenarios, string saves)
{
    private readonly string _saves = Path.GetFullPath(saves), _autosaves = Path.Combine(Path.GetFullPath(saves), "autosaves");
    /// <summary>How many autosaves are kept. The oldest go first.</summary>
    public const int AutosaveLimit = 20;
    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "con", "prn", "aux", "nul", "com1", "com2", "com3", "com4", "com5", "com6", "com7", "com8", "com9",
        "lpt1", "lpt2", "lpt3", "lpt4", "lpt5", "lpt6", "lpt7", "lpt8", "lpt9",
    };

    /// <summary>Why the saves could not be listed the last time they were asked for, or null.</summary>
    public string? SavesProblem { get; private set; }

    /// <summary>
    /// The scenarios inside the program and those in the scenarios folder, oldest starting date first,
    /// so eras read in order. A file in the folder replaces a built-in scenario of the same file name.
    /// </summary>
    public List<ScenarioEntry> Scenarios()
    {
        var sources = BuiltIn.Scenarios.ToDictionary(n => n, n => (Func<string>)(() => BuiltIn.Scenario(n)), StringComparer.OrdinalIgnoreCase);
        foreach (string path in Files(scenarios, "*.json")) sources[Path.GetFileName(path)] = () => File.ReadAllText(path);
        return sources.Select(s =>
        {
            try
            {
                return new ScenarioEntry(s.Key, ScenarioLoader.Parse(s.Value()), "");
            }
            catch (Exception e) when (e is ScenarioException or IOException or UnauthorizedAccessException)
            {
                return new ScenarioEntry(s.Key, null, e.Message);
            }
        }).OrderBy(e => e.Scenario is null).ThenBy(e => e.Scenario?.Start).ThenBy(e => e.Name, StringComparer.Ordinal).ToList();
    }

    /// <summary>Newest first. A folder that cannot be read counts as empty and sets <see cref="SavesProblem"/>.</summary>
    public List<SaveEntry> Saves()
    {
        SavesProblem = null;
        return Files(_saves, "*" + SaveFile.Extension, Report).Concat(Files(_autosaves, "*" + SaveFile.Extension, Report))
            .Select(Describe).OrderByDescending(e => e.Saved).ThenBy(e => e.Name, StringComparer.Ordinal).ToList();
        void Report(string problem) => SavesProblem = $"The saves folder could not be read. {problem}";
    }

    public SaveEntry Describe(string path)
    {
        path = Path.GetFullPath(path);
        // Judged by the folder's name, because one folder can be reached by several paths.
        bool automatic = "autosaves".Equals(Path.GetFileName(Path.GetDirectoryName(path)), StringComparison.OrdinalIgnoreCase) && Path.GetDirectoryName(path) != _saves;
        var saved = File.GetLastWriteTime(path);
        string name = automatic ? $"Autosave, {saved.ToString("d MMM HH:mm", CultureInfo.InvariantCulture)}" : Path.GetFileNameWithoutExtension(path);
        try
        {
            var summary = SaveFile.ReadSummary(path);
            return new SaveEntry(path, name, automatic, saved, summary, summary.Usable ? "" : "Made with different simulation rules.");
        }
        catch (Exception e) when (e is SaveException or IOException or UnauthorizedAccessException)
        {
            return new SaveEntry(path, name, automatic, saved, null, e.Message);
        }
    }

    public string PathFor(string name) => Path.Combine(_saves, FileName(name) + SaveFile.Extension);

    /// <summary>
    /// An autosave file for one session. Sessions never share one, so starting something new cannot
    /// replace the only copy of something old.
    /// </summary>
    public string NewAutosavePath() => Path.Combine(_autosaves, $"{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..6]}{SaveFile.Extension}");

    /// <summary>Removes the oldest autosaves beyond the limit, but never one that is in use.</summary>
    public void PruneAutosaves(params string?[] inUse)
    {
        // Every autosave has a name of its own, whichever path leads to it.
        var names = inUse.Select(p => Path.GetFileName(p)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (string old in Files(_autosaves, "*" + SaveFile.Extension).OrderByDescending(File.GetLastWriteTimeUtc).Skip(AutosaveLimit)
                .Where(f => !names.Contains(Path.GetFileName(f)))) File.Delete(old);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Too many autosaves is not a reason to say that saving failed.
            Log.Warn($"An old autosave could not be removed: {e.Message}");
        }
    }

    /// <summary>Turns any title into a name that Windows, macOS and Linux all accept.</summary>
    public static string FileName(string title)
    {
        var safe = new string(title.Select(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_' or '\'' or ',' or '(' or ')' ? c : '_').ToArray()).Trim();
        if (safe.Length > 60) safe = safe[..60].TrimEnd();
        return safe.Length == 0 ? "Untitled" : Reserved.Contains(safe) ? safe + "_" : safe;
    }

    private static string[] Files(string folder, string pattern, Action<string>? report = null)
    {
        try
        {
            return Directory.Exists(folder) ? Directory.GetFiles(folder, pattern) : [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"A folder could not be listed: {e.Message}");
            report?.Invoke(e.Message);
            return [];
        }
    }
}
