namespace GeoLab.Simulation.Model;

public enum Terrain { Plains, Forest, Hills, Mountains, Urban, Marsh }

public enum FormationKind { Infantry, Mechanized, Armored }

public enum EquipmentCategory { Tanks, Carriers, Artillery }

public enum OrderKind { Hold, Rest, Move, Attack, Retreat }

public enum SupplyStatus { Full, Adequate, Strained, Critical, CutOff }

/// <summary>What a country's leadership currently asks of its armed forces.</summary>
public enum Stance { AtPeace, Defensive, Limited, Offensive }
