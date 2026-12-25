using Godot;
using SummerCivilization.Core;
using System.Diagnostics;
using V = SummerCivilization.Core.Vec2;

public partial class FlightLab : Node2D
{
    private readonly Color ink = new("d9e9f2"), muted = new("7e98ac"), teal = new("57e3bb"), amber = new("ffbf69");
    private Simulation simulation = new(Scenario.Vacuum with { AgentCount = 10 });
    private MultiMesh batch = null!;
    private Camera2D camera = null!;
    private Label telemetry = null!, inspector = null!, status = null!, modeLabel = null!, clockLabel = null!;
    private Button pauseButton = null!;
    private OptionButton scenarioPicker = null!, populationPicker = null!;
    private HSlider separation = null!, alignment = null!, cohesion = null!;
    private readonly Queue<Vector2> trail = new();
    private bool paused, syncing;
    private enum Tool { Inspect, Ship, Well }
    private enum ViewMode { Flight, Clean, Sensors, Velocity }
    private OptionButton toolPicker = null!, viewPicker = null!, strengthPicker = null!;
    private readonly List<Vector2> placements = new();
    private Tool ActiveTool => (Tool)toolPicker.Selected;
    private ViewMode View => (ViewMode)viewPicker.Selected;
    private int selected, frames;
    private double requestedSpeed = 1, accumulated, metricsElapsed, lastTime, wallElapsed;
    private double measuredSpeed;
    private string? smokeDirectory;
    private bool capture;
    private string recordingPath = "";
    private ExperimentRecording? replay;
    private readonly Stopwatch frameBudget = new();

    public override void _Ready()
    {
        camera = new Camera2D { Position = new(-35, 120), Zoom = new(2.8f, 2.8f), PositionSmoothingEnabled = false };
        AddChild(camera);
        CreateBatch();
        CreateInterface();
        recordingPath = ProjectSettings.GlobalizePath("user://last-flight.json");
        var args = OS.GetCmdlineUserArgs();
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--smoke-test" && i + 1 < args.Length) smokeDirectory = args[++i];
            else if (args[i] == "--capture") capture = true;
        }
        if (capture && DisplayServer.GetName() == "headless")
        {
            GD.PushError("--capture requires a rendered window; omit --headless.");
            GetTree().Quit(1); return;
        }
        if (smokeDirectory is not null)
        {
            Directory.CreateDirectory(smokeDirectory);
            recordingPath = Path.Combine(smokeDirectory, "viewer-recording.json");
            scenarioPicker.Select(1);
            Reset(Scenario.Gravity with { AgentCount = populationPicker.GetSelectedId() });
            simulation.Enqueue(new(0, CommandKind.AddShip, Position: new V(-95, 120)));
            simulation.Enqueue(new(30, CommandKind.AddWell, Well: new GravitySource(new V(30, 80))));
            simulation.Enqueue(new(12, CommandKind.Destination, new V(100, 110)));
            simulation.Enqueue(new(103, CommandKind.Weights, Weights: new(2, 0.5, 0.1)));
        }
        RefreshMetrics();
    }

    private void CreateBatch()
    {
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = new[] { new Vector3(2.2f, 0, 0), new Vector3(-1.5f, -1.1f, 0), new Vector3(-1.5f, 1.1f, 0) };
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        batch = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform2D, UseColors = true, Mesh = mesh, InstanceCount = simulation.Count };
        AddChild(new MultiMeshInstance2D { Multimesh = batch, ZIndex = 1 });
    }

    private void CreateInterface()
    {
        var layer = new CanvasLayer(); AddChild(layer);
        var root = new Control { MouseFilter = Control.MouseFilterEnum.Ignore };
        root.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect); layer.AddChild(root);
        var theme = new Theme { DefaultFontSize = 15 };
        theme.SetColor("font_color", "Label", ink);
        theme.SetColor("font_color", "Button", ink);
        theme.SetColor("font_color", "CheckButton", ink);
        foreach (string type in new[] { "Button", "OptionButton" })
        {
            theme.SetStylebox("normal", type, Box(new("15283b"), new("2b465c")));
            theme.SetStylebox("hover", type, Box(new("213d50"), teal));
            theme.SetStylebox("pressed", type, Box(new("294b59"), teal));
        }
        root.Theme = theme;
        var panel = new PanelContainer { OffsetLeft = 20, OffsetTop = 20, OffsetRight = 320, OffsetBottom = 880 };
        panel.AddThemeStyleboxOverride("panel", Box(new("0b1726"), new("24394c"), 18));
        root.AddChild(panel);
        var scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        panel.AddChild(scroll);
        var column = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        column.AddThemeConstantOverride("separation", 4); scroll.AddChild(column);
        column.AddChild(Text("SUMMER CIVILIZATION", 13, teal));
        column.AddChild(Text("Flight laboratory", 27, ink));
        column.AddChild(Text("01 / LOCAL RULES, SHARED SPACE", 11, muted));
        column.AddChild(new HSeparator());
        column.AddChild(Text("ENVIRONMENT", 12, muted));
        scenarioPicker = new OptionButton(); scenarioPicker.AddItem("Vacuum crossing"); scenarioPicker.AddItem("Gravity crossing");
        scenarioPicker.ItemSelected += _ => Restart(); column.AddChild(scenarioPicker);
        populationPicker = new OptionButton();
        foreach (int count in new[] { 1, 2, 5, 10, 20, 50, 100, 1000, 10000 }) populationPicker.AddItem($"{count:N0} ships", count);
        populationPicker.Select(populationPicker.GetItemIndex(10));
        populationPicker.ItemSelected += _ => Restart(); column.AddChild(populationPicker);
        var transport = new HBoxContainer(); column.AddChild(transport);
        pauseButton = MakeButton("Pause", TogglePause); transport.AddChild(pauseButton);
        transport.AddChild(MakeButton("Step", () => { SetPaused(true); Step(); }));
        transport.AddChild(MakeButton("Reset", Restart));
        column.AddChild(Text("WORKSPACE", 12, teal));
        toolPicker = new OptionButton();
        toolPicker.AddItem("Inspect ship");
        toolPicker.AddItem("Add ship");
        toolPicker.AddItem("Add gravity well");
        column.AddChild(toolPicker);
        strengthPicker = new OptionButton { Visible = false };
        strengthPicker.AddItem("Weak · 500", 500);
        strengthPicker.AddItem("Standard · 2,500", 2500);
        strengthPicker.AddItem("Strong · 10,000", 10000);
        strengthPicker.Select(1);
        column.AddChild(strengthPicker);
        toolPicker.ItemSelected += _ => strengthPicker.Visible = ActiveTool == Tool.Well;
        viewPicker = new OptionButton();
        viewPicker.AddItem("Flight · trail and forces");
        viewPicker.AddItem("Clean · ships and target");
        viewPicker.AddItem("Sensors · nearby ships");
        viewPicker.AddItem("Fleet · velocity vectors");
        column.AddChild(viewPicker);
        column.AddChild(new HSeparator());
        column.AddChild(Text("SIMULATION SPEED", 12, muted));
        var speed = new OptionButton();
        foreach (string value in new[] { "1× real time", "5× requested", "20× requested", "As fast as possible" }) speed.AddItem(value);
        speed.ItemSelected += index => { requestedSpeed = index switch { 0 => 1, 1 => 5, 2 => 20, _ => 0 }; accumulated = 0; };
        column.AddChild(speed);
        clockLabel = Text("", 13, teal); column.AddChild(clockLabel);
        column.AddChild(new HSeparator());
        column.AddChild(Text("LOCAL BEHAVIOR", 12, muted));
        separation = AddSlider(column, "Separation", 1.4);
        alignment = AddSlider(column, "Alignment", 0.3);
        cohesion = AddSlider(column, "Cohesion", 0.15);
        var behaviors = new HBoxContainer(); column.AddChild(behaviors);
        behaviors.AddChild(MakeButton("Guidance only", () => SetWeights(BehaviorWeights.GuidanceOnly)));
        behaviors.AddChild(MakeButton("Flocking", () => SetWeights(new())));
        column.AddChild(new HSeparator());
        inspector = Text("", 13, ink); inspector.CustomMinimumSize = new(0, 118); column.AddChild(inspector);
        var recordings = new HBoxContainer(); column.AddChild(recordings);
        recordings.AddChild(MakeButton("Save flight", SaveRecording));
        recordings.AddChild(MakeButton("Replay saved", LoadRecording));
        status = Text("Ready to explore.", 12, muted); status.AutowrapMode = TextServer.AutowrapMode.WordSmart; column.AddChild(status);

        var top = new VBoxContainer { OffsetLeft = 350, OffsetTop = 28, OffsetRight = 1420, MouseFilter = Control.MouseFilterEnum.Ignore };
        root.AddChild(top);
        modeLabel = Text("", 14, teal); top.AddChild(modeLabel);
        telemetry = Text("", 16, ink); top.AddChild(telemetry);
        var help = Text("RIGHT CLICK  destination     LEFT CLICK  use tool     ESC  inspect     MIDDLE DRAG / WASD  pan     WHEEL  zoom     SPACE  pause", 13, muted);
        help.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.BottomLeft);
        help.OffsetLeft = 350; help.OffsetTop = -38; help.OffsetRight = 1420; help.OffsetBottom = -12;
        root.AddChild(help);
    }

    private static StyleBoxFlat Box(Color background, Color border, int padding = 8) => new()
    {
        BgColor = background, BorderColor = border, BorderWidthBottom = 1, BorderWidthLeft = 1, BorderWidthRight = 1, BorderWidthTop = 1,
        CornerRadiusBottomLeft = 8, CornerRadiusBottomRight = 8, CornerRadiusTopLeft = 8, CornerRadiusTopRight = 8,
        ContentMarginLeft = padding, ContentMarginRight = padding, ContentMarginTop = padding, ContentMarginBottom = padding
    };
    private static Label Text(string text, int size, Color color)
    {
        var label = new Label { Text = text, MouseFilter = Control.MouseFilterEnum.Ignore };
        label.AddThemeFontSizeOverride("font_size", size); label.AddThemeColorOverride("font_color", color); return label;
    }
    private static Button MakeButton(string text, Action action)
    {
        var button = new Button { Text = text, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        button.Pressed += action; return button;
    }
    private HSlider AddSlider(VBoxContainer parent, string name, double value)
    {
        var label = Text($"{name}    {value:F2}", 13, ink); parent.AddChild(label);
        var slider = new HSlider { MinValue = 0, MaxValue = 3, Step = 0.05, Value = value, CustomMinimumSize = new(0, 18) };
        slider.ValueChanged += v =>
        {
            label.Text = $"{name}    {v:F2}";
            if (!syncing) QueueWeights(new(separation.Value, alignment.Value, cohesion.Value));
        };
        parent.AddChild(slider); return slider;
    }

    private void SetWeights(BehaviorWeights weights)
    {
        syncing = true; separation.Value = weights.Separation; alignment.Value = weights.Alignment; cohesion.Value = weights.Cohesion; syncing = false;
        QueueWeights(weights);
    }
    private void QueueWeights(BehaviorWeights weights)
    {
        if (replay is not null) { status.Text = "Reset to edit a replay."; return; }
        simulation.Enqueue(new(simulation.Tick, CommandKind.Weights, Weights: weights));
        status.Text = paused ? "Behavior queued for the next tick." : "Behavior updated.";
    }
    private void Restart()
    {
        Reset((scenarioPicker.Selected == 0 ? Scenario.Vacuum : Scenario.Gravity) with { AgentCount = populationPicker.GetSelectedId() });
    }
    private void Reset(Scenario scenario)
    {
        simulation = new(scenario); replay = null; batch.InstanceCount = simulation.Count;
        placements.Clear();
        toolPicker.Select(0);
        strengthPicker.Hide();
        selected = 0; trail.Clear(); accumulated = 0; wallElapsed = 0; lastTime = 0; measuredSpeed = 0;
        float zoom = simulation.Count > 1000 ? 0.65f : simulation.Count > 100 ? 1.5f : 2.8f;
        camera.Zoom = new(zoom, zoom); camera.Position = new(-35, 120);
        syncing = true; separation.Value = scenario.Weights.Separation; alignment.Value = scenario.Weights.Alignment; cohesion.Value = scenario.Weights.Cohesion; syncing = false;
        SetPaused(false); status.Text = "New experiment · seed " + scenario.Seed; RefreshMetrics();
    }
    private void TogglePause() => SetPaused(!paused);
    private void SetPaused(bool value) { paused = value; accumulated = 0; pauseButton.Text = paused ? "Resume" : "Pause"; }

    private void Step()
    {
        if (replay is not null && simulation.Tick >= replay.EndTick) { SetPaused(true); return; }
        var previousWeights = simulation.Weights;
        simulation.Advance();
        placements.Clear();
        if (batch.InstanceCount != simulation.Count) batch.InstanceCount = simulation.Count;
        if (replay is not null || simulation.Weights != previousWeights)
        {
            syncing = true;
            separation.Value = simulation.Weights.Separation; alignment.Value = simulation.Weights.Alignment; cohesion.Value = simulation.Weights.Cohesion;
            syncing = false;
        }
        if (simulation.Tick % 6 == 0)
        {
            trail.Enqueue(ToGodot(simulation.Ships[selected].Position));
            while (trail.Count > 256) trail.Dequeue();
        }
    }

    public override void _Process(double delta)
    {
        frames++;
        wallElapsed += delta;
        if (smokeDirectory is not null)
        {
            if (simulation.Tick < 240) for (int i = 0; i < 8; i++) Step();
        }
        else if (!paused)
        {
            accumulated = Math.Min(accumulated + delta * requestedSpeed, Math.Max(0.25, requestedSpeed * 0.25));
            frameBudget.Restart();
            while ((requestedSpeed == 0 || accumulated >= simulation.TimeStep) && frameBudget.Elapsed.TotalMilliseconds < 8)
            {
                Step();
                if (paused) break;
                if (requestedSpeed > 0) accumulated -= simulation.TimeStep;
            }
        }
        if (Input.IsPhysicalKeyPressed(Key.W)) camera.Position += Vector2.Up * (float)(delta * 300 / camera.Zoom.X);
        if (Input.IsPhysicalKeyPressed(Key.S)) camera.Position += Vector2.Down * (float)(delta * 300 / camera.Zoom.X);
        if (Input.IsPhysicalKeyPressed(Key.A)) camera.Position += Vector2.Left * (float)(delta * 300 / camera.Zoom.X);
        if (Input.IsPhysicalKeyPressed(Key.D)) camera.Position += Vector2.Right * (float)(delta * 300 / camera.Zoom.X);
        for (int i = 0; i < simulation.Count; i++)
        {
            var ship = simulation.Ships[i];
            batch.SetInstanceTransform2D(i, new Transform2D((float)ship.Heading, ToGodot(ship.Position)));
            var color = i == selected ? Colors.White : simulation.SectorAt(ship.Position).X >= 0 ? teal : new Color("85b7e4");
            batch.SetInstanceColor(i, color);
        }
        metricsElapsed += delta;
        if (metricsElapsed >= 0.5)
        {
            measuredSpeed = (simulation.Time - lastTime) / Math.Max(wallElapsed, 1e-9);
            lastTime = simulation.Time; wallElapsed = 0; metricsElapsed = 0;
            RefreshMetrics();
        }
        UpdateInspector(); QueueRedraw();
        if (smokeDirectory is not null && simulation.Tick >= 240 && frames > 32) FinishSmoke();
    }

    private void RefreshMetrics()
    {
        var metrics = simulation.Measure();
        modeLabel.Text = $"{simulation.Wells.Count} WELLS    /    {simulation.InitialScenario.Name.ToUpperInvariant()}    /    {(replay is null ? "LIVE EXPERIMENT" : "RECORDED FLIGHT")}";
        telemetry.Text = $"{simulation.Count:N0} ships     {metrics.MeanArrivalError:F1} m arrival error     {metrics.VelocityAlignment:F2} alignment\n{metrics.MeanNeighborDistance:F1} m neighbor distance     {metrics.OverlapPairs:N0} overlap pairs     {System.Environment.WorkingSet / 1048576:N0} MB process";
        clockLabel.Text = $"{simulation.Time:F1} s elapsed  ·  {measuredSpeed:F2}× achieved\n{measuredSpeed / simulation.TimeStep:F0} ticks/s  ·  tick {simulation.Tick:N0}";
    }
    private void UpdateInspector()
    {
        var ship = simulation.Ships[selected]; var decision = simulation.Decisions[selected]; var sector = simulation.SectorAt(ship.Position);
        inspector.Text = $"SHIP {ship.Id:0000}  /  SECTOR {sector.X}, {sector.Y}\n" +
            $"Speed                {ship.Velocity.Length:F2} m/s\nDesired speed   {decision.DesiredVelocity.Length:F2} m/s\n" +
            $"Thrust               {decision.Actuators.Thrust:F2} N\nTorque              {decision.Actuators.Torque:F2} N·m\nNeighbors         {decision.Neighbors}\n" +
            $"Gravity              {decision.Gravity.Length:F3} m/s²";
    }

    public override void _UnhandledInput(InputEvent input)
    {
        if (input is InputEventKey { Pressed: true, PhysicalKeycode: Key.Escape })
        {
            toolPicker.Select(0);
            strengthPicker.Hide();
        }
        if (input is InputEventKey key && key.Pressed && !key.Echo && key.PhysicalKeycode == Key.Space) TogglePause();
        if (input is InputEventMouseMotion motion && (motion.ButtonMask & MouseButtonMask.Middle) != 0)
            camera.Position -= motion.Relative / camera.Zoom;
        if (input is not InputEventMouseButton mouse || !mouse.Pressed) return;
        if (mouse.ButtonIndex is MouseButton.WheelUp or MouseButton.WheelDown)
        {
            var before = GetGlobalMousePosition();
            float zoom = Mathf.Clamp(camera.Zoom.X * (mouse.ButtonIndex == MouseButton.WheelUp ? 1.15f : 1 / 1.15f), 0.15f, 15);
            camera.Zoom = new(zoom, zoom); camera.ForceUpdateScroll(); camera.Position += before - GetGlobalMousePosition();
        }
        if (mouse.ButtonIndex == MouseButton.Right && replay is null)
        {
            var point = GetGlobalMousePosition();
            simulation.Enqueue(new(simulation.Tick, CommandKind.Destination, new V(point.X, point.Y)));
            status.Text = paused ? "Destination queued for the next tick." : "Destination updated.";
        }
        if (mouse.ButtonIndex == MouseButton.Left)
        {
            var point = GetGlobalMousePosition();
            if (ActiveTool != Tool.Inspect)
            {
                if (replay is not null) { status.Text = "Reset to edit a replay."; return; }
                var position = new V(point.X, point.Y);
                if (ActiveTool == Tool.Ship)
                    simulation.Enqueue(new(simulation.Tick, CommandKind.AddShip, Position: position));
                else
                    simulation.Enqueue(new(simulation.Tick, CommandKind.AddWell,
                        Well: new GravitySource(position, strengthPicker.GetSelectedId())));
                placements.Add(point);
                status.Text = paused ? "Step or resume to apply placements." : "Placed in simulation.";
                return;
            }
            double nearest = 400 / (camera.Zoom.X * camera.Zoom.X); int found = -1;
            foreach (var ship in simulation.Ships)
            {
                double distance = (ship.Position - new V(point.X, point.Y)).LengthSquared;
                if (distance < nearest) { nearest = distance; found = ship.Id; }
            }
            if (found >= 0 && found != selected) { selected = found; trail.Clear(); }
        }
    }

    public override void _Draw()
    {
        if (camera is null) return;
        var size = GetViewportRect().Size / camera.Zoom;
        var bounds = new Rect2(camera.Position - size / 2, size);
        double sectorSize = simulation.InitialScenario.SectorSize;
        float width = 1 / camera.Zoom.X;
        for (double x = Math.Floor(bounds.Position.X / sectorSize) * sectorSize; x < bounds.End.X; x += sectorSize)
        {
            DrawLine(new((float)x, bounds.Position.Y), new((float)x, bounds.End.Y), new("26384a"), width);
        }
        for (double y = Math.Floor(bounds.Position.Y / sectorSize) * sectorSize; y < bounds.End.Y; y += sectorSize)
            DrawLine(new(bounds.Position.X, (float)y), new(bounds.End.X, (float)y), new("26384a"), width);
        foreach (var placement in placements)
            DrawArc(placement, 7 * width, 0, Mathf.Tau, 24, Colors.White, width);
        if (ActiveTool != Tool.Inspect && replay is null)
        {
            var cursor = GetGlobalMousePosition();
            bool well = ActiveTool == Tool.Well;
            DrawArc(cursor, well ? 15 : 4, 0, Mathf.Tau, 48, well ? amber : teal, width);
        }
        foreach (var source in simulation.Wells)
        {
            var position = ToGodot(source.Position);
            DrawCircle(position, (float)source.Softening, new Color(1, 0.65f, 0.3f, 0.08f));
            DrawArc(position, (float)source.Softening, 0, Mathf.Tau, 64, amber, width);
            DrawArc(position, (float)source.Softening * 2, 0, Mathf.Tau, 64, new Color(1, 0.65f, 0.3f, 0.18f), width);
            DrawCircle(position, 2, amber);
        }
        var destination = ToGodot(simulation.Destination);
        DrawArc(destination, 5, 0, Mathf.Tau, 32, teal, width);
        DrawLine(destination + Vector2.Left * 8, destination + Vector2.Right * 8, teal, width);
        DrawLine(destination + Vector2.Up * 8, destination + Vector2.Down * 8, teal, width);
        var ship = simulation.Ships[selected]; var point = ToGodot(ship.Position);
        DrawArc(point, 4, 0, Mathf.Tau, 24, Colors.White, width);
        if (View == ViewMode.Clean) return;
        if (View == ViewMode.Sensors)
        {
            float radius = (float)simulation.Parameters.SensorRadius;
            DrawCircle(point, radius, new Color(0.3f, 0.9f, 0.8f, 0.07f));
            DrawArc(point, radius, 0, Mathf.Tau, 64, teal, width);
            foreach (var other in simulation.Ships)
            {
                if (other.Id != selected && (other.Position - ship.Position).LengthSquared <= radius * radius)
                    DrawLine(point, ToGodot(other.Position), teal, width);
            }
            return;
        }
        if (View == ViewMode.Velocity)
        {
            foreach (var other in simulation.Ships)
                if (other.Velocity.LengthSquared > 0)
                    DrawLine(ToGodot(other.Position), ToGodot(other.Position + other.Velocity), teal, width);
            return;
        }
        if (trail.Count > 1) DrawPolyline(trail.ToArray(), new Color(0.5f, 0.7f, 0.95f, 0.5f), width, true);
        var decision = simulation.Decisions[selected];
        DrawLine(point, point + ToGodot(ship.Velocity), new("85b7e4"), width * 1.5f);
        DrawLine(point, point + ToGodot(decision.DesiredVelocity), teal, width);
        DrawLine(point, point + ToGodot(decision.Gravity * 20), amber, width * 2);
        DrawLine(point, point + ToGodot(V.FromAngle(ship.Heading) * decision.Actuators.Thrust), Colors.White, width);
    }

    private void SaveRecording()
    {
        try { ExperimentJson.Write(recordingPath, simulation.Recording()); status.Text = "Saved: " + recordingPath; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { status.Text = "Save failed: " + ex.Message; }
    }
    private void LoadRecording()
    {
        try
        {
            var recording = ExperimentJson.Read<ExperimentRecording>(recordingPath);
            var loaded = Simulation.Replay(recording);
            Reset(recording.Scenario); simulation = loaded; replay = recording;
            status.Text = "Replaying saved commands.";
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or System.Text.Json.JsonException or UnauthorizedAccessException)
        { status.Text = "Replay failed: " + ex.Message; }
    }
    private async void FinishSmoke()
    {
        string directory = smokeDirectory!; smokeDirectory = null; SetPaused(true); RefreshMetrics();
        ExperimentJson.Write(recordingPath, simulation.Recording());
        ulong expected = StateFingerprint.Compute(simulation);
        var recording = ExperimentJson.Read<ExperimentRecording>(recordingPath);
        var restored = Simulation.Replay(recording);
        while (restored.Tick < recording.EndTick) restored.Advance();
        if (StateFingerprint.Compute(restored) != expected) { GD.PushError("Viewer replay mismatch."); GetTree().Quit(1); return; }
        if (capture)
        {
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            var error = GetViewport().GetTexture().GetImage().SavePng(Path.Combine(directory, "flight-laboratory.png"));
            if (error != Error.Ok) { GD.PushError("Screenshot failed: " + error); GetTree().Quit(1); return; }
        }
        GD.Print($"VIEWER_SMOKE_OK tick={simulation.Tick} hash={expected:X16} ships={simulation.Count}");
        GetTree().Quit();
    }
    private static Vector2 ToGodot(V value) => new((float)value.X, (float)value.Y);
}
