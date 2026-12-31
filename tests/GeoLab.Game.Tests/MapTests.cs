using System.Numerics;
using GeoLab.Engine.Graphics;
using GeoLab.Simulation;
using GeoLab.Simulation.Scenario;

namespace GeoLab.Game.Tests;

/// <summary>How armies find room on the map, and how the land behind them is kept.</summary>
public class MapTests
{
    private static Marker Army(int country, int member, float x, float y) => new() { Country = country, Members = [member], Anchor = new(x, y), Radius = 15 };

    [Fact]
    public void ArmiesStandApartAndNeverOnForbiddenLand()
    {
        // Two armies face each other across a line at zero, each with a comrade in the same place.
        List<Marker> marks = [Army(0, 0, -4, 0), Army(0, 1, -4, 0), Army(1, 2, 4, 0), Army(1, 3, 4, 0)];
        bool Allowed(Marker m, Vector2 at) => m.Country == 0 ? at.X < 0 : at.X > 0;
        new Crowd().Settle(marks, [], Allowed);
        Assert.All(marks, m => Assert.True(Allowed(m, m.At)));
        Assert.All(marks, m => Assert.InRange(Vector2.Distance(m.At, m.Anchor), 0, 15 * 1.9f + 0.01f));
        foreach (var country in marks.GroupBy(m => m.Country)) Assert.True(Vector2.Distance(country.First().At, country.Last().At) > 20);
    }

    [Fact]
    public void ArmiesStayWhereTheyWereWhileNothingMoves()
    {
        var random = new Random(4);
        var places = Enumerable.Range(0, 40).Select(_ => new Vector2(random.Next(300), random.Next(200))).ToArray();
        var crowd = new Crowd();
        List<Marker> Settled(float nudge)
        {
            var marks = crowd.Join(places.Select((p, i) => Army(i % 4, i, p.X + nudge * (i % 3 - 1), p.Y)), 30);
            crowd.Settle(marks, [new Rect(100, 80, 90, 18)], (_, _) => true);
            return marks;
        }
        for (int i = 0; i < 10; i++) Settled(0);
        var before = Settled(0).ToDictionary(m => string.Join(' ', m.Members.Order()), m => m.At);
        var after = Settled(1).ToDictionary(m => string.Join(' ', m.Members.Order()), m => m.At);
        Assert.Equal(before.Keys.Order(), after.Keys.Order());
        Assert.All(after, m => Assert.InRange(Vector2.Distance(m.Value, before[m.Key]), 0, 5));
    }

    [Fact]
    public async Task ScenariosOnTheSameMapShareTheirLandscape()
    {
        var peace = new Simulator(ScenarioLoader.Parse(BuiltIn.Scenario("1985-peace.json")), 1).World;
        var war = new Simulator(ScenarioLoader.Parse(BuiltIn.Scenario("1985-war.json")), 1).World;
        var other = new Simulator(ScenarioLoader.Parse(BuiltIn.Scenario("test-theater.json")), 1).World;
        Assert.Equal(Landscape.Fingerprint(peace), Landscape.Fingerprint(war));
        Assert.NotEqual(Landscape.Fingerprint(peace), Landscape.Fingerprint(other));
        var painted = await Landscape.For(other);
        Assert.Same(painted, await Landscape.For(other));
    }

    /// <summary>On the real map of a war, where room is short.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(4)]
    public async Task NothingOnTheMapMovesWithoutAReason(float closer)
    {
        var simulator = new Simulator(ScenarioLoader.Parse(BuiltIn.Scenario("1985-war.json")), 1);
        var w = simulator.World;
        var map = new MapView(w, await Landscape.For(w), new Font(BuiltIn.Font("IBMPlexSansCondensed-Regular.ttf")), new Font(BuiltIn.Font("IBMPlexSansCondensed-SemiBold.ttf")));
        map.Camera.Viewport = new Rect(340, 70, 740, 740);
        map.Camera.Bounds = map.Bounds;
        map.Camera.Fit(0.94f);
        map.Camera.ZoomAt(map.Camera.Viewport.Center, closer);
        map.Camera.Update(1000);
        simulator.Run(300);
        string State(Marker m) => string.Join(' ', m.Members.Order().Select(f => m.Country < 0 ? f.ToString() : $"{f} {w.Formations[f].Location} {w.Formations[f].NextRegion} {w.Formations[f].ProgressMeters}"));
        Dictionary<string, Vector2> Places() => map.Rearranged().ToDictionary(m => $"{m.Country < 0}: {State(m)}", m => m.At);

        int same = 0, moved = 0;
        for (int hour = 0; hour < 24; hour++)
        {
            var before = Places();
            for (int i = 0; i < 3; i++) Assert.Equal(before, Places());
            simulator.Step();
            foreach (var (key, at) in Places())
            {
                if (!before.TryGetValue(key, out var was)) continue;
                same++;
                if (Vector2.Distance(at, was) > 3) moved++;
            }
        }
        Assert.True(same > 200, $"Only {same} marks to compare.");
        Assert.True(moved < same * 0.04f, $"{moved} of {same} marks moved although their armies did not.");
    }
}
