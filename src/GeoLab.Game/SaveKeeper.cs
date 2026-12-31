using System.Diagnostics;
using GeoLab.Engine.Core;
using GeoLab.Simulation.Timelines;

namespace GeoLab.Game;

/// <summary>
/// Knows where one simulation is stored and whether its newest state is on disk. Every rule that
/// protects the player's work is here, apart from the interface, so that it can be tested.
/// Methods that write throw <see cref="IOException"/> or <see cref="UnauthorizedAccessException"/>.
/// </summary>
internal sealed class SaveKeeper
{
    private readonly Library _library;
    private readonly Experiment _experiment;
    private readonly string? _source;
    private string _autosave;
    /// <summary>The newest revision written, and the file it is in. No file means there is nothing to lose yet.</summary>
    private long _safe;
    private string? _safeAt;

    public SaveKeeper(Library library, Experiment experiment, SaveEntry? source)
    {
        (_library, _experiment) = (library, experiment);
        _source = _safeAt = source is null ? null : Path.GetFullPath(source.Path);
        if (source is { Automatic: false }) Owned = _source;
        _autosave = library.NewAutosavePath();
        _safe = experiment.Revision;
    }

    /// <summary>The save this simulation was opened from or last saved to by the player. Never an autosave.</summary>
    public string? Owned { get; private set; }
    public string? OwnedName => Path.GetFileNameWithoutExtension(Owned);

    /// <summary>False as well when the file that held the work has since been deleted.</summary>
    public bool Safe => _experiment.Revision == _safe && (_safeAt is null || File.Exists(_safeAt));

    /// <summary>
    /// Writes the autosave if there is unsaved work. <paramref name="opening"/> is a save about to be
    /// opened, which must not be cleared away to make room.
    /// </summary>
    public void Autosave(string? opening = null)
    {
        if (Safe) return;
        // The player may be going back to this session's own autosave. Leave it as it is.
        if (opening == _autosave) _autosave = _library.NewAutosavePath();
        Write(_autosave);
        _library.PruneAutosaves(_autosave, _source, opening);
    }

    /// <summary>
    /// True if saving under this name would destroy a save that is not this simulation's own. Names
    /// that differ only in case count as different, which at worst asks once too often on Windows.
    /// </summary>
    public bool WouldReplace(string name) => PathFor(name) is var path && path != Owned && File.Exists(path);

    /// <summary>Saves under a name and makes that save this simulation's own. Returns the name used.</summary>
    public string Save(string name)
    {
        string path = PathFor(name);
        Write(path);
        Owned = path;
        return OwnedName!;
    }

    /// <summary>Updates this simulation's own save. Returns its name, or null if there is none.</summary>
    public string? SaveOwned()
    {
        if (Owned is null) return null;
        Write(Owned);
        return OwnedName;
    }

    /// <summary>Writes a separate recovery save, leaving every other file alone.</summary>
    public string Rescue()
    {
        string path = _library.PathFor($"Recovered {DateTime.Now:yyyy-MM-dd HH-mm-ss}");
        Write(path);
        return path;
    }

    /// <summary>A file renamed outside the game may have a name that the game itself would not choose.</summary>
    private string PathFor(string name) => Owned is not null && name.Trim() == OwnedName ? Owned : _library.PathFor(name);

    private void Write(string path)
    {
        long start = Stopwatch.GetTimestamp();
        SaveFile.Write(path, _experiment);
        Log.Info($"Wrote a save of {new FileInfo(path).Length / 1000:N0} KB in {Stopwatch.GetElapsedTime(start).TotalMilliseconds:F0} ms.");
        (_safe, _safeAt) = (_experiment.Revision, path);
    }
}
