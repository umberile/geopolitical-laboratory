namespace GeoLab.Simulation.Scenario;

/// <summary>
/// Every tunable of the model in one place. Scenarios may override any of them. These are design
/// estimates chosen for plausible behaviour, not values calibrated against historical battles.
/// </summary>
public sealed record RulesDef
{
    // Combat value of 100 personnel. The scenario gives each kind of equipment its own.
    public int PersonnelAttack { get; init; } = 8;
    public int PersonnelDefense { get; init; } = 20;

    // Hourly effects of an evenly matched battle, in basis points.
    public int OrganizationLoss { get; init; } = 85;
    public int PersonnelLoss { get; init; } = 11;
    public int EquipmentLoss { get; init; } = 24;
    /// <summary>Share of equipment losses that can be repaired.</summary>
    public int RepairableShare { get; init; } = 5500;
    public int Friction { get; init; } = 1500;

    // When formations give up.
    public int RetreatOrganization { get; init; } = 3000;
    public int AbandonAttackOrganization { get; init; } = 3600;
    public int AbandonAttackRatio { get; init; } = 7500;
    public int AbandonAttackHours { get; init; } = 24;

    // Defensive advantages, indexed by Terrain: plains, forest, hills, mountains, urban, marsh.
    public int[] TerrainDefense { get; init; } = [11_500, 13_000, 13_500, 16_500, 15_000, 12_500];
    public int[] TerrainSpeed { get; init; } = [10_000, 7000, 7500, 5000, 7500, 5500];
    /// <summary>Formations per side that can fight in the region at once.</summary>
    public int[] TerrainFrontage { get; init; } = [4, 3, 3, 2, 3, 2];
    public int RiverPenalty { get; init; } = 7800;
    public int MaxEntrenchment { get; init; } = 3500;
    public int EntrenchmentPerHour { get; init; } = 35;
    public int FlankBonus { get; init; } = 1200;

    // Recovery per hour out of combat.
    public int OrganizationRest { get; init; } = 60;
    public int OrganizationHold { get; init; } = 38;
    public int FatigueCombat { get; init; } = 45;
    public int FatigueMove { get; init; } = 9;
    public int FatigueRest { get; init; } = 45;
    public int FatigueHold { get; init; } = 18;

    // Wear per hour, and what repair crews win back.
    public int ReadinessCombat { get; init; } = 20;
    public int ReadinessMove { get; init; } = 6;
    public int ReadinessRecovery { get; init; } = 6;
    public int MaintenanceCombat { get; init; } = 10;
    public int MaintenanceMove { get; init; } = 6;
    public int MaintenanceRest { get; init; } = 12;
    public int MaintenanceHold { get; init; } = 4;

    // Logistics.
    /// <summary>Reach lost per 10 km of supply line at full infrastructure.</summary>
    public int ReachLossPer10Km { get; init; } = 200;
    public int BattleInfrastructureDamage { get; init; } = 22;
    public int CaptureInfrastructureDamage { get; init; } = 1800;
    public int InfrastructureRepair { get; init; } = 6;
    public int HostileTerritorySpeed { get; init; } = 6000;

    // Command.
    /// <summary>Combat condition a command assumes for enemies, whose real state it cannot see.</summary>
    public int AssumedEnemyCondition { get; init; } = 7000;
    /// <summary>Extra odds a command wants right after a failed attack on the same region. Fades over ten days.</summary>
    public int SetbackCaution { get; init; } = 4000;
    /// <summary>Formations of one country a command will gather in one region.</summary>
    public int StackLimit { get; init; } = 4;
    /// <summary>Attacks one command can run at once.</summary>
    public int MaxAttacksPerCommand { get; init; } = 2;
    /// <summary>How far around its formations a headquarters looks, in regions.</summary>
    public int CommandReach { get; init; } = 2;
    /// <summary>Power lost for each further command that shares a battle without a common superior.</summary>
    public int DividedCommandPenalty { get; init; } = 400;
}
