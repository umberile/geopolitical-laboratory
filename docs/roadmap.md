# Roadmap

The goal is a global simulation that can be set in any era. The fictional test theater and the 1985
front are steps toward it, chosen because small maps make mistakes easy to see.

Each milestone ends with something you can run, tests that prove it, and a report of what does not
work yet.

## 1. Foundation (done)

Separate simulation, engine and game. Deterministic clock and random numbers. A window that opens,
runs a fixed-step loop, takes input and closes cleanly. Automated tests.

## 2. Test theater (done)

Prove that autonomous formations can fight over a map, consume resources, change control and produce
reproducible, explained results.

| Accepted when | Checked by |
| --- | --- |
| The same seed and interventions give the same world every hour | `ReproducibilityTests` |
| Territory changes hands through combat, with a traceable chain of causes | `FormationsFightAndTakeGroundOnTheirOwn` |
| Running out of supplies stops an attack that would otherwise succeed | `SameAttackFailsWithoutSupplies` and `AttackAlreadyUnderWayStallsWhenAmmunitionRunsOut` |
| Every event has causes, and every retreat links to what led to it | `EveryEventExplainsItself` |
| Nobody fights without a war | `WithoutAWarNobodyFights` |
| Each rule has its own check | `MechanicsTests` |
| The theater can be watched, paused, sped up and inspected | Manual check in the game window |

## 3. Main menu, time travel and intervention (done)

- A main menu that starts a new simulation from an available scenario, or opens a saved one.
- Save files and automatic checkpoints that reload to an identical fingerprint.
- Branch from any checkpoint into a named timeline, and compare
  two timelines.
- Editing screens for countries, regions and formations while paused, with every change recorded.

| Accepted when | Checked by |
| --- | --- |
| A run that is saved, reloaded and continued matches one never interrupted | `ASavedAndReloadedRunMatchesOneThatWasNeverInterrupted` |
| Any hour can be revisited exactly | `AnyHourCanBeRevisited` |
| Changing the past never alters recorded history | `ChangingThePastStartsANewTimelineAndKeepsTheOld` |
| No part of the world is missing from saves | `NothingIsLeftOutOfAFingerprintOrCheckpoint` |
| Damaged saves are refused and explained | `DamagedSavesAreRefusedWithoutCrashing` |
| The screens work with a real mouse and keyboard | Manual check in the game window |

## 4. The inner-German front, 1985 (next)

- 60 to 80 regions covering both Germanys, the Low Countries, Denmark, western Poland and
  Czechoslovakia, with sources noted for the force data.
- Several independent countries on each side, 100 or more formations, and period styling.
- Headquarters, so formations have commanders below the national level.
- A profile at 120 regions and 200 formations.

Accepted when no 1985 name or rule appears in the simulation or engine, and a year simulates in under
a minute.

## 5. A world beyond the battlefield

Government stability, trade, treaties, sanctions, mobilization, alliances that can hold or break,
decisions for war and peace, simplified air operations, and nuclear escalation as a political decision.

Accepted when the 1985 scenario can start at peace and stay at peace for understandable reasons.

## 6. The laboratory

The full scenario editor, repeated experiments from inside the game, and tools to compare outcomes.

## 7. The whole world

- A world map from real geography, with a projection, a seamless Pacific, and detail that changes with
  zoom: countries from afar, regions and formations up close.
- Regions of different sizes, fine where a scenario needs them and coarse elsewhere.
- Seas, straits, ports and air routes, so that distant countries can trade, supply and fight.
- Path finding and command planning that only consider the relevant part of the map. The current
  versions search every region, which suits a theater but not a planet.

Before milestone 4 fixes the 1985 map data, a generated map of about 3,000 regions and 200 countries is
profiled headless, so that limits on scale are found early.

Accepted when a present-day world runs at a watchable speed and the 1985 front loads as one part of a
larger map.

## 8. Any era in written history

Starting a new simulation from the main menu means choosing when it begins, from about 3200 BC to the
present. The player then watches or intervenes, as in any other simulation.

- **Era snapshots:** prepared starting points such as the Bronze Age, the Roman Empire or 1914.
- **Advanced, a specific year:** starts from the nearest snapshots and dated records of borders and rulers.
- Records are uneven, so each start says how much is documented, estimated or unknown.
- Equipment, unit types and supplies are defined by the scenario, so that an ancient army needs grain and
  not fuel. This is done before the 1985 data is built, so that data does not have to be redone.
- Long eras need a coarser step than one hour when nothing urgent is happening.

Dates before the year 1 already work, because the save format depends on them.

Accepted when an ancient, a medieval and a modern start all run on the same simulation code.
