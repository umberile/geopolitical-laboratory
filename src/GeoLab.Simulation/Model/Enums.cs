namespace GeoLab.Simulation.Model;

public enum Terrain { Plains, Forest, Hills, Mountains, Urban, Marsh }

/// <summary>Simple marks that combine into a unit symbol, for example a cross inside an ellipse.</summary>
public enum SymbolMark { Cross, Slash, Ellipse, Dot, Wings, Peak }

public enum OrderKind { Hold, Rest, Move, Attack, Retreat }

public enum SupplyStatus { Full, Adequate, Strained, Critical, CutOff }

/// <summary>What a country's leadership currently asks of its armed forces.</summary>
public enum Stance { AtPeace, Defensive, Limited, Offensive }
