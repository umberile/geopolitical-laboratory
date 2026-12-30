using GeoLab.Simulation.Scenario;
using GeoLab.Simulation.Timelines;

namespace GeoLab.Game.Tests;

/// <summary>Every way the player's work could be lost while saving, opening and leaving.</summary>
public sealed class SaveKeeperTests : IDisposable
{
    private static readonly ScenarioFile Scenario = ScenarioLoader.LoadFile(Path.Combine(AppContext.BaseDirectory, "scenarios", "test-theater.json"));
    private readonly string _root = Path.Combine(AppContext.BaseDirectory, "keeper-" + Guid.NewGuid().ToString("N"));
    private readonly Library _library;

    public SaveKeeperTests() => _library = new Library(_root, _root);

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, true);
        else if (File.Exists(_root)) File.Delete(_root);
    }

    private static Experiment Run(ulong seed, int hours)
    {
        var e = new Experiment(Scenario, seed);
        for (int i = 0; i < hours; i++) e.Step();
        return e;
    }

    private string Put(string file, Experiment e)
    {
        string path = Path.Combine(_root, file);
        SaveFile.Write(path, e);
        return path;
    }

    private (Experiment, SaveKeeper) Open(string path)
    {
        var e = SaveFile.Read(path);
        return (e, new SaveKeeper(_library, e, _library.Describe(path)));
    }

    private int Autosaves => _library.Saves().Count(s => s.Automatic);

    [Fact]
    public void ASimulationWithNothingInItIsNotSaved()
    {
        var keeper = new SaveKeeper(_library, new Experiment(Scenario, 1), null);
        keeper.Autosave();
        Assert.Empty(_library.Saves());
    }

    [Fact]
    public void RewindingDoesNotHideUnsavedWork()
    {
        var e = new Experiment(Scenario, 1);
        var keeper = new SaveKeeper(_library, e, null);
        for (int i = 0; i < 40; i++) e.Step();
        e.GoTo(0);
        keeper.Autosave();
        Assert.Equal(40, SaveFile.Read(_library.Saves().Single().Path).Current.End);
    }

    [Fact]
    public void OneSessionReusesItsAutosaveAndAnotherLeavesItAlone()
    {
        var first = Run(1, 0);
        var keeper = new SaveKeeper(_library, first, null);
        for (int i = 0; i < 3; i++)
        {
            first.Step();
            keeper.Autosave();
        }
        Assert.Equal(1, Autosaves);
        var second = Run(2, 0);
        var other = new SaveKeeper(_library, second, null);
        second.Step();
        other.Autosave();
        Assert.Equal([1UL, 2UL], _library.Saves().Select(s => SaveFile.Read(s.Path).Current.Seed).Order());
    }

    /// <summary>Making room must not remove the very save the player is about to open.</summary>
    [Fact]
    public void TheSaveBeingOpenedIsNeverClearedAway()
    {
        var old = Run(9, 5);
        var paths = Enumerable.Range(0, Library.AutosaveLimit).Select(i =>
        {
            string path = Put($"autosaves/old{i:00}.geolab", old);
            File.SetLastWriteTimeUtc(path, new DateTime(2020, 1, 1).AddDays(i));
            return path;
        }).ToList();
        var e = new Experiment(Scenario, 1);
        var keeper = new SaveKeeper(_library, e, null);
        e.Step();
        keeper.Autosave(opening: paths[0]);
        Assert.True(File.Exists(paths[0]));

        var (opened, next) = Open(paths[0]);
        opened.Step();
        next.Autosave();
        Assert.True(File.Exists(paths[0]));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WorkIsSavedAgainWhenItsFileWasDeleted(bool named)
    {
        var e = new Experiment(Scenario, 1);
        var keeper = new SaveKeeper(_library, e, null);
        e.Step();
        if (named) keeper.Save("test");
        else keeper.Autosave();
        Assert.True(keeper.Safe);
        File.Delete(_library.Saves().Single().Path);
        Assert.False(keeper.Safe);
        keeper.Autosave();
        Assert.Equal(1, Autosaves);
    }

    [Fact]
    public void AnOpenedSaveIsSavedAgainWhenItsFileWasDeleted()
    {
        string path = Put("a.geolab", Run(1, 5));
        var (_, keeper) = Open(path);
        keeper.Autosave();
        Assert.Equal(0, Autosaves);
        File.Delete(path);
        keeper.Autosave();
        Assert.Equal(1, Autosaves);
    }

    [Fact]
    public void QuickSaveUpdatesTheOpenedFileWhateverItIsCalled()
    {
        string mine = Put("war v1.2.geolab", Run(1, 5)), other = Put("war v1_2.geolab", Run(2, 9));
        var (e, keeper) = Open(mine);
        e.Step();
        Assert.False(keeper.WouldReplace("war v1.2"));
        Assert.True(keeper.WouldReplace("war v1_2"));
        Assert.Equal("war v1.2", keeper.SaveOwned());
        Assert.Equal(6, SaveFile.Read(mine).Current.End);
        Assert.Equal(9, SaveFile.Read(other).Current.End);
        Assert.Equal("war v1.2", keeper.Save("war v1.2"));
        Assert.Equal(2, _library.Saves().Count);
    }

    [Fact]
    public void QuickSaveNeverGuessesAName()
    {
        var keeper = new SaveKeeper(_library, Run(1, 5), null);
        Assert.Null(keeper.SaveOwned());
        Assert.Empty(_library.Saves());
        string automatic = Put("autosaves/x.geolab", Run(1, 5));
        Assert.Null(Open(automatic).Item2.SaveOwned());
    }

    [Fact]
    public void NamesThatDifferOnlyInCaseAreAskedAbout()
    {
        string mine = Put("My war.geolab", Run(1, 5));
        Put("my war.geolab", Run(2, 9));
        var (_, keeper) = Open(mine);
        Assert.True(keeper.WouldReplace("my war"));
        Assert.False(keeper.WouldReplace("My war"));
    }

    [Fact]
    public void ANewSimulationAsksOnlyAboutNamesThatAreTaken()
    {
        Put("taken.geolab", Run(2, 9));
        var keeper = new SaveKeeper(_library, Run(1, 5), null);
        Assert.True(keeper.WouldReplace("taken"));
        Assert.True(keeper.WouldReplace(" taken "));
        Assert.False(keeper.WouldReplace("free"));
    }

    [Fact]
    public void SavingUnderANameMakesThatSaveItsOwn()
    {
        var e = Run(1, 5);
        var keeper = new SaveKeeper(_library, e, null);
        Assert.Equal("first", keeper.Save("first"));
        Assert.Equal("second", keeper.Save(" second "));
        e.Step();
        Assert.Equal("second", keeper.SaveOwned());
        Assert.False(keeper.WouldReplace(" second "));
        Assert.Equal(5, SaveFile.Read(_library.PathFor("first")).Current.End);
        Assert.Equal(6, SaveFile.Read(_library.PathFor("second")).Current.End);
    }

    [Fact]
    public void ARescueTouchesNothingElse()
    {
        var e = new Experiment(Scenario, 1);
        var keeper = new SaveKeeper(_library, e, null);
        e.Step();
        keeper.Save("mine");
        e.Step();
        keeper.Autosave();
        e.Step();
        var before = _library.Saves().ToDictionary(s => s.Path, s => File.ReadAllBytes(s.Path));
        string rescued = keeper.Rescue();
        Assert.Equal(3, SaveFile.Read(rescued).Current.End);
        Assert.DoesNotContain(rescued, before.Keys);
        Assert.Contains(DateTime.Now.Year.ToString(System.Globalization.CultureInfo.InvariantCulture), Path.GetFileName(rescued));
        foreach (var (path, bytes) in before) Assert.Equal(bytes, File.ReadAllBytes(path));
    }

    [Fact]
    public void AutosavingKeepsTheNewestAndItsOwn()
    {
        var old = Run(9, 5);
        // Dated in the future, so that this session's own autosave is the oldest of all.
        for (int i = 0; i < Library.AutosaveLimit + 5; i++) File.SetLastWriteTimeUtc(Put($"autosaves/old{i:00}.geolab", old), DateTime.UtcNow.AddDays(i + 1));
        var e = new Experiment(Scenario, 1);
        var keeper = new SaveKeeper(_library, e, null);
        e.Step();
        keeper.Autosave();
        var left = _library.Saves();
        Assert.Equal(Library.AutosaveLimit + 1, left.Count);
        Assert.Contains(left, s => SaveFile.Read(s.Path).Current.Seed == 1);
        Assert.False(File.Exists(Path.Combine(_root, "autosaves", "old04.geolab")));
        Assert.True(File.Exists(Path.Combine(_root, "autosaves", "old05.geolab")));
    }

    /// <summary>Going back to an earlier autosave must not replace it with what is being left.</summary>
    [Fact]
    public void OpeningTheSessionsOwnAutosaveLeavesItAsItWas()
    {
        var e = new Experiment(Scenario, 1);
        var keeper = new SaveKeeper(_library, e, null);
        e.Step();
        var branch = e.Branch();
        keeper.Autosave();
        string path = _library.Saves().Single().Path;
        e.Open(e.Timelines[0]);
        e.Delete(branch);
        keeper.Autosave(opening: path);
        Assert.Equal(2, SaveFile.Read(path).Timelines.Count);
        Assert.Equal([1, 2], _library.Saves().Select(s => s.Summary!.Timelines).Order());
    }

    [Fact]
    public void AnAutosaveIsRecognizedWhicheverPathLeadsToIt()
    {
        string path = Put("autosaves/x.geolab", Run(1, 5));
        string link = _root + "-link";
        try
        {
            Directory.CreateSymbolicLink(link, _root);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return; // Windows allows this only with extra rights.
        }
        try
        {
            string other = Path.Combine(link, "autosaves", "x.geolab");
            Assert.True(_library.Describe(other).Automatic);
            for (int i = 0; i < Library.AutosaveLimit; i++) Put($"autosaves/new{i}.geolab", Run(1, 1));
            File.SetLastWriteTimeUtc(path, new DateTime(2020, 1, 1));
            _library.PruneAutosaves(other);
            Assert.True(File.Exists(path));
            _library.PruneAutosaves();
            Assert.False(File.Exists(path));
        }
        finally
        {
            Directory.Delete(link);
        }
    }

    [Fact]
    public void ADoubleClickCannotAgreeToAWarning()
    {
        long now = 5000;
        var consent = new Consent(() => now);
        Assert.False(consent.Give("quit"));
        now += 150;
        Assert.False(consent.Give("quit"));
        Assert.Equal("quit", consent.Asked);
        now += Consent.ReadingTime;
        Assert.False(consent.Give("open")); // Agreeing to one thing is not agreeing to another.
        now += Consent.ReadingTime;
        Assert.False(consent.Give("quit"));
        now += Consent.ReadingTime;
        Assert.True(consent.Give("quit"));
        consent.Clear();
        Assert.False(consent.Give("quit"));
    }

    [Fact]
    public void AFailedWriteOverAnExistingSaveDoesNotCountAsSaved()
    {
        var e = Run(1, 5);
        var keeper = new SaveKeeper(_library, e, null);
        keeper.Save("mine");
        e.Step();
        string path = _library.PathFor("mine");
        File.Delete(path);
        Directory.CreateDirectory(Path.Combine(path, "in the way")); // Cannot be replaced by a file.
        Assert.True(Record.Exception(() => keeper.SaveOwned()) is IOException or UnauthorizedAccessException);
        Directory.Delete(path, true);
        File.WriteAllText(path, "an older version");
        Assert.False(keeper.Safe);
        keeper.Autosave();
        Assert.Equal(1, Autosaves);
    }

    [Fact]
    public void AFailedWriteLeavesTheWorkMarkedUnsaved()
    {
        var e = new Experiment(Scenario, 1);
        var keeper = new SaveKeeper(_library, e, null);
        e.Step();
        File.WriteAllText(_root, "not a folder");
        Assert.ThrowsAny<IOException>(() => keeper.Autosave());
        Assert.False(keeper.Safe);
        File.Delete(_root);
        keeper.Autosave();
        Assert.True(keeper.Safe);
    }
}
