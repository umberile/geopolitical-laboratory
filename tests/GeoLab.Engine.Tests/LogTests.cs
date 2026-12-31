using GeoLab.Engine.Core;

namespace GeoLab.Engine.Tests;

public sealed class LogTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("geolab-log-").FullName;

    public void Dispose()
    {
        Log.Close();
        Directory.Delete(_folder, recursive: true);
    }

    private static string Read(string path)
    {
        using var file = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
        return file.ReadToEnd();
    }

    [Fact]
    public void TheLogTellsACrashFromANormalEnd()
    {
        string path = Path.Combine(_folder, "game.txt"), previous = Path.Combine(_folder, "game (previous).txt");
        Log.Open("game", _folder);
        Log.Info("First run.");
        Assert.Contains("First run.", Read(path)); // On disk at once, not only at the end.
        Log.Close();

        Log.Open("game", _folder);
        Assert.Contains("First run.", Read(previous));
        Assert.DoesNotContain("without closing normally", Read(path));
        Log.Info("Second run.");

        // The second run never closes, as after a crash.
        string crashed = Read(path);
        Log.Close();
        File.WriteAllText(path, crashed);
        Log.Open("game", _folder);
        Assert.Contains("without closing normally", Read(path));
        Assert.Contains("Second run.", Read(previous));
    }

    [Fact]
    public void AFolderThatCannotBeUsedIsPassedOver()
    {
        string blocked = Path.Combine(_folder, "file"), open = Path.Combine(_folder, "open");
        File.WriteAllText(blocked, "");
        Log.Open("game", blocked, open);
        Assert.Equal(Path.Combine(open, "game.txt"), Log.FilePath);
    }

    [Fact]
    public void PrivateTextIsNeverWritten()
    {
        Log.Hide(@"C:\Users\Somebody Private", "(user folder)");
        Log.Open("game", _folder);
        Log.Error(@"Could not read c:\users\somebody private\Games\save.geolab");
        string text = Read(Log.FilePath!);
        Assert.Contains(@"(user folder)\Games\save.geolab", text);
        Assert.DoesNotContain("somebody", text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void FramesAreSummedUpOnceAMinute()
    {
        var log = new FrameLog();
        for (int i = 0; i < 3599; i++) Assert.Null(log.Add(16, 4));
        Assert.False(log.Due);
        Assert.Contains("3000 ms", log.Add(3000, 2900));
        Assert.True(log.Due);
        string text = log.Take();
        Assert.Contains("3600 frames in 61 s", text);
        Assert.Contains("middle 16.0 ms", text);
        Assert.Contains("worst 3000 ms, 1 over 50 ms", text);
        Assert.False(log.Due);
        for (int i = 0; i < 5; i++) Assert.NotNull(log.Add(300, 300));
        Assert.Null(log.Add(300, 300));
    }
}
