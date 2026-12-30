using System.Globalization;
using GeoLab.Engine.Core;
using GeoLab.Simulation.Scenario;
using GeoLab.Simulation.Timelines;

namespace GeoLab.Game;

/// <summary>A scenario that can be started, or the reason it cannot.</summary>
internal sealed record ScenarioEntry(string Path, ScenarioFile? Scenario, string Problem);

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

    /// <summary>Oldest starting date first, so eras read in order.</summary>
    public List<ScenarioEntry> Scenarios() => Files(scenarios, "*.json").Select(path =>
    {
        try
        {
            return new ScenarioEntry(path, ScenarioLoader.LoadFile(path), "");
        }
        catch (Exception e) when (e is ScenarioException or IOException or UnauthorizedAccessException)
        {
            return new ScenarioEntry(path, null, e.Message);
        }
    }).OrderBy(e => e.Scenario is null).ThenBy(e => e.Scenario?.Start).ThenBy(e => e.Path, StringComparer.Ordinal).ToList();

    /// <summary>Newest first.</summary>
    public List<SaveEntry> Saves() => Files(_saves, "*" + SaveFile.Extension).Concat(Files(_autosaves, "*" + SaveFile.Extension))
        .Select(Describe).OrderByDescending(e => e.Saved).ThenBy(e => e.Name, StringComparer.Ordinal).ToList();

    public SaveEntry Describe(string path)
    {
        path = Path.GetFullPath(path);
        bool automatic = Path.GetDirectoryName(path) == _autosaves;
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
        try
        {
            foreach (string old in Files(_autosaves, "*" + SaveFile.Extension).OrderByDescending(File.GetLastWriteTimeUtc).Skip(AutosaveLimit).Where(f => !inUse.Contains(f))) File.Delete(old);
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

    private static IEnumerable<string> Files(string folder, string pattern) => Directory.Exists(folder) ? Directory.GetFiles(folder, pattern) : [];
}
