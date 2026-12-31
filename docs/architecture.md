# Architecture

## The shape of it

```
GeoLab.Headless ──► GeoLab.Simulation ◄── GeoLab.Game ──► GeoLab.Engine ──► SDL3
                    (no references)                       (no simulation)
```

- **Simulation** owns the world and every rule. It references nothing but the .NET runtime.
- **Engine** knows about windows, triangles, text and buttons. It has never heard of a country.
- **Game** joins them. It reads the world to draw it and chooses when to step it.
- **Headless** runs the same simulation from a command line.

World state is read-only outside the simulation, so the compiler stops the game from changing it. The
only way in from outside is `Simulator.Intervene`, which records what it does. A test checks that no
public property hands out a changeable array or list. Scenario definitions are plain input data and are
not protected in this way.

## Reproducibility

The same scenario, seed, simulation version and interventions must give the same world on any
computer. Four decisions protect that:

1. **No floating point.** The simulation uses integers. Fractions are basis points, where 10,000 is
   100%. A test reads every compiled instruction and fails if any of them uses floating point.
2. **Random numbers without a sequence.** A value is computed from the seed, a named purpose, the
   hour and the entities involved. Nothing depends on how many numbers were drawn earlier, so there
   is no generator to save, and an intervention in one place does not reshuffle luck elsewhere.
3. **Fixed order.** Systems run in one documented order each hour (`Simulator.Step`). Lists are walked
   by index, and every sort has a final tie-break.
4. **A fingerprint.** `StateHash` covers everything that can influence the future, plus the event
   history. Tests compare it every hour, and against a recorded value for one known run.

Raise `Simulator.Version` whenever a change can alter outcomes.

## Time

Dates run from 9999 BC to AD 9999, because .NET's own begin in the year 1. The Gregorian calendar is used
throughout, so an ancient date can differ by some days from the Julian one that historians quote.

One simulation step is one hour. The engine updates 60 times a second whatever the frame rate, and
`SimulationDriver` turns those updates into simulated hours at the chosen speed. If the computer
cannot keep up, simulated time slows down, but results do not change. Only visual motion, such as the
camera, follows real frame time.

## Interventions, timelines and saves

An intervention names an hour, a target, a field and a value. A world is fully described by its
scenario, seed and intervention list, and `Simulator.Replay` rebuilds it.

An `Experiment` is one simulation as the player knows it: a scenario and every `Timeline` explored in
it, with one world that can be moved to any hour of any of them.

- **The past is never rewritten.** Rewinding and running again repeats the recorded history. Changing
  something in the past starts a new timeline first.
- **Each timeline is complete.** A branch copies its parent's past, so the parent can be deleted. Copies
  share the same event and checkpoint objects, in memory and in saves.
- **Checkpoints only save time.** Returning to an hour restores the checkpoint before it and simulates
  forward. There are at most 128 per timeline, and the gap between them grows with its length.
- **One list of state.** `WorldState` visits every value that can change. The fingerprint, saving and
  loading all use that visit, so they cannot disagree. A test alters each property in turn to catch
  one that was left out.
- **Every restore is checked** against the fingerprint taken with the checkpoint.

A save holds the scenario, all timelines and their checkpoints, compressed, with a SHA-256 checksum. It
is written beside the old file and then swapped in. A save made under other simulation rules is refused
with an explanation, because it would not continue the same way.

`SaveKeeper` in the game project holds the rules that protect the player's work. Every session has its
own autosave file, and the 20 newest are kept. The game will not close while there is unsaved work that
it could not write, unless the player insists, and after a fault it tries to write a recovery save.

## Events

Systems add a `SimEvent` when something notable happens. It carries the causes with their measured
values, the state that changed, and links to the earlier events that led to it. Combat keeps every
modifier in a named slot (`CombatFactor`) so that a result can be explained from the numbers that
produced it, not from a story written afterwards.

## Decisions that explain themselves

`Diplomacy.Assess` weighs a war and returns every reason with its weight. The leadership acts on the sum, and
the window and the command line show the same list. There is no second explanation that could disagree with
the first. `Diplomacy.PeaceMood` and `NuclearSystem.Weigh` work the same way.

## Engine

- Drawing is immediate. Shapes and text go into one triangle batch that shares one texture.
  Painted pictures, such as the land, have textures of their own. A full frame takes about 25 draw calls.
- SDL's renderer has no smoothing for geometry. Lines and ellipses fade over their outermost pixel
  instead.
- Glyphs are rasterized at the exact pixel size on first use, which keeps text sharp at any display
  scale.
- Controls are immediate too: the game describes the panels every frame, and only scroll positions
  are remembered.

SDL's 2D renderer was chosen over its lower-level GPU interface because it needs no shaders and works
through Direct3D, Vulkan, Metal, OpenGL or software. If a future map outgrows it, `Canvas` is the only
class to replace.

## The look

Every colour of the interface and the land is in `Look`. Scenarios choose the colours of their countries and
nothing else. Nothing in the interface belongs to one era. Files from the first look also name colours for
sea, land, names and selection. They still open, and those colours have no effect.

- `Landscape` paints the land in the background and keeps the last one, so the menu's preview and scenarios
  on the same map share it.
- `Relief` is that painting of land and sea, made from the shape and terrain type of each region. Hills
  and woods look natural but are invented: the simulation knows one terrain type per region.
- `Realms` keeps the coloured bands along borders. When land changes hands it repaints them in the
  background, from copies, so the simulation never waits for it.
- `Crowd` finds room for armies and fights. From afar, neighbouring armies of one country share a shield with
  their number. A shield can stand slightly beside its true place, but not on enemy land. `Crowd` remembers
  where shields stood, so they stay still while nothing changes, and seldom move otherwise.
- `CounterArt` draws armies as shields. The marks on them come from the scenario's formation types.
- Panels blur the map behind them, which is first drawn into a picture of its own. Without support for
  that, they are plain tinted panels.

Audio and a scenario editor interface do not exist yet. They will be added when a milestone needs them.

## Scenarios

A scenario is one JSON file with a `formatVersion`. It holds the start date, countries, alliances,
wars, regions, connections, equipment, supplies, formation types, headquarters, formations, aircraft, air
wings, politics, styling, sources, and optional overrides for any rule. The program names no weapon, supply, country or date of its
own, and tests check that. The loader rejects unknown fields and reports every problem it finds at once.

`scenarios/test-theater.json` is written by `tools/generate_test_theater.py`. Edit the script, not the
file, or your changes will be lost the next time it runs.

The 1985 scenarios are built in two steps, and should not be edited by hand either:

1. `tools/build_map.py` turns Natural Earth's borders, rivers and coasts into regions and connections. It
   is not tied to one place. `data/central-europe` names the regions, the provinces that form them and the town at the heart of each.
   Where regions share a province, land joins the town that is easiest to reach, so borders follow rivers.
   It is drawn on a grid of 1 km cells first, so neighbours always share exactly the same border.
2. `tools/build_1985.py` adds `forces.json`, `air.json` and `politics.json` (collected figures) and
   `theater.json` (the author's judgements), and writes both scenarios and [the list of sources](sources-1985.md).

The map tool needs Python with NumPy, and four GeoJSON files from Natural Earth, named at the top of the script, that are not kept here.

## Risks and tradeoffs

| Risk | Response |
| --- | --- |
| Integer maths is less convenient than floating point | Accepted. Exact replays are a core promise |
| Command AI costs more as regions and countries multiply | Measured on generated worlds with `measure`. See the [roadmap](roadmap.md#8-the-whole-world) |
| Combat values are estimates | They live in `RulesDef`, can be overridden per scenario, and are described as estimates |
| Replaying from the start is slow for long runs | Checkpoints rebuild any hour quickly. Only the headless `check` command starts from the beginning |
| A save made up on purpose can pass the checks and stop the game later | Accepted. Damage is refused, and the game closes with a message and a recovery save instead of continuing wrongly |
| Developed on Linux, played on Windows | The recorded fingerprint test should be run on Windows, which would show any difference |
