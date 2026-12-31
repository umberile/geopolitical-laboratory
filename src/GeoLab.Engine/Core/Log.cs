using System.Globalization;

namespace GeoLab.Engine.Core;

/// <summary>
/// Writes to the console and, once opened, to a text file that a player can send to the developer. Every
/// line reaches the disk at once, so the file is useful even if the program is killed.
/// </summary>
public static class Log
{
    private const string Ended = "Closed normally";
    /// <summary>Something repeating without end must not fill the disk.</summary>
    private const long Limit = 4_000_000;

    private static readonly Lock Gate = new();
    private static readonly List<(string Private, string Shown)> Hidden = [];
    private static StreamWriter? _file;
    private static long _written;

    /// <summary>Where the log is, or null if no file could be opened.</summary>
    public static string? FilePath { get; private set; }

    /// <summary>
    /// Starts a new file in the first of these folders that can be written to. The log before it is kept
    /// under another name, and the new one says so if that run did not end properly.
    /// </summary>
    public static void Open(string name, params string[] folders)
    {
        foreach (string folder in folders)
        {
            string path = Path.Combine(folder, name + ".txt"), previous = Path.Combine(folder, name + " (previous).txt");
            try
            {
                Directory.CreateDirectory(folder);
                bool crashed = File.Exists(path) && !EndedNormally(path);
                if (File.Exists(path)) File.Move(path, previous, overwrite: true);
                _file = new StreamWriter(path, append: false) { AutoFlush = true };
                _written = 0;
                FilePath = path;
                if (crashed) Warn($"The run before this one stopped without closing normally. Its log is in \"{Path.GetFileName(previous)}\", so please send both.");
                return;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Warn($"No log file in {folder}: {e.Message}");
            }
        }
    }

    /// <summary>Records a normal end, so that the next run can tell it from a crash.</summary>
    public static void Close(string message = "")
    {
        lock (Gate)
        {
            Info($"{Ended}. {message}".TrimEnd());
            _file?.Dispose();
            _file = null;
            FilePath = null;
        }
    }

    /// <summary>Replaces something private, such as a user's folder, wherever it would be written.</summary>
    public static void Hide(string text, string shown)
    {
        if (text.Length < 3) return;
        lock (Gate) Hidden.Add((text, shown));
    }

    public static void Info(string message) => Write("info", message);
    public static void Warn(string message) => Write("warn", message);
    public static void Error(string message) => Write("error", message);

    private static void Write(string level, string message)
    {
        lock (Gate)
        {
            foreach (var (text, shown) in Hidden) message = message.Replace(text, shown, StringComparison.OrdinalIgnoreCase);
            string line = $"{DateTime.Now.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture)} {level,-5} {message}";
            Console.Error.WriteLine(line);
            if (_file is null || _written > Limit) return;
            _written += line.Length;
            try
            {
                _file.WriteLine(_written > Limit ? "The log is full. Nothing more is written." : line);
            }
            catch (IOException)
            {
                _file = null; // A full disk must not stop the game.
            }
        }
    }

    private static bool EndedNormally(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        file.Seek(-Math.Min(file.Length, 2000), SeekOrigin.End);
        return new StreamReader(file).ReadToEnd().Contains(Ended, StringComparison.Ordinal);
    }
}
