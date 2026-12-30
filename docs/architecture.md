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

One simulation step is one hour. The engine updates 60 times a second whatever the frame rate, and
`SimulationDriver` turns those updates into simulated hours at the chosen speed. If the computer
cannot keep up, simulated time slows down, but results do not change. Only visual motion, such as the
camera, follows real frame time.

## Interventions, replays and branches

An intervention names an hour, a target, a field and a value. A world is therefore fully described by
its scenario, seed and intervention list, and `Simulator.Replay` rebuilds it. Checkpoints and branches
in the next milestone build on this: a branch is a copied list with a different ending.

The simulator already accepts interventions. The game does not yet have screens for them.

## Events

Systems add a `SimEvent` when something notable happens. It carries the causes with their measured
values, the state that changed, and links to the earlier events that led to it. Combat keeps every
modifier in a named slot (`CombatFactor`) so that a result can be explained from the numbers that
produced it, not from a story written afterwards.

## Engine

- Drawing is immediate. Shapes and text go into one triangle batch that shares one texture, so a
  full frame takes about four draw calls.
- SDL's renderer has no smoothing for geometry. Lines and ellipses fade over their outermost pixel
  instead.
- Glyphs are rasterized at the exact pixel size on first use, which keeps text sharp at any display
  scale.
- Controls are immediate too: the game describes the panels every frame, and only scroll positions
  are remembered.

SDL's 2D renderer was chosen over its lower-level GPU interface because it needs no shaders and works
through Direct3D, Vulkan, Metal, OpenGL or software. If a future map outgrows it, `Canvas` is the only
class to replace.

Audio and a scenario editor interface do not exist yet. They will be added when a milestone needs them.

## Scenarios

A scenario is one JSON file with a `formatVersion`. It holds the start date, countries, alliances,
wars, regions, connections, formation types, formations, styling, and optional overrides for any rule.
The loader rejects unknown fields and reports every problem it finds at once.

`scenarios/test-theater.json` is written by `tools/generate_test_theater.py`. Edit the script, not the
file, or your changes will be lost the next time it runs.

## Risks and tradeoffs

| Risk | Response |
| --- | --- |
| Integer maths is less convenient than floating point | Accepted. Exact replays are a core promise |
| Command AI costs more as regions and countries multiply | Unmeasured beyond 38 regions. A generated world map is profiled before the 1985 map data is built |
| Combat values are estimates | They live in `RulesDef`, can be overridden per scenario, and are described as estimates |
| Replaying from the start is slow for long runs | The next milestone stores full checkpoints as well |
| Developed on Linux, played on Windows | The recorded fingerprint test should be run on Windows, which would show any difference |
