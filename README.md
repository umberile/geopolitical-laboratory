# Geopolitical Laboratory

An observation simulation of nations, their armies and the wars between them. You set the
conditions, start the clock and watch what happens. Nothing about the outcome is scripted, and
every major event can tell you why it happened.

The project is at its first milestone: a fictional test theater in which divisions move, fight,
run short of supplies and change the map on their own. Politics and diplomacy come later. See the
[roadmap](docs/roadmap.md).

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

The `dev` scripts keep downloaded packages, caches and temporary files inside this folder and turn
off .NET telemetry. Plain `dotnet` commands work too.

| Control | Action |
| --- | --- |
| Space, 1 to 4 | Pause, set speed |
| Drag, wheel, arrows or WASD | Move and zoom the map |
| Click | Inspect a region, formation or dispatch |
| Home | Show the whole theater |
| Esc | Clear the selection |
| R | Restart with the next seed |
| F3 | Performance details |
| F11, F12 | Full screen, screenshot |

## Experiment without a window

```bash
./dev.sh dotnet run --project src/GeoLab.Headless -c Release -- run scenarios/test-theater.json --days 30 --why
```

`run` prints a history with causes, `verify` checks that a run repeats exactly, and `sweep` repeats
an experiment over many seeds. Sweep results are frequencies in this model, not probabilities of
real events.

## Test it

```bash
./dev.sh dotnet test
```

## Find your way around

| Path | Contents |
| --- | --- |
| `src/GeoLab.Simulation` | The world and its rules. No dependencies, no floating point |
| `src/GeoLab.Engine` | Window, main loop, drawing, text, input and interface controls |
| `src/GeoLab.Game` | The map and panels that show the simulation |
| `src/GeoLab.Headless` | Command-line experiments |
| `scenarios` | Scenario files |
| `docs` | [Architecture](docs/architecture.md), [simulation model](docs/simulation.md), [roadmap](docs/roadmap.md) |

## Third-party parts

- [SDL3](https://libsdl.org) through [ppy.SDL3-CS](https://github.com/ppy/SDL3-CS): window, input and graphics device.
- [StbTrueTypeSharp](https://github.com/StbSharp/StbTrueTypeSharp): font decoding.
- [IBM Plex Sans Condensed](https://github.com/IBM/plex): interface font, under the [SIL Open Font License](assets/fonts/OFL.txt).
- [xUnit](https://xunit.net): tests only.
