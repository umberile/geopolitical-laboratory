using System.IO.Compression;
using System.Security.Cryptography;
using GeoLab.Simulation.Core;
using GeoLab.Simulation.Events;
using GeoLab.Simulation.Scenario;

namespace GeoLab.Simulation.Timelines;

/// <summary>A save that cannot be opened, explained for the player.</summary>
public sealed class SaveException(string message, Exception? cause = null) : Exception(message, cause);

/// <summary>What can be read from a save without opening it.</summary>
public sealed record SaveSummary(string Scenario, string Date, string Timeline, int Timelines, int SimulationVersion)
{
    public bool Usable => SimulationVersion == Simulator.Version;
}

/// <summary>
/// Writes and reads whole experiments. A save contains its scenario, so it still opens when the
/// scenario file has changed. Layout: a marker, the format version, a summary, a SHA-256 checksum
/// and a compressed body.
/// </summary>
public static class SaveFile
{
    public const string Extension = ".geolab";
    public const int Format = 1;
    private const int LargestBody = 1 << 30;
    private static readonly byte[] Marker = "GEOLAB\r\n"u8.ToArray();

    /// <summary>Replaces the file only once the new one is complete, so a crash cannot spoil an old save.</summary>
    public static void Write(string path, Experiment experiment)
    {
        byte[] bytes = Encode(experiment);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        // A name of its own, so that two running copies of the game cannot disturb each other.
        string unfinished = $"{path}.{Guid.NewGuid():N}.part";
        try
        {
            using (var file = new FileStream(unfinished, FileMode.Create, FileAccess.Write))
            {
                file.Write(bytes);
                file.Flush(flushToDisk: true);
            }
            File.Move(unfinished, path, overwrite: true);
        }
        catch
        {
            try
            {
                File.Delete(unfinished);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // The first problem is the one worth reporting.
            }
            throw;
        }
    }

    public static Experiment Read(string path) => Decode(File.ReadAllBytes(path));

    public static SaveSummary ReadSummary(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        // The summary is near the start, and its names are kept short.
        byte[] start = new byte[Math.Min(file.Length, 8192)];
        file.ReadExactly(start);
        return Guard(() => ReadHeader(new ReadStream(Unmarked(start))));
    }

    public static byte[] Encode(Experiment e)
    {
        var body = new WriteStream();
        body.Text(ScenarioLoader.Serialize(e.Scenario));

        // Branches share most of their past, so shared events and checkpoints are stored once.
        var events = new Pool<SimEvent>(e.Timelines.SelectMany(t => t.History));
        var checkpoints = new Pool<Checkpoint>(e.Timelines.SelectMany(t => t.Saved));
        body.Length(events.Items.Count);
        foreach (var item in events.Items) PassEvent(item, body);
        body.Length(checkpoints.Items.Count);
        foreach (var c in checkpoints.Items)
        {
            body.Number(c.Tick);
            body.Number((long)c.Hash);
            body.Int(c.Events);
            body.Int(c.Interventions);
            body.Bytes(c.State);
        }

        body.Int(e.NextId);
        body.Length(e.Timelines.Count);
        foreach (var t in e.Timelines)
        {
            body.Int(t.Id);
            body.Text(t.Name);
            body.Number((long)t.Seed);
            body.Int(t.Parent);
            body.Number(t.BranchTick);
            body.Number(t.End);
            body.Int(t.Interval);
            body.Length(t.Log.Count);
            foreach (var i in t.Log)
            {
                body.Number(i.Tick);
                body.Text(i.Kind);
                body.Text(i.Target);
                body.Text(i.Field);
                body.Number(i.Value);
            }
            body.Numbers([.. t.History.Select(events.IndexOf)]);
            body.Numbers([.. t.Saved.Select(checkpoints.IndexOf)]);
        }
        body.Int(e.Current.Id);
        body.Number(e.Tick);

        byte[] raw = body.ToArray();
        var packed = new MemoryStream();
        using (var zip = new BrotliStream(packed, CompressionLevel.Fastest, leaveOpen: true)) zip.Write(raw);

        var file = new WriteStream();
        file.Int(Format);
        file.Int(Simulator.Version);
        file.Text(e.Scenario.Name.Length <= 200 ? e.Scenario.Name : e.Scenario.Name[..200]);
        file.Text(e.Simulator.World.Now.ToDisplay());
        file.Text(e.Current.Name);
        file.Int(e.Timelines.Count);
        file.Bytes(SHA256.HashData(raw));
        file.Bytes(packed.ToArray());
        return [.. Marker, .. file.ToArray()];
    }

    public static Experiment Decode(byte[] bytes) => Guard(() =>
    {
        var file = new ReadStream(Unmarked(bytes));
        var summary = ReadHeader(file);
        if (!summary.Usable)
        {
            throw new SaveException($"This save was made with version {summary.SimulationVersion} of the simulation, and this is version {Simulator.Version}. The rules have changed, so it would not continue the same way.");
        }
        byte[] checksum = file.Bytes(), raw = Unpack(file.Bytes());
        if (!checksum.AsSpan().SequenceEqual(SHA256.HashData(raw))) throw new SaveException("This save is damaged.");
        return DecodeBody(new ReadStream(raw));
    });

    private static Experiment DecodeBody(ReadStream s)
    {
        var scenario = ScenarioLoader.Parse(s.Text(""));
        var events = new List<SimEvent>();
        for (int n = s.Length(0); events.Count < n;) events.Add(PassEvent(null, s));
        var checkpoints = new List<Checkpoint>();
        for (int n = s.Length(0); checkpoints.Count < n;) checkpoints.Add(new Checkpoint(s.Number(0), (ulong)s.Number(0), s.Int(0), s.Int(0), s.Bytes()));

        int nextId = s.Int(0);
        var timelines = new List<Timeline>();
        for (int n = s.Length(0); timelines.Count < n;)
        {
            int id = s.Int(0);
            string name = s.Text("");
            var t = new Timeline(id, name, (ulong)s.Number(0), s.Int(0), s.Number(0)) { End = s.Number(0), Interval = s.Int(0) };
            for (int log = s.Length(0); t.Log.Count < log;) t.Log.Add(new Intervention(s.Number(0), s.Text(""), s.Text(""), s.Text(""), s.Number(0)));
            t.History.AddRange(s.Indices([], events.Count).Select(i => events[i]));
            t.Saved.AddRange(s.Indices([], checkpoints.Count).Select(i => checkpoints[i]));
            timelines.Add(Sound(t) && id >= 0 && id < nextId && timelines.TrueForAll(o => o.Id != id) ? t : throw new InvalidDataException("A timeline in the save is inconsistent."));
        }
        int current = s.Int(0);
        long tick = s.Number(0);
        if (timelines.Find(t => t.Id == current) is not { } open || tick < 0 || tick > open.End) throw new InvalidDataException("The save points at an hour that does not exist.");
        return Experiment.Reopen(scenario, timelines, nextId, current, tick);
    }

    /// <summary>
    /// A checksum shows that a file is undamaged, not that it is sensible. Without this, a made-up
    /// save could ask for an endless simulation.
    /// </summary>
    private static bool Sound(Timeline t)
    {
        if (t.Interval is < 1 or > 1 << 18 || t.Saved.Count == 0 || t.Saved[0].Tick != 0) return false;
        if (t.End < t.Saved[^1].Tick || t.End - t.Saved[^1].Tick > t.Interval) return false;
        for (int i = 0; i < t.Saved.Count; i++)
        {
            var c = t.Saved[i];
            if (i > 0 && c.Tick <= t.Saved[i - 1].Tick || c.Events < 0 || c.Events > t.History.Count || c.Interventions < 0 || c.Interventions > t.Log.Count) return false;
        }
        for (int i = 0; i < t.Log.Count; i++) if (t.Log[i].Tick < (i > 0 ? t.Log[i - 1].Tick : 0) || t.Log[i].Tick > t.End) return false;
        for (int i = 0; i < t.History.Count; i++) if (t.History[i].Id != i) return false;
        return true;
    }

    private static SaveSummary ReadHeader(ReadStream s)
    {
        int format = s.Int(0);
        if (format != Format) throw new SaveException($"This save uses format {format}, and this build reads format {Format}.");
        int version = s.Int(0);
        return new SaveSummary(s.Text(""), s.Text(""), s.Text(""), s.Int(0), version);
    }

    private static byte[] Unmarked(byte[] bytes) =>
        bytes.AsSpan().StartsWith(Marker) ? bytes[Marker.Length..] : throw new SaveException("This is not a Geopolitical Laboratory save.");

    private static byte[] Unpack(byte[] packed)
    {
        using var zip = new BrotliStream(new MemoryStream(packed), CompressionMode.Decompress);
        var raw = new MemoryStream();
        var buffer = new byte[1 << 16];
        for (int n; (n = zip.Read(buffer)) > 0;)
        {
            if (raw.Length + n > LargestBody) throw new SaveException("This save is larger than any real one could be.");
            raw.Write(buffer, 0, n);
        }
        return raw.ToArray();
    }

    /// <summary>Turns everything a damaged file can cause into one kind of error.</summary>
    private static T Guard<T>(Func<T> read)
    {
        try
        {
            return read();
        }
        catch (Exception e) when (e is InvalidDataException or EndOfStreamException or FormatException or OverflowException
                                      or ArgumentException or ScenarioException or IndexOutOfRangeException
                                      or InvalidOperationException // Brotli reports damage this way.
                                      or OutOfMemoryException)
        {
            throw new SaveException("This save is damaged.", e);
        }
    }

    private static SimEvent PassEvent(SimEvent? e, StateStream s) => new()
    {
        Id = s.Int(e?.Id ?? 0),
        Tick = s.Number(e?.Tick ?? 0),
        Kind = s.Enum(e?.Kind ?? default),
        Importance = s.Int(e?.Importance ?? 0),
        Headline = s.Text(e?.Headline ?? ""),
        Countries = s.Numbers(e?.Countries ?? []),
        Regions = s.Numbers(e?.Regions ?? []),
        Formations = s.Numbers(e?.Formations ?? []),
        CausedBy = s.Numbers(e?.CausedBy ?? []),
        Causes = List(e?.Causes, s, c => new EventCause(s.Text(c?.Factor ?? ""), s.Text(c?.Detail ?? ""), s.Int(c?.Weight ?? 0))),
        Changes = List(e?.Changes, s, c => new StateChange(s.Text(c?.Entity ?? ""), s.Text(c?.Property ?? ""), s.Text(c?.From ?? ""), s.Text(c?.To ?? ""))),
    };

    private static List<T> List<T>(IReadOnlyList<T>? items, StateStream s, Func<T?, T> pass) where T : class
    {
        int count = s.Length(items?.Count ?? 0);
        var result = new List<T>();
        for (int i = 0; i < count; i++) result.Add(pass(items?[i]));
        return result;
    }

    /// <summary>Numbers each distinct object, so that shared ones are written once.</summary>
    private sealed class Pool<T> where T : class
    {
        private readonly Dictionary<T, int> _index = new(ReferenceEqualityComparer.Instance);
        public List<T> Items { get; } = [];

        public Pool(IEnumerable<T> items)
        {
            foreach (var item in items) if (_index.TryAdd(item, Items.Count)) Items.Add(item);
        }

        public int IndexOf(T item) => _index[item];
    }
}
