using GeoLab.Simulation.Core;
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
    public static ScenarioFile Duel(int redStock = 100_000, bool war = true) => new()
    {
        FormatVersion = ScenarioFile.CurrentFormat, Id = "duel", Name = "Duel", Start = new SimDate(2000, 1, 1),
        Countries =
        [
            Country("red", redStock) with { Aggression = 9000, AttackThreshold = 12_000, Objectives = [new() { Region = "blue-home", Priority = 9000 }] },
            Country("blue", 100_000) with { Aggression = 1000 },
        ],
        Wars = war ? [new() { Attacker = "red", Defender = "blue" }] : [],
        Regions = [Region("red-home", "red", 0, 20_000), Region("red-front", "red", 1, 0), Region("blue-front", "blue", 2, 0), Region("blue-home", "blue", 3, 20_000)],
        Connections = [Road("red-home", "red-front"), Road("red-front", "blue-front"), Road("blue-front", "blue-home")],
        Equipment = Theater.Equipment, Supplies = Theater.Supplies,
        Templates =
        [
            new()
            {
                Id = "armored", Name = "Armored", Personnel = 13_000, Equipment = Items(300, 280, 72),
                SpeedKmPerDay = 90, Supplies = Uses(750, 70, 650, 800), CarriedDays = 3,
            },
            new()
            {
                Id = "infantry", Name = "Infantry", Personnel = 13_000, Equipment = Items(40, 90, 72),
                SpeedKmPerDay = 55, Supplies = Uses(600, 25, 200, 220), CarriedDays = 5,
            },
        ],
        Formations =
        [
            Unit("r1", "red", "armored", "red-front"), Unit("r2", "red", "armored", "red-front"), Unit("r3", "red", "armored", "red-front"),
            Unit("b1", "blue", "infantry", "blue-front"),
        ],
    };

    /// <summary>
    /// Six regions in a row: grey-home, red-home, red-front, blue-front, blue-home, green-home. Red and
    /// grey are allies, and so are blue and green. All are at peace, and red wants blue's front region.
    /// </summary>
    public static ScenarioFile Rivals(Func<CountryDef, CountryDef>? change = null, int tension = 3000, int opinion = 2500)
    {
        var duel = Duel(war: false);
        CountryDef[] countries =
        [
            Country("red", 100_000) with { Aggression = 4000, AttackThreshold = 12_000, Objectives = [new() { Region = "blue-front", Priority = 9000, Claim = 2500 }] },
            Country("blue", 100_000) with { Aggression = 2000 }, Country("green", 100_000) with { Aggression = 2000 }, Country("grey", 100_000) with { Aggression = 2000 },
        ];
        return duel with
        {
            Id = "rivals", Name = "Rivals", Wars = [],
            Countries = [.. countries.Select(c => c with { Economy = 100, Population = 20_000_000, WarSupport = 7000, AllianceCommitment = 9000 }).Select(c => change?.Invoke(c) ?? c)],
            Alliances = [new() { Name = "East", Members = ["red", "grey"], MutualDefense = true }, new() { Name = "West", Members = ["blue", "green"], MutualDefense = true }],
            Regions =
            [
                Region("grey-home", "grey", 0, 20_000), Region("red-home", "red", 1, 20_000), Region("red-front", "red", 2, 0),
                Region("blue-front", "blue", 3, 0), Region("blue-home", "blue", 4, 20_000), Region("green-home", "green", 5, 20_000),
            ],
            Connections = [Road("grey-home", "red-home"), Road("red-home", "red-front"), Road("red-front", "blue-front"), Road("blue-front", "blue-home"), Road("blue-home", "green-home")],
            Formations =
            [
                Unit("r1", "red", "armored", "red-front"), Unit("r2", "red", "armored", "red-front"), Unit("r3", "red", "infantry", "red-home"),
                Unit("y1", "grey", "infantry", "grey-home"),
                Unit("b1", "blue", "infantry", "blue-front"), Unit("b2", "blue", "armored", "blue-home"), Unit("b3", "blue", "infantry", "blue-home"), Unit("g1", "green", "infantry", "green-home"),
            ],
            Politics = new()
            {
                Relations = [new() { A = "red", B = "blue", Opinion = opinion, Tension = tension }, new() { A = "red", B = "green", Opinion = 3000, Tension = 1500 }],
            },
        };
    }

    /// <summary>Positions in the supply list of the test theater, which the duel shares.</summary>
    public const int Ammo = 0, Fuel = 1;

    public static Dictionary<string, int> Items(int tanks, int carriers, int artillery) => new() { ["tanks"] = tanks, ["carriers"] = carriers, ["artillery"] = artillery };

    private static Dictionary<string, SupplyUseDef> Uses(int ammo, int idle, int moving, int combat) =>
        new() { ["ammo"] = new() { Combat = ammo }, ["fuel"] = new() { Idle = idle, Moving = moving, Combat = combat } };

    private static CountryDef Country(string id, int stock) =>
        new() { Id = id, Name = id, Code = id, SupplyStock = new() { ["ammo"] = stock, ["fuel"] = stock } };

    private static RegionDef Region(string id, string owner, int column, int depot) => new()
    {
        Id = id, Name = id, Owner = owner, DepotCapacity = depot, Center = [column * 600 + 300, 300],
        Polygon = [column * 600, 0, column * 600 + 600, 0, column * 600 + 600, 600, column * 600, 600],
    };

    private static ConnectionDef Road(string a, string b) => new() { A = a, B = b, LengthKm = 60, Capacity = 12_000 };

    private static FormationDef Unit(string id, string country, string template, string region) =>
        new() { Id = id, Name = id, ShortName = id, Country = country, Template = template, Region = region };
}
