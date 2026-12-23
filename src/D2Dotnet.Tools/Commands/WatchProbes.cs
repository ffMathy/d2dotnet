// Probes that watch the running game for a while (beside a playing bot): the shop panel's widgets and texts while a
// shop or gamble window is open, and a monster's life in each copy of it the game holds (its client's and its server's
// unit tables), to check what the readers take against the game.
using System.Buffers.Binary;
using D2Dotnet.Game;
using D2Dotnet.Memory;

namespace D2Dotnet.Tools.Commands;

/// <summary><c>d2dotnet probe shop [--seconds n]</c>: the open shop panel's widget tree and its texts, as they change.</summary>
public sealed class ShopProbe : LiveProbeCommand
{
    /// <inheritdoc />
    public override string Name => "probe shop";

    /// <inheritdoc />
    public override string Usage => "[--seconds n]: waits for a shop or gamble window and prints its widgets and the texts they hold, as they change";

    /// <inheritdoc />
    protected override int Probe(DiagnosticContext context, LiveGame game, DiagnosticArguments arguments)
    {
        var (process, output) = (game.Process, context.Output);
        var until = DateTime.UtcNow.AddSeconds(int.Parse(arguments.Option("seconds") ?? "300"));
        var seen = new Dictionary<string, string>(StringComparer.Ordinal);
        while (DateTime.UtcNow < until)
        {
            var manager = process.ReadPointer(unchecked(process.ModuleBaseAddress + game.Reader.Offsets.PanelManager));
            foreach (var (panel, name) in Children(process, manager).Where(c => c.Name.Contains("Vendor", StringComparison.Ordinal) || c.Name.Contains("Gamb", StringComparison.Ordinal) || c.Name.Contains("Shop", StringComparison.Ordinal) || c.Name.Contains("Trade", StringComparison.Ordinal)))
                Dump(process, panel, name, 0, seen, output);
            var goods = string.Join(", ", game.Reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Vendor)
                .Select(i => $"{i.Quality} {i.Class} page {i.Page} at {i.Position.X},{i.Position.Y}{(i.IsHovered ? " HOVERED" : "")}"));
            if (!seen.TryGetValue("goods", out var shownGoods) || shownGoods != goods)
                output.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] goods: {goods}");
            seen["goods"] = goods;
            Thread.Sleep(100);
        }

        return 0;
    }

    private static void Dump(GameProcess process, nuint widget, string path, int depth, Dictionary<string, string> seen, TextWriter output)
    {
        var shown = process.ReadByte(unchecked(widget + 0x50)) != 0 && process.ReadByte(unchecked(widget + 0x51)) != 0;
        // (Every text of the widget with a price in it, wherever it is held: a gamble's may not be where a sale's is.)
        var priced = Enumerable.Range(0, 0x100).Select(i => (nuint)(i * 8))
            .Select(at => (At: at, Text: Text(process, widget, at, at + 0x10)))
            .Where(t => t.Text is { } x && x.Contains("Cost", StringComparison.Ordinal))
            .Select(t => $" text@{t.At:X} \"{t.Text!.ReplaceLineEndings(" | ")}\"");
        var line = $"shown {shown}" + (Text(process, widget, 0x558, 0x568) is { } text ? $" text@558 \"{text.ReplaceLineEndings(" | ")}\"" : " text@558 none") + string.Concat(priced);
        if (!seen.TryGetValue(path, out var before) || before != line)
            output.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] {path} {line}");
        seen[path] = line;
        if (depth < 4)
            foreach (var (child, name) in Children(process, widget))
                Dump(process, child, $"{path}/{name}", depth + 1, seen, output);
    }

    private static string? Text(GameProcess process, nuint widget, nuint at, nuint lengthAt)
    {
        try
        {
            var (text, length) = (process.ReadPointer(unchecked(widget + at)), process.ReadUInt32(unchecked(widget + lengthAt)));
            return text == 0 || length is 0 or > 2000 ? null : process.ReadString(text, (int)length);
        }
        catch (Exception error) when (error is not D2Dotnet.Automation.World.AutomationInterruptedException)
        {
            return null;
        }
    }

    private static IEnumerable<(nuint Widget, string Name)> Children(GameProcess process, nuint widget)
    {
        if (widget == 0)
            yield break;
        var (list, count) = (process.ReadPointer(unchecked(widget + 0x58)), process.ReadUInt32(unchecked(widget + 0x60)));
        for (var i = 0u; i < count && count <= 512; i++)
        {
            var child = process.ReadPointer(unchecked(list + (i * 8)));
            if (child != 0 && Text(process, child, 0x8, 0x10) is { } name)
                yield return (child, name);
        }
    }
}

/// <summary><c>d2dotnet probe life [--seconds n]</c>: each near monster's life in every unit table that holds it, as it changes.</summary>
public sealed class LifeProbe : LiveProbeCommand
{
    /// <inheritdoc />
    public override string Name => "probe life";

    /// <inheritdoc />
    public override string Usage => "[--seconds n]: the life of the monsters within 25 of them as read (LifePercent) and in each unit table's copy (base and full list), as it changes";

    /// <inheritdoc />
    protected override int Probe(DiagnosticContext context, LiveGame game, DiagnosticArguments arguments)
    {
        var (process, reader, output) = (game.Process, game.Reader, context.Output);
        var until = DateTime.UtcNow.AddSeconds(int.Parse(arguments.Option("seconds") ?? "120"));
        var last = new Dictionary<uint, string>();
        while (DateTime.UtcNow < until)
        {
            if (reader.ReadMainPlayer() is not { } me)
                break;
            var near = reader.ReadMonsters().Where(m => !m.IsMercenary && !m.IsPet && me.Position.DistanceTo(m.Position) <= 25).ToDictionary(m => m.Id.Value);
            var copies = new Dictionary<uint, List<string>>();
            for (var table = 0; table < 12; table++)
            {
                var heads = process.ReadBytes(unchecked(process.ModuleBaseAddress + reader.Offsets.UnitTable + (nuint)(table * 1024)), 1024);
                for (var bucket = 0; bucket < 128; bucket++)
                {
                    var unit = (nuint)BinaryPrimitives.ReadUInt64LittleEndian(heads.AsSpan(bucket * 8));
                    for (var n = 0; unit != 0 && n < 64; n++, unit = process.ReadPointer(unchecked(unit + 0x150)))
                    {
                        if (process.ReadUInt32(unit) != 1 || !near.ContainsKey(process.ReadUInt32(unchecked(unit + 8))))
                            continue;
                        var statsEx = process.ReadPointer(unchecked(unit + 0x88));
                        string Life(nuint header)
                        {
                            var (list, count) = (process.ReadPointer(unchecked(statsEx + header)), process.ReadUInt64(unchecked(statsEx + header + 8)));
                            if (list == 0 || count is 0 or > 511)
                                return "-";
                            var bytes = process.ReadBytes(list, (int)count * 8);
                            var values = Enumerable.Range(0, (int)count).Where(i => BitConverter.ToInt16(bytes, i * 8 + 2) is (short)StatId.Life or (short)StatId.MaxLife)
                                .Select(i => $"{(StatId)BitConverter.ToInt16(bytes, i * 8 + 2)}={BitConverter.ToInt32(bytes, i * 8 + 4)}");
                            return string.Join(" ", values);
                        }

                        copies.TryAdd(process.ReadUInt32(unchecked(unit + 8)), []);
                        copies[process.ReadUInt32(unchecked(unit + 8))].Add($"table {table}: base [{Life(0x30)}] full [{Life(0xE8)}]");
                    }
                }
            }

            foreach (var (id, monster) in near)
            {
                var line = $"{monster.Class} id {id}: LifePercent {monster.LifePercent}; " + string.Join("; ", copies.GetValueOrDefault(id) ?? []);
                if (!last.TryGetValue(id, out var before) || before != line)
                    output.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] {line}");
                last[id] = line;
            }

            Thread.Sleep(100);
        }

        return 0;
    }
}

/// <summary><c>d2dotnet probe flight --missile name [--seconds n]</c>: where a skill's missile goes, frame by frame, from where the character cast it.</summary>
public sealed class FlightProbe : LiveProbeCommand
{
    /// <inheritdoc />
    public override string Name => "probe flight";

    /// <inheritdoc />
    public override string Usage => "--missile name [--seconds n]: each missile of that name in missiles.txt, its way from where the character stood when it was first seen (ms:dx,dy)";

    /// <inheritdoc />
    protected override int Probe(DiagnosticContext context, LiveGame game, DiagnosticArguments arguments)
    {
        var (reader, output) = (game.Reader, context.Output);
        var name = arguments.Option("missile") ?? "blessedhammer";
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var until = TimeSpan.FromSeconds(int.Parse(arguments.Option("seconds") ?? "60"));
        var ways = new Dictionary<UnitId, (Point From, long Began, List<string> Way, Point Last)>();
        while (clock.Elapsed < until)
        {
            var missiles = reader.ReadMissiles().Where(m => string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase)).ToList();
            foreach (var missile in missiles)
            {
                if (!ways.TryGetValue(missile.Id, out var way))
                {
                    if (reader.ReadMainPlayer() is not { } me || me.Position.DistanceTo(missile.Position) > 6)
                        continue;
                    way = (me.Position, clock.ElapsedMilliseconds, [], new Point(0, 0));
                }

                if (missile.Position != way.Last)
                    way.Way.Add($"{clock.ElapsedMilliseconds - way.Began}:{missile.Position.X - way.From.X:+0;-0;0},{missile.Position.Y - way.From.Y:+0;-0;0}");
                ways[missile.Id] = way with { Last = missile.Position };
            }

            foreach (var (id, way) in ways.Where(w => missiles.TrueForAll(m => m.Id != w.Key)).ToList())
            {
                output.WriteLine($"{name} {id.Value} from {way.From}: {string.Join(" ", way.Way)}");
                ways.Remove(id);
            }

            Thread.Sleep(8);
        }

        return 0;
    }
}
