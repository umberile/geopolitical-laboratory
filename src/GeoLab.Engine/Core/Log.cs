namespace GeoLab.Engine.Core;

/// <summary>Writes to the console and, once opened, to a file beside the game.</summary>
public static class Log
{
    private static StreamWriter? _file;

    /// <summary>Where the log is, or null if no file could be opened.</summary>
    public static string? FilePath { get; private set; }

    public static void Open(string path)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            _file = new StreamWriter(path, append: false) { AutoFlush = true };
            FilePath = path;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Warn($"No log file: {e.Message}");
        }
    }

    public static void Info(string message) => Write("info", message);
    public static void Warn(string message) => Write("warn", message);
    public static void Error(string message) => Write("error", message);

    private static void Write(string level, string message)
    {
        string line = $"{DateTime.Now:HH:mm:ss.fff} {level,-5} {message}";
        Console.Error.WriteLine(line);
        _file?.WriteLine(line);
    }
}
