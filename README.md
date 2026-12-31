# Geopolitical Laboratory

An observation simulation of nations, their politics, their armies and the wars between them. You set the
conditions, start the clock and watch what happens. Nothing about the outcome is scripted, and
every major event can tell you why it happened.

There are three starting points: Central Europe in 1985 at peace, the same with a hypothetical war, and a
small fictional theater. Leaders weigh war and peace every day, and you can read their reasons. In war,
divisions and air wings act on their own, allies decide whether to follow, and nuclear weapons are a
political decision. You can rewind, change conditions at any hour, branch into new timelines and compare
them. More eras and the rest of the world come later. See the [roadmap](docs/roadmap.md).

The 1985 figures are partly estimated. See [where the numbers come from](docs/sources-1985.md). What the
simulation does with them is a model, not a forecast or a judgement about the real people of that year.

## Run it

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

On Windows:

```powershell
.\dev.cmd dotnet run --project src/GeoLab.Game -c Release
```

On Linux:

```bash
./dev.sh dotnet run --project src/GeoLab.Game -c Release
```

To make one Windows program that runs on a PC without .NET:

```powershell
.\dev.cmd dotnet publish src/GeoLab.Game -c Release -r win-x64 -p:PublishSingleFile=true -o artifacts/single
```

The fonts and scenarios are inside the file. It writes its saves, log and screenshots in the folder it
is in, and unpacks SDL3 into your temporary folder when it starts. Scenarios in a `scenarios` folder
beside it are added to the menu.

The `dev` scripts keep downloaded packages, caches and temporary files inside this folder and turn
off .NET telemetry. Plain `dotnet` commands work too.

**Reporting a problem:** send `GeopoliticalLaboratory log.txt`, which lies beside the program. It holds the
system, processor, graphics and displays, how smoothly the game ran, and any errors. Your user name is left out,
but the names of your saves can appear. Nothing is sent by itself. If the game crashed and you started it again,
send the file marked `(previous)` too.

| Control | Action |
| --- | --- |
| Space, 1 to 4 | Pause, set speed |
| Drag, wheel, arrows or WASD | Move and zoom the map |
| Click | Inspect a country, region, formation, battle, air wing, headquarters or event |
| Home | Show the whole theater |
| Esc | Clear the selection, or open the menu |
| R | New run with other luck, keeping earlier ones |
| F5 | Save |
| F3 | Performance details |
| F11, F12 | Full screen, screenshot |

**Travel in time** by dragging along the strip under the map. **Change something** by selecting a region,
formation, air wing, country or relation and pressing that button. If the hour already has a future, the change starts a new
timeline and the old one is kept. The **Timelines** tab opens, compares, renames and deletes them.

Saves are in the `saves` folder here, or beside the program if it was started without the `dev` scripts.
The game also saves by itself every five minutes and when you leave. Each session has its own autosave, and
the 20 newest are kept. F5 updates the save you opened or last wrote, and asks for a name if there is none.

## Experiment without a window

```bash
./dev.sh dotnet run --project src/GeoLab.Headless -c Release -- run scenarios/test-theater.json --days 30 --why
```

`run` prints a history with causes. `verify` checks that a run repeats exactly, even when saved and
reloaded on the way. `check` does the same for every timeline in a save file. `sweep` repeats an experiment
over many seeds. Sweep results are frequencies in this model, not probabilities of real events.
`measure` reports how fast a scenario runs and where the time goes.

## Test it

```bash
./dev.sh dotnet test
```

## Find your way around

| Path | Contents |
| --- | --- |
| `src/GeoLab.Simulation` | The world and its rules. No dependencies, no floating point |
| `src/GeoLab.Engine` | Window, main loop, drawing, text, input and interface controls |
| `src/GeoLab.Game` | The main menu, and the map and panels that show the simulation |
| `src/GeoLab.Headless` | Command-line experiments |
| `scenarios` | Scenario files |
| `data`, `tools` | What the scenarios are built from, and the scripts that build them |
| `docs` | [Architecture](docs/architecture.md), [simulation model](docs/simulation.md), [roadmap](docs/roadmap.md), [sources for 1985](docs/sources-1985.md) |

## Third-party parts

- [SDL3](https://libsdl.org) through [ppy.SDL3-CS](https://github.com/ppy/SDL3-CS): window, input and graphics device.
- [StbTrueTypeSharp](https://github.com/StbSharp/StbTrueTypeSharp): font decoding.
- [IBM Plex Sans Condensed](https://github.com/IBM/plex): interface font, under the [SIL Open Font License](assets/fonts/OFL.txt).
- [Natural Earth](https://www.naturalearthdata.com): borders, coasts and rivers, in the public domain.
- [xUnit](https://xunit.net): tests only.
