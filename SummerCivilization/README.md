# Summer Civilization · flight laboratory

A small Newtonian swarm experiment: ships can only thrust forward and apply torque. Local guidance, separation, alignment, and cohesion determine what they try to do. The physics core runs independently of Godot or Unity.

## Start here

Prerequisites: .NET 8 SDK; Godot **4.3 .NET** for the viewer. The viewer pins the locally available Godot SDK; the headless runner needs no game engine or external NuGet packages. Windows and Linux desktop are the intended targets.

From the repository root:

```powershell
# Build and open the viewer on this machine (uses the local ignored Godot archive extraction).
./SummerCivilization/run-viewer.ps1 -Offline

# Physics, sensing, and deterministic replay checks; exits nonzero on failure.
dotnet run --project SummerCivilization/Tests -c Release

# Sixty simulated seconds in vacuum, running as fast as possible.
dotnet run --project SummerCivilization/Runner -c Release -- run

# Gravity, a CSV time series, and a replayable recording.
dotnet run --project SummerCivilization/Runner -c Release -- run --scenario SummerCivilization/scenarios-gravity.json --csv flight.csv --record flight.json
dotnet run --project SummerCivilization/Runner -c Release -- replay --input flight.json
```

On another Windows machine, pass `-GodotPath 'path/to/Godot.exe'` or set `GODOT4`. The local `.tools` directory is ignored and is not a project dependency. On a connected machine omit `-Offline`: that switch disables only NuGet's online vulnerability lookup for this build, needed in the restricted development environment. Package restore still requires cached packages or network access.

On Linux:

```bash
dotnet build SummerCivilization/Viewer -c Debug
godot --path SummerCivilization/Viewer
# Headless execution does not require Godot, a display, or a GPU.
dotnet run --project SummerCivilization/Runner -c Release -- run --scenario gravity --ticks 36000
```

Use the .NET-enabled Godot executable, whose command name may differ. `dotnet publish SummerCivilization/Runner -c Release --self-contained false -p:UseAppHost=false -o SummerCivilization/artifacts/runner` creates a portable framework-dependent distribution. Copy the complete directory to a Linux machine with .NET 8 and run `dotnet SummerCivilization.Runner.dll run`. Linux runtime behavior has not yet been exercised in this workspace.

## Building a small fleet

Import `SummerCivilization/Viewer/project.godot` in Godot 4.3 .NET and press F5. The C# script `FlightLab.cs` builds the controls and ship meshes at runtime. Edit the viewer there and the physical models in `Core/`. The offline launcher above also runs the workspace directly.

The viewer starts with 10 ships. For a custom formation choose 1 ship, pause, select **Add ship** and left-click each additional position. New ships start at rest facing right. Select **Add gravity well** and choose a strength before placing each fixed source. The amber inner ring marks the 15 m softening radius. Press Escape to inspect again. Right-click a shared destination, then Step to apply queued edits or Resume to fly. Changing population, changing environment or pressing Reset clears placements and starts a fresh run.

Switch views during flight or replay. **Flight** shows the selected ship’s trail and vectors. **Clean** hides diagnostics. **Sensors** connects the selected ship to every neighbor currently within sensing range. **Fleet** draws each ship’s current velocity as a one-second displacement. Use Save flight after stepping to include placements in the recording.

## Viewer controls

| Control | Action |
| --- | --- |
| Right-click empty space | Set the shared destination at the next simulation tick |
| Left-click a ship in Inspect mode | Inspect that ship and start its trajectory trail |
| Middle-drag / WASD | Pan |
| Wheel | Zoom around the pointer |
| Space / Pause | Pause or resume |
| Step | Pause and advance exactly one physics tick |
| Environment / population | Start a fresh seeded experiment |
| Behavior sliders / presets | Queue weights for the next tick |
| Save flight / Replay saved | Save applied commands and replay them from the initial seed |

The clock separates **requested** from **achieved** simulation speed. The viewer budgets approximately 8 ms per frame for stepping; one expensive tick can exceed that budget. Its catch-up backlog is bounded to keep controls responsive. Headless mode runs uncapped unless `--pace` is supplied, and `Ctrl+C` stops at a tick boundary. Rendering never changes the timestep.

Blue arrows show actual velocity, green arrows show desired velocity, amber arrows show gravity scaled by 20, and white arrows show forward thrust. Arrow lengths have different units; they are diagnostic overlays, not a single physical scale. Decisions describe the input to the most recently completed tick. The trail stores at most 256 samples for the selected ship.

Saving writes one `last-flight.json` in Godot's user-data directory; the interface shows its full location. Saving again overwrites that file. Copy it elsewhere to keep multiple flights. Recordings contain only applied commands, so edits queued while paused are saved after stepping. Reset before editing a replay. The command-line runner can replay viewer recordings and compare state hashes.

## Experiments

```bash
dotnet run --project SummerCivilization/Runner -c Release -- benchmark --csv benchmark.csv
dotnet run --project SummerCivilization/Runner -c Release -- compare --csv comparison.csv
dotnet run --project SummerCivilization/Runner -c Release -- run --agents 1000 --dense --pace 1
dotnet run --project SummerCivilization/Runner -c Release -- --help
```

`benchmark` measures 100, 1,000, and 10,000 agents at normal (9 m) and dense (1.5 m) initial spacing, after warm-up. It defaults to 120 measured ticks and excludes metric collection from tick timing. It measures the opening flight, not the cost of every later swarm configuration. `compare` runs guidance alone and flocking over seeds 1–5 for 3,600 ticks each. Both produce CSV when requested.

Metrics include mean distance to the shared destination, mean speed, velocity alignment among moving ships, mean distance of pairs within sensor range, unique overlapping pairs, and arrived ships (within the arrival radius and below 0.2 m/s). With no qualifying neighbors or moving ships, corresponding means/alignment are reported as zero. Overlaps are instantaneous pairs, not cumulative collision events. CSV also includes wall time, throughput, allocations, managed memory, process working set, and a state fingerprint. Normal run timings include sampling/CSV overhead; benchmark timings isolate stepping.

Sample scenarios are editable JSON. Unknown properties and invalid physical parameters fail explicitly. Different seeds reproduce different initial headings and small spawn jitter. Use `scenario --scenario vacuum --output FILE` to regenerate a complete example. Scenario files specify experiments; they are not persistent-world checkpoints.

## Architecture and physics

- **Core:** .NET-only array state, stable IDs, fixed ticks, local sensing, steering, control, integration, metrics, and recordings. No engine references, global randomness, or wall-clock input.
- **Runner:** JSON input, CSV output, command replay, pacing, benchmarks, and comparisons.
- **Viewer:** one batched ship mesh, UI, bounded trails, and input commands. No Godot rigid bodies or per-ship nodes.
- **Tests:** a dependency-free executable regression suite, deliberately runnable without a test-framework package restore.

`Simulation(Scenario)` initializes a seeded experiment. `Enqueue(SimulationCommand)` schedules destination or weight changes; commands at the same tick apply in insertion order. `Advance()` completes one tick. `Ships`/`Decisions` expose read-only spans valid until advancing; `Snapshot()` creates an independent observation copy. `Recording()` captures the scenario, applied commands, and end tick. `Simulation.Replay()` initializes replay and leaves advancement to the caller. Fingerprints diagnose same-runtime replay; cross-platform bitwise identity is not promised. Custom behavior/force implementations must be deterministic themselves and are not serialized by the built-in recording format.

Every tick reads the same previous-state array before swapping the next-state buffer. A linked spatial grid avoids allocating neighbor lists. Local interactions still become quadratic when all ships share a sensing neighborhood; sector boundaries do not artificially cut off sensing.

Guidance solves a conservative braking-distance constraint including a finite half-turn time. Flocking modifies desired velocity. The controller points toward required acceleration, gates thrust until aligned, and uses bounded yaw torque. Semi-implicit Euler updates velocities before positions at 1/60 second. Ship heading uses radians, with local forward along +X. Core units are meters, seconds, kilograms, newtons, and newton-meters; screen Y increases downward.

Sectors are coordinates in one continuous, unbounded plane. The initial viewport shows adjoining sectors, but neither movement nor sensing wraps or teleports. The gravity scenario places a softened fixed source in the neighboring sector; its field naturally influences the surrounding space. The source is a force field, not a solid obstacle. There is no fuel depletion, drag, speed clipping, impact response, or mutual ship gravity.

`IBehaviorPolicy`, `IActuatorModel`, and `IEnvironmentalForce` are extension boundaries for future experiments. Fuel, changing mass, additional thrusters, and richer fields can extend these layers; physical state and recording formats will need explicit versioning when such state is introduced. Arbitrary code generation is intentionally not enabled by these in-process interfaces.

## Next research stages

1. Checkpoints and an ecology of resource collection, survival costs, and reproduction.
2. Evaluation and inheritance of existing policies, with retained experiment histories.
3. Earned compute credits funding isolated AI code-generation and evaluation jobs. Generated code must execute outside the trusted process with bounded time, memory, and capabilities.
4. Attachable viewers, expanded worlds, and measured parallelism.

More hardware can buy population, faster simulated time, or more adaptation experiments. It does not automatically guarantee richer behavior or millennia per second. The current laboratory establishes a measurable basis for those decisions while leaving the original Unity prototype intact.
