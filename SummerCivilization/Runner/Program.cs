using System.Diagnostics;
using System.Globalization;
using SummerCivilization.Core;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
try
{
    if (args.Length == 0 || args[0] is "help" or "--help")
    {
        Console.WriteLine("""
        Summer Civilization · flight laboratory
          run       [--scenario vacuum|gravity|FILE] [--agents N] [--seed N] [--ticks N]
                    [--guidance-only] [--dense] [--csv FILE] [--record FILE] [--pace SPEED]
          replay    --input FILE [--csv FILE]
          benchmark [--ticks N] [--csv FILE]
          compare   [--ticks N] [--agents N] [--csv FILE]
          scenario  --scenario vacuum|gravity --output FILE

        run defaults: 100 ships, seed 42, 3600 ticks; runs as fast as possible.
        --pace 1 caps at real time; --pace 10 caps at ten simulated seconds per second.
        benchmark: 100/1,000/10,000 ships, normal and dense spacing; default 120 measured ticks.
        compare: guidance alone versus flocking over seeds 1..5; default 3600 ticks each.
        Ctrl+C stops at a tick boundary and saves requested output.
        """);
        return 0;
    }
    string verb = args[0];
    var allowed = verb switch
    {
        "run" => new[] { "scenario", "agents", "seed", "ticks", "guidance-only", "dense", "csv", "record", "pace" },
        "replay" => ["input", "csv"],
        "benchmark" => ["ticks", "csv"],
        "compare" => ["ticks", "agents", "csv"],
        "scenario" => ["scenario", "output"],
        _ => throw new ArgumentException($"Unknown command '{verb}'. Use --help.")
    };
    var options = new Dictionary<string, string>();
    for (int i = 1; i < args.Length; i++)
    {
        string key = args[i].StartsWith("--", StringComparison.Ordinal) ? args[i][2..] : "";
        if (!allowed.Contains(key)) throw new ArgumentException($"Unknown option '{args[i]}'.");
        string value = key is "guidance-only" or "dense" ? "true" : ++i < args.Length ? args[i] : throw new ArgumentException($"Missing value for --{key}.");
        if (!options.TryAdd(key, value)) throw new ArgumentException($"Duplicate --{key}.");
    }
    string Get(string name, string fallback) => options.GetValueOrDefault(name, fallback);
    string Required(string name) => options.TryGetValue(name, out var value) ? value : throw new ArgumentException($"Missing --{name}.");
    int Positive(string name, int fallback)
    {
        if (!int.TryParse(Get(name, fallback.ToString()), out int result) || result <= 0) throw new ArgumentException($"--{name} must be a positive integer.");
        return result;
    }
    Scenario ReadScenario() => Get("scenario", "vacuum") switch
    {
        "vacuum" => Scenario.Vacuum,
        "gravity" => Scenario.Gravity,
        var path => ExperimentJson.Read<Scenario>(path)
    };
    using var csv = options.TryGetValue("csv", out var csvPath) ? new StreamWriter(csvPath) : null;
    csv?.WriteLine("experiment,seed,spacing,weights,tick,simulation_seconds,agents,arrival_error,mean_speed,velocity_alignment,neighbor_distance,neighbor_pairs,overlap_pairs,arrived,wall_seconds,ticks_per_second,simulation_speed,allocated_bytes,managed_bytes,working_set_bytes,state_hash");
    bool stopped = false;
    Console.CancelKeyPress += (_, e) => { e.Cancel = true; stopped = true; };
    if (verb == "scenario")
    {
        var scenario = ReadScenario(); scenario.Validate();
        ExperimentJson.Write(Required("output"), scenario);
        return 0;
    }
    if (verb is "run" or "replay")
    {
        Simulation simulation;
        long endTick;
        if (verb == "replay")
        {
            var recording = ExperimentJson.Read<ExperimentRecording>(Required("input"));
            simulation = Simulation.Replay(recording); endTick = recording.EndTick;
        }
        else
        {
            var scenario = ReadScenario();
            scenario = scenario with
            {
                AgentCount = Positive("agents", scenario.AgentCount),
                Seed = int.Parse(Get("seed", scenario.Seed.ToString())),
                Weights = options.ContainsKey("guidance-only") ? BehaviorWeights.GuidanceOnly : scenario.Weights,
                SpawnSpacing = options.ContainsKey("dense") ? 1.5 : scenario.SpawnSpacing
            };
            simulation = new(scenario); endTick = Positive("ticks", 3600);
        }
        double pace = double.Parse(Get("pace", "0"));
        if (!double.IsFinite(pace) || pace < 0) throw new ArgumentException("--pace must be finite and nonnegative.");
        var timer = Stopwatch.StartNew();
        long allocated = GC.GetTotalAllocatedBytes();
        Emit(simulation, verb, 0, 0, 0, csv);
        while (simulation.Tick < endTick && !stopped)
        {
            simulation.Advance();
            if (pace > 0)
            {
                while (simulation.Time / pace - timer.Elapsed.TotalSeconds > 0.002 && !stopped)
                    Thread.Sleep((int)Math.Min(20, (simulation.Time / pace - timer.Elapsed.TotalSeconds) * 1000));
            }
            if (simulation.Tick % 60 == 0 && simulation.Tick < endTick && csv is not null)
                Emit(simulation, verb, timer.Elapsed.TotalSeconds, simulation.Tick, GC.GetTotalAllocatedBytes() - allocated, csv, false);
        }
        Emit(simulation, verb, timer.Elapsed.TotalSeconds, simulation.Tick, GC.GetTotalAllocatedBytes() - allocated, csv);
        if (options.TryGetValue("record", out var recordPath)) ExperimentJson.Write(recordPath, simulation.Recording());
        return 0;
    }
    if (verb == "benchmark")
    {
        int ticks = Positive("ticks", 120);
        new Simulation(Scenario.Vacuum).Advance(1200); // Warm the shared controller and policy before comparing population sizes.
        foreach (int count in new[] { 100, 1000, 10000 })
        foreach (double spacing in new[] { 9.0, 1.5 })
        {
            if (stopped) return 0;
            var simulation = new Simulation(Scenario.Vacuum with { AgentCount = count, SpawnSpacing = spacing });
            simulation.Advance(10); // JIT and spatial-grid warm-up excluded from timing.
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            var timer = Stopwatch.StartNew();
            long startTick = simulation.Tick;
            for (int i = 0; i < ticks && !stopped; i++) simulation.Advance();
            timer.Stop();
            Emit(simulation, "benchmark", timer.Elapsed.TotalSeconds, simulation.Tick - startTick,
                GC.GetAllocatedBytesForCurrentThread() - allocated, csv);
        }
        return 0;
    }
    for (int seed = 1; seed <= 5 && !stopped; seed++)
    foreach (bool flock in new[] { false, true })
    {
        var simulation = new Simulation(Scenario.Vacuum with
        {
            Seed = seed, AgentCount = Positive("agents", 100), Weights = flock ? new() : BehaviorWeights.GuidanceOnly
        });
        long allocated = GC.GetTotalAllocatedBytes();
        var timer = Stopwatch.StartNew();
        int ticks = Positive("ticks", 3600);
        for (int i = 0; i < ticks && !stopped; i++) simulation.Advance();
        timer.Stop();
        Emit(simulation, "compare", timer.Elapsed.TotalSeconds, simulation.Tick, GC.GetTotalAllocatedBytes() - allocated, csv);
    }
    return 0;
}
catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or System.Text.Json.JsonException or FormatException or OverflowException or InvalidOperationException)
{
    Console.Error.WriteLine($"Error: {ex.Message}");
    return 1;
}

static void Emit(Simulation simulation, string experiment, double elapsed, long measuredTicks, long allocated, StreamWriter? csv, bool print = true)
{
    var m = simulation.Measure();
    double ticksPerSecond = elapsed > 0 ? measuredTicks / elapsed : 0;
    string weights = simulation.Weights == BehaviorWeights.GuidanceOnly ? "guidance" : "flocking";
    if (print) Console.WriteLine($"{experiment,-9} {simulation.Count,6} ships | seed {simulation.InitialScenario.Seed} | spacing {simulation.InitialScenario.SpawnSpacing:F1} | {weights,-8} | tick {m.Tick} | error {m.MeanArrivalError:F2} | alignment {m.VelocityAlignment:F3} | overlaps {m.OverlapPairs} | {ticksPerSecond:F1} ticks/s ({ticksPerSecond * simulation.TimeStep:F2}x) | state {StateFingerprint.Compute(simulation):X16}");
    csv?.WriteLine(string.Join(',', experiment, simulation.InitialScenario.Seed, simulation.InitialScenario.SpawnSpacing, weights,
        m.Tick, m.SimulationSeconds, m.Agents, m.MeanArrivalError, m.MeanSpeed, m.VelocityAlignment, m.MeanNeighborDistance,
        m.NeighborPairs, m.OverlapPairs, m.Arrived, elapsed, ticksPerSecond, ticksPerSecond * simulation.TimeStep, allocated,
        GC.GetTotalMemory(false), Environment.WorkingSet, StateFingerprint.Compute(simulation).ToString("X16")));
}
