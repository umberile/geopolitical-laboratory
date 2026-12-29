using GeoLab.Simulation.Model;
using GeoLab.Simulation.Scenario;

namespace GeoLab.Simulation.Tests;

internal static class TestWorlds
{
    public static ScenarioFile Theater { get; } =
        ScenarioLoader.LoadFile(Path.Combine(AppContext.BaseDirectory, "scenarios", "test-theater.json"));

    /// <summary>
    /// Four regions in a row: red-home, red-front, blue-front, blue-home. Red has three armoured
    /// divisions on the front against one blue infantry division, so red should attack and win.
    /// </summary>
    public static ScenarioFile Duel(long redStock = 100_000, bool war = true) => new()
    {
        FormatVersion = 1, Id = "duel", Name = "Duel", Start = new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Unspecified),
        Countries =
        [
            Country("red", redStock) with { Aggression = 9000, AttackThreshold = 12_000, Objectives = [new() { Region = "blue-home", Priority = 9000 }] },
            Country("blue", 100_000) with { Aggression = 1000 },
        ],
        Wars = war ? [new() { Attacker = "red", Defender = "blue" }] : [],
        Regions = [Region("red-home", "red", 0, 20_000), Region("red-front", "red", 1, 0), Region("blue-front", "blue", 2, 0), Region("blue-home", "blue", 3, 20_000)],
        Connections = [Road("red-home", "red-front"), Road("red-front", "blue-front"), Road("blue-front", "blue-home")],
        Templates =
        [
            new()
            {
                Id = "armored", Name = "Armored", Kind = FormationKind.Armored, Personnel = 13_000, Equipment = new() { Tanks = 300, Carriers = 280, Artillery = 72 },
                SpeedKmPerDay = 90, FuelIdle = 70, FuelMoving = 650, FuelCombat = 800, AmmoCombat = 750, CarriedDays = 3,
            },
            new()
            {
                Id = "infantry", Name = "Infantry", Kind = FormationKind.Infantry, Personnel = 13_000, Equipment = new() { Tanks = 40, Carriers = 90, Artillery = 72 },
                SpeedKmPerDay = 55, FuelIdle = 25, FuelMoving = 200, FuelCombat = 220, AmmoCombat = 600, CarriedDays = 5,
            },
        ],
        Formations =
        [
            Unit("r1", "red", "armored", "red-front"), Unit("r2", "red", "armored", "red-front"), Unit("r3", "red", "armored", "red-front"),
            Unit("b1", "blue", "infantry", "blue-front"),
        ],
    };

    private static CountryDef Country(string id, long stock) => new() { Id = id, Name = id, Code = id, FuelStock = stock, AmmoStock = stock };

    private static RegionDef Region(string id, string owner, int column, int depot) => new()
    {
        Id = id, Name = id, Owner = owner, DepotCapacity = depot, Center = [column * 600 + 300, 300],
        Polygon = [column * 600, 0, column * 600 + 600, 0, column * 600 + 600, 600, column * 600, 600],
    };

    private static ConnectionDef Road(string a, string b) => new() { A = a, B = b, LengthKm = 60, Capacity = 12_000 };

    private static FormationDef Unit(string id, string country, string template, string region) =>
        new() { Id = id, Name = id, ShortName = id, Country = country, Template = template, Region = region };
}
