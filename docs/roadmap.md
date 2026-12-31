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

## 4. The inner-German front, 1985 (done)

- First 79 regions, since refined to 267, covering both Germanys, the Low Countries, Denmark, western Poland and
  Czechoslovakia, with sources noted for the force data.
- Several independent countries on each side, 100 or more formations, and period styling.
- Headquarters, so formations have commanders below the national level.
- A profile at 120 regions and 200 formations.

| Accepted when | Checked by |
| --- | --- |
| 220 or more regions (60 to 80 at first) and 100 or more formations | `TheTheaterHasTheSizeItPromises`: 267 regions, 116 formations, 13 countries |
| No 1985 name or rule appears in the program | `TheProgramKnowsNoNameFromThisScenario` and `TheProgramNamesNoEra` |
| A year simulates in under a minute | About 35 seconds at the pace of the first month of war in 1985, 4 seconds at peace. 1.5 seconds with 120 regions and 200 formations |
| The start at peace stays quiet | Replaced in milestone 5, where peace has to last on its own |
| The war is not decided in advance | `TheWarHasNoFixedEnding` |
| Headquarters plan for themselves | `CommandTests` |

Limits that remain:

- Strengths are partly estimated. About 200 of 300 pages were read, the others seen only as search excerpts.
  Many Western figures describe 1989, and readiness is a judgement everywhere.
  [Sources for 1985](sources-1985.md) shows what was found for each formation.
- The Warsaw Pact starts much stronger on the ground.

## 5. A world beyond the battlefield (done)

- Stability, an economy with named trading partners, sanctions, and governments that can fall.
- Relations, incidents and crises. Leaders weigh war and peace every day.
- Mobilization, alliances whose members decide whether to fight, armistices and countries leaving a war.
- Air wings that choose their own missions, and nuclear escalation in steps.
- Panels that show the reasons with the same numbers the leaders used, and controls to change them.

| Accepted when | Checked by |
| --- | --- |
| The 1985 scenario starts at peace and stays there for understandable reasons | `PeaceLastsForReasonsThatCanBeRead` |
| Those reasons are what keeps it | `WithoutThoseReasonsPeaceBreaks` |
| War is rare but possible, and each step names its cause | A sweep of 800 simulated years: a crisis in 129, war in 10. Events carry their causes |
| Alliances can hold or break | `PoliticsTests` |
| Nuclear use is a decision with causes, and the simulation continues | `PoliticsTests` |
| Scenarios without politics behave as before | Runs compared line by line with the version before |

Limits that remain:

- How rare war is follows from weights that were chosen, not measured. It says nothing about how close the
  real 1985 was to war.
- Most air strengths and much of the trade are estimates. See [the sources](sources-1985.md).
- Soviet and American homelands are not on the map, so they can be struck but not fought over.
- No divisions or aircraft arrive from overseas, and there is no war at sea.

## 6. The laboratory (next)

The full scenario editor, repeated experiments from inside the game, and tools to compare outcomes.

Also a full country card, as easy to reach as a region's. Today clicking the map only ever opens a region, a
fight or an army. A country's panel exists, but it opens only from the list of countries or a link, and it
is one long column.

- Clicking a country's name on the map opens its card, and so does one more click on a selected region.
- The country as a whole first: land held, lost and occupied, population, industry, forces and losses.
- Then its politics, economy, relations, forces and headquarters in sections, instead of one long column.
- How its main figures have changed since the start, which comparing outcomes needs as well.

## 7. Revolts and secession

Today unrest is one number for a whole country, and the list of countries is fixed when a simulation starts.

- Unrest in each region, from who lives there, occupation, hardship, war and how far away the government is.
- Peoples with their own loyalty, set by the scenario, so that a region can want to leave or to join another country.
- Revolts that arise from those causes, with forces of their own. Troops may obey, stand aside or change sides.
- Countries that can appear, split, merge and disappear while the simulation runs, with borders, forces, stocks,
  debts to allies and relations divided between them.
- Other countries decide whether to recognize, support or oppose a new one. A government can also let a region go peacefully.
- Nothing is scripted. A revolt can fail, win autonomy, or become a civil war.

This comes before the whole world and other eras because it changes how countries are stored, and most
of history needs it.

Accepted when a revolt starts for reasons that can be read, both success and failure occur across seeds, a new
country behaves like any other from its first day, and saves and time travel work across its birth.

## 8. The whole world

- A world map from real geography, with a projection, a seamless Pacific, and detail that changes with
  zoom: countries from afar, regions and formations up close.
- Regions of different sizes, fine where a scenario needs them and coarse elsewhere.
- Seas, straits, ports and air routes, so that distant countries can trade, supply and fight.
- Path finding and command planning that only consider the relevant part of the map. The current
  versions search every region, which suits a theater but not a planet.

A generated world of 3,000 regions, 200 countries, 1,500 formations and 12 wars already runs without a
window. A year takes about 17 seconds, and the slowest single hour 0.14 seconds. Remembering an hour for
time travel takes 0.1 seconds and 170 KB. The window opens it too, but counters and lists are far too
crowded, which is work for this milestone.

Accepted when a present-day world runs at a watchable speed and the 1985 front loads as one part of a
larger map.

## 9. Any era in written history

Starting a new simulation from the main menu means choosing when it begins, from about 3200 BC to the
present. The player then watches or intervenes, as in any other simulation.

- **Era snapshots:** prepared starting points such as the Bronze Age, the Roman Empire or 1914.
- **Advanced, a specific year:** starts from the nearest snapshots and dated records of borders and rulers.
- Records are uneven, so each start says how much is documented, estimated or unknown.
- Equipment, unit types and supplies are defined by the scenario, so that an ancient army needs grain and
  not fuel. This part is done, and `EraTests` runs a small war with grain and javelins.
- Long eras need a coarser step than one hour when nothing urgent is happening.

Dates before the year 1 already work, because the save format depends on them.

Accepted when an ancient, a medieval and a modern start all run on the same simulation code.
