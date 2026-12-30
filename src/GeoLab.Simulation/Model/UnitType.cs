using GeoLab.Simulation.Scenario;

namespace GeoLab.Simulation.Model;

/// <summary>
/// A formation template with its equipment and supplies resolved to positions in the scenario's
/// own lists. The simulation knows what each entry does, never what it is.
/// </summary>
public sealed class UnitType
{
    internal UnitType(TemplateDef def, ScenarioFile s)
    {
        Def = def;
        Equipment = Resolve(def.Equipment, s.Equipment.Select(e => e.Id));
        var uses = s.Supplies.Select(x => def.Supplies.GetValueOrDefault(x.Id) ?? new SupplyUseDef()).ToArray();
        Idle = [.. uses.Select(u => u.Idle)];
        Moving = [.. uses.Select(u => u.Moving)];
        Combat = [.. uses.Select(u => u.Combat)];
        CombatTotal = Combat.Sum();
    }

    public TemplateDef Def { get; }
    /// <summary>Items a full-strength formation has, in the order of the scenario's equipment list.</summary>
    public IReadOnlyList<int> Equipment { get; }

    // Tons per day at full strength, in the order of the scenario's supply list.
    internal int[] Idle { get; }
    internal int[] Moving { get; }
    internal int[] Combat { get; }
    internal long CombatTotal { get; }

    /// <summary>Turns amounts by id into amounts by position. Anything not named is zero.</summary>
    internal static int[] Resolve(IReadOnlyDictionary<string, int> amounts, IEnumerable<string> ids) =>
        [.. ids.Select(id => amounts.GetValueOrDefault(id))];
}
