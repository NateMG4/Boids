# Initial validation · 2026-09-06

Validated on Windows, Intel Core i7-12800H, .NET 8.0.30 / SDK 8.0.300. The rendered viewer used Godot 4.3 .NET and an NVIDIA RTX 3070 Ti Laptop GPU. Simulation stepping is single-threaded and does not use the GPU.

## Checks completed

- Debug and Release compilation; final Debug solution build has zero warnings/errors.
- All 11 executable regression groups pass, including 32 single-ship arrival cases, inertial coasting, mass-dependent acceleration, actuator limits, actual flip-and-brake behavior, softened gravity, negative sector coordinates, spatial sensing versus brute force, and a 7,200-tick gravity run.
- Recorded destination/weight commands replay identically despite irregular viewer-style tick batches and intervening observation/metric reads.
- Godot headless smoke run and a rendered screenshot run both completed. A real viewer-generated 240-tick recording reproduced fingerprint `AA3AFB8F623EBE33` in the command-line runner.
- The published framework-dependent runner successfully executes and replays JSON scenarios on Windows. Linux execution remains unverified: this sandbox cannot enumerate WSL distributions.
- Viewer layout was rendered and inspected, including the ship batch, gravity source, overlays, inspector, and recording controls. The Godot process reported host certificate-store/shader-cache access restrictions in this sandbox; rendering and replay still completed.

Re-run core checks with `dotnet run --project SummerCivilization/Tests -c Release`. See the README for launch and experiment commands. Smoke testing the actual Godot host is available after building the viewer:

```text
GODOT_EXECUTABLE --headless --path ABSOLUTE_VIEWER_PATH --log-file ABSOLUTE_LOG_PATH -- --smoke-test ABSOLUTE_OUTPUT_DIRECTORY
```

Omit `--headless` and append `--capture` to save a rendered PNG. The smoke test advances 240 ticks, saves and verifies a replay, prints `VIEWER_SMOKE_OK`, and exits. Do not combine `--headless` with `--capture`.

## Opening-flight benchmark

Seed 42, flocking enabled, 1/60-second ticks. Shared code is warmed with a separate 1,200-tick run; each sample also runs 10 warm-up ticks before timing 120 ticks. Metric collection is outside the timing. These short samples describe the opening flight, not steady-state maximum capacity. Timing varies with CPU load, thermals, density, and later convergence.

| Ships | Initial spacing | Ticks / real second | Simulated seconds / real second |
| ---: | ---: | ---: | ---: |
| 100 | 9 m | 14,155 | 235.91× |
| 100 | 1.5 m | 10,461 | 174.35× |
| 1,000 | 9 m | 1,159 | 19.32× |
| 1,000 | 1.5 m | 256 | 4.27× |
| 10,000 | 9 m | 127 | 2.12× |
| 10,000 | 1.5 m | 6.7 | 0.112× |

Each measured stepping interval allocated 40 managed bytes, including its stopwatch. At the end of the dense 10,000-ship case, about 3.29 million unique pairs were within sensor range. The cost of inspecting actual neighbors dominates that case; a spatial grid cannot remove those interactions without changing the model. This is the clearest next scaling question, before adding threads or lowering physical fidelity.

## Guidance versus flocking

100 ships, five seeds, 3,600 ticks (60 simulated seconds) per experiment. Metrics below are final observations, not cumulative collisions.

| Policy | Mean arrival error across seeds | Final overlap pairs | Interpretation |
| --- | ---: | ---: | --- |
| Guidance only | approximately 0.17 m | 4,950 in every seed | All 100 ships seek the same point and overlap. |
| Default flocking | approximately 15.19 m | 19–29 | Separation produces a distributed group near the destination; precision and some overlaps remain unresolved. |

The result demonstrates a real tradeoff produced by local rules. It is not proof of collision-free navigation or long-term self-organization. Changing the destination repeatedly, testing environmental disturbances, and tracking group structure over longer runs are supported experiments to conduct next.

Raw local CSVs, replay files, the portable runner, logs, and screenshots are in the ignored `artifacts/` directory. The reusable commands, source, scenarios, and this record are versionable project files.
