// The generated maps (stage 66 of the architecture's migration): the SampleBot's offline probes D2_ACTMAP, D2_LEVELMAP, D2_ROOMS,
// D2_RAW, D2_PRESETS and D2_ACT2, moved verbatim from Program.cs (GoalHost.Run.cs at stage 65) with their comments; the
// environment variable's value is the command's argument, D2_SEED the option --seed, the console the context's output.
using D2Dotnet.Game;
using D2Dotnet.Maps;

namespace D2Dotnet.Tools.Commands;

/// <summary><c>d2dotnet map act &lt;Act3:3C4CF825:Nightmare&gt;</c> (was D2_ACTMAP).</summary>
public sealed class ActMapCommand : OfflineCommand
{
    /// <inheritdoc />
    public override string Name => "map act";

    /// <inheritdoc />
    public override string Usage => "<Act3:3C4CF825:Nightmare>: every generated level of the act, its bounds and exits";

    /// <inheritdoc />
    protected override int RequiredArguments => 1;

    /// <inheritdoc />
    protected override int Run(DiagnosticContext context, DiagnosticArguments arguments)
    {
        var game = context.Install;
        // "Act3:3C4CF825:Nightmare": every generated level of the act, its bounds and exits (where the map joins levels).
        var parts = arguments.At(0)!.Split(':');
        var generated = game.Maps.Generate(Convert.ToUInt32(parts[1], 16), Enum.Parse<Difficulty>(parts[2]), Enum.Parse<ActId>(parts[0]));
        foreach (var level in generated.Levels)
            context.Output.WriteLine($"{level.Id}: {level.Bounds}; exits {string.Join(", ", level.Exits.Select(e => $"{e.Kind} to {e.Destination} at {level.ToWorld(e.Position)}"))}");
        return 0;
    }
}

/// <summary><c>d2dotnet map level &lt;Act3:3C4CF825:Nightmare:GreatMarsh:x1,y1:x2,y2&gt;</c> (was D2_LEVELMAP).</summary>
public sealed class LevelMapCommand : OfflineCommand
{
    /// <inheritdoc />
    public override string Name => "map level";

    /// <inheritdoc />
    public override string Usage =>
        "<Act3:3C4CF825:Nightmare:GreatMarsh:x1,y1:x2,y2>: a path search between two world points of the level, and the level drawn a tile to a character";

    /// <inheritdoc />
    protected override int RequiredArguments => 1;

    /// <inheritdoc />
    protected override int Run(DiagnosticContext context, DiagnosticArguments arguments)
    {
        var game = context.Install;
        // "Act3:3C4CF825:Nightmare:GreatMarsh:x1,y1:x2,y2": a path search between two world points on the generated level,
        // and the level drawn a tile to a character (. some subtile walkable, # none, A and B the points).
        var parts = arguments.At(0)!.Split(':');
        var generated = game.Maps.Generate(Convert.ToUInt32(parts[1], 16), Enum.Parse<Difficulty>(parts[2]), Enum.Parse<ActId>(parts[0]));
        var lvl = generated[Enum.Parse<AreaId>(parts[3])];
        Point Pt(string t) => new(int.Parse(t.Split(',')[0]), int.Parse(t.Split(',')[1]));
        var (a, b) = (Pt(parts[4]), Pt(parts[5]));
        var g = new MapGrid(lvl);
        var found = g.FindPath(a, b);
        // What each point reaches on foot (subtile steps, diagonals only past two open sides, as FindPath walks).
        HashSet<Point> Reach(Point start)
        {
            var seen = new HashSet<Point> { start };
            var queue = new Queue<Point>([start]);
            while (queue.Count > 0)
            {
                var c = queue.Dequeue();
                for (var dy = -1; dy <= 1; dy++)
                    for (var dx = -1; dx <= 1; dx++)
                    {
                        var n = new Point(c.X + dx, c.Y + dy);
                        if ((dx, dy) == (0, 0) || !g.IsWalkable(n) || (dx != 0 && dy != 0 && (!g.IsWalkable(new Point(c.X + dx, c.Y)) || !g.IsWalkable(new Point(c.X, c.Y + dy)))))
                            continue;
                        if (seen.Add(n))
                            queue.Enqueue(n);
                    }
            }
            return seen;
        }
        var (fromA, fromB) = (Reach(a), Reach(b));
        context.Output.WriteLine($"{lvl.Id} {lvl.Bounds} origin {lvl.Origin}: A {a} walkable {g.IsWalkable(a)}, B {b} walkable {g.IsWalkable(b)}; path {(found is null ? "none" : $"{found.Count} steps, {found.Count(p => !g.HasRoomToStand(p))} of them without room to stand")}");
        for (var ty = lvl.Bounds.Top; ty < lvl.Bounds.Bottom; ty++)
        {
            var row = new System.Text.StringBuilder();
            for (var tx = lvl.Bounds.Left; tx < lvl.Bounds.Right; tx++)
            {
                var cells = Enumerable.Range(0, 25).Select(i => new Point(tx * 5 + i % 5, ty * 5 + i / 5)).ToList();
                var open = cells.Any(g.IsWalkable);
                row.Append(a.X / 5 == tx && a.Y / 5 == ty ? 'A' : b.X / 5 == tx && b.Y / 5 == ty ? 'B'
                    : cells.Any(fromA.Contains) ? 'a' : cells.Any(fromB.Contains) ? 'b' : open ? '.' : '#');
            }
            context.Output.WriteLine($"{ty * 5,5} {row}");
        }
        return 0;
    }
}

/// <summary><c>d2dotnet map rooms &lt;Area&gt; [--seed hex]</c> (was D2_ROOMS).</summary>
public sealed class RoomsCommand : OfflineCommand
{
    /// <inheritdoc />
    public override string Name => "map rooms";

    /// <inheritdoc />
    public override string Usage => "<Area> [--seed 3CF40E7A]: the generated rooms of an area: bounds, type, preset type, picked file";

    /// <inheritdoc />
    protected override int RequiredArguments => 1;

    /// <inheritdoc />
    protected override int Run(DiagnosticContext context, DiagnosticArguments arguments)
    {
        var game = context.Install;
        // The generated rooms of an area (seed 0x3CF40E7A unless --seed): bounds, type, preset type, picked file.
        var area = Enum.Parse<AreaId>(arguments.At(0)!);
        var seed = Seed(arguments);
        var level = game.Maps.Generate(seed, Difficulty.Normal, area.GetAct()).Find(area)!;
        context.Output.WriteLine($"{area}: {level.Bounds}, origin {level.Origin}");
        foreach (var r in level.Rooms)
            context.Output.WriteLine($"  tile {r.Bounds.X},{r.Bounds.Y} {r.Bounds.Width}x{r.Bounds.Height} type {r.Type} lvlprest {r.LevelPreset} file {r.MapFile}");
        return 0;
    }
}

/// <summary><c>d2dotnet map raw &lt;Area:x1,y1,x2,y2&gt; [--seed hex]</c> (was D2_RAW).</summary>
public sealed class RawCommand : OfflineCommand
{
    /// <inheritdoc />
    public override string Name => "map raw";

    /// <inheritdoc />
    public override string Usage => "<Area:x1,y1,x2,y2> [--seed 3CF40E7A]: the raw collision flags (hex) of an area's map over world subtiles";

    /// <inheritdoc />
    protected override int RequiredArguments => 1;

    /// <inheritdoc />
    protected override int Run(DiagnosticContext context, DiagnosticArguments arguments)
    {
        var game = context.Install;
        var output = context.Output;
        // The raw collision flags (hex) of an area's map over world subtiles "Area:x1,y1,x2,y2" (seed 0x3CF40E7A unless
        // --seed), and the room each row's first cell is in.
        var parts = arguments.At(0)!.Split(':');
        var rawArea = Enum.Parse<AreaId>(parts[0]);
        var c = parts[1].Split(',').Select(int.Parse).ToArray();
        var seed = Seed(arguments);
        var level = game.Maps.Generate(seed, Difficulty.Normal, rawArea.GetAct()).Find(rawArea)!;
        output.WriteLine($"{rawArea}: {level.Bounds}, collision {level.Collision}");
        output.Write("      ");
        for (var x = c[0]; x <= c[2]; x++)
            output.Write($"{x % 100,5}");
        output.WriteLine();
        for (var y = c[1]; y <= c[3]; y++)
        {
            output.Write($"{y,6}");
            for (var x = c[0]; x <= c[2]; x++)
            {
                var local = level.ToLocal(new Point(x, y));
                output.Write(level.Collision!.Contains(local.X, local.Y) ? $" {level.Collision[local]:X4}" : "    -");
            }
            output.WriteLine();
        }
        return 0;
    }
}

/// <summary><c>d2dotnet map presets &lt;Area&gt; [--seed hex]</c> (was D2_PRESETS).</summary>
public sealed class PresetsCommand : OfflineCommand
{
    /// <inheritdoc />
    public override string Name => "map presets";

    /// <inheritdoc />
    public override string Usage => "<Area> [--seed 3CF40E7A]: the object and monster presets the map places in an area";

    /// <inheritdoc />
    protected override int RequiredArguments => 1;

    /// <inheritdoc />
    protected override int Run(DiagnosticContext context, DiagnosticArguments arguments)
    {
        var game = context.Install;
        // The object and monster presets the map places in an area of the character's act (seed 0x3CF40E7A unless --seed).
        var area = Enum.Parse<AreaId>(arguments.At(0)!);
        var seed = Seed(arguments);
        var act = game.Maps.Generate(seed, Difficulty.Normal, area.GetAct());
        var level = act.Find(area);
        context.Output.WriteLine(level is null ? $"{area}: not generated" : $"{area}: {level.Presets.Count} presets");
        foreach (var p in level?.Presets ?? [])
            context.Output.WriteLine($"  {p.Kind} {p.ClassId} {(p.Kind == PresetKind.Object ? ((ObjectId)p.ClassId).ToString() : "")} at {p.Position}");
        return 0;
    }
}

/// <summary><c>d2dotnet map act2 &lt;seed&gt;</c> (was D2_ACT2).</summary>
public sealed class Act2Command : OfflineCommand
{
    /// <inheritdoc />
    public override string Name => "map act2";

    /// <inheritdoc />
    public override string Usage => "<seed>: the Act 2 map of the seed (hex): the routes to the quest levels, the quest objects' places, the true tomb";

    /// <inheritdoc />
    protected override int RequiredArguments => 1;

    /// <inheritdoc />
    protected override int Run(DiagnosticContext context, DiagnosticArguments arguments)
    {
        var game = context.Install;
        var output = context.Output;
        // The Act 2 map of the seed (hex): the routes from Lut Gholein to the quest levels, the quest objects' places, the
        // true tomb.
        var act2 = game.Maps.Generate(Convert.ToUInt32(arguments.At(0)!, 16), Difficulty.Normal, ActId.Act2);
        foreach (var to in new[] { AreaId.SewersLevel3Act2, AreaId.HallsOfTheDeadLevel3, AreaId.MaggotLairLevel3, AreaId.ClawViperTempleLevel2, AreaId.PalaceCellarLevel3, AreaId.ArcaneSanctuary, AreaId.CanyonOfTheMagi })
            output.WriteLine($"{to}: {(act2.FindRoute(AreaId.LutGholein, to) is { } r ? string.Join(" > ", r.Select(st => st.To.Id)) : "no route")}");
        foreach (var (area, obj) in new[] { (AreaId.HallsOfTheDeadLevel3, ObjectId.HoradricCubeChest), (AreaId.MaggotLairLevel3, ObjectId.StaffOfKingsChest), (AreaId.ClawViperTempleLevel2, ObjectId.TaintedSunAltar), (AreaId.PalaceCellarLevel3, ObjectId.ArcaneSanctuaryPortal), (AreaId.ArcaneSanctuary, ObjectId.YetAnotherTome) })
            output.WriteLine($"{obj} in {area}: {(act2.Find(area)?.Presets.Any(p => p.Kind == PresetKind.Object && p.ClassId == (int)obj) == true ? "placed" : "missing")}");
        for (var t = AreaId.TalRashasTomb1; t <= AreaId.TalRashasTomb7; t++)
            output.WriteLine($"{t}: orifice {act2.Find(t)?.Presets.Any(p => p.Kind == PresetKind.Object && p.ClassId == (int)ObjectId.HoradricOrifice)}, route from the canyon {(act2.FindRoute(AreaId.CanyonOfTheMagi, t)?.Count.ToString() ?? "none")}");
        return 0;
    }
}
