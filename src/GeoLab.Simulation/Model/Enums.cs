namespace GeoLab.Simulation.Model;

public enum Terrain { Plains, Forest, Hills, Mountains, Urban, Marsh }

/// <summary>Simple marks that combine into a unit symbol, for example a cross inside an ellipse.</summary>
public enum SymbolMark { Cross, Slash, Ellipse, Dot, Wings, Peak }

public enum OrderKind { Hold, Rest, Move, Attack, Retreat }

public enum SupplyStatus { Full, Adequate, Strained, Critical, CutOff }

/// <summary>What a country's leadership currently asks of its armed forces.</summary>
public enum Stance { AtPeace, Defensive, Limited, Offensive }

/// <summary>How far a country's reservists are to be called up.</summary>
public enum MobilizationGoal { None, Partial, Full }

/// <summary>How far a country has gone with nuclear weapons. Each step is a decision of its own.</summary>
public enum NuclearStep { None, Threat, Battlefield, AllOut }

/// <summary>What a leadership does in a crisis on a given day.</summary>
public enum Posture { Firm, Conciliate, Escalate }

public enum AirMission { None, Patrol, Support, Interdiction, BaseStrike }

/// <summary>Who controls the air over a country's front.</summary>
public enum AirState { Contested, Superior, Inferior }
