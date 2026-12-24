// The read-only looks at the running game (stage 66 of the architecture's migration): the SampleBot's probes D2_STATS, D2_KEYS,
// D2_GEAR, D2_RUNEWORDS, D2_PATH, D2_NEAR, D2_FLAGS and D2_SOCKETS, the ones its single-instance mutex let run beside a
// playing bot, moved verbatim from Program.cs (GoalHost.Run.cs at stage 65) with their comments. What they read of the
// SampleBot's Bot (its Act, GridHere, Items, Runewords and Player) is the LiveGame's, made from the same library types;
// the environment's other variables are options (D2_SCAN --scan, D2_SCANNEXT --scan-next, D2_BLOCKROW --block-row,
// D2_GEARSTATS --stats), the console the context's output.
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using D2Dotnet.Memory;

namespace D2Dotnet.Tools.Commands;

/// <summary><c>d2dotnet probe stats</c> (was D2_STATS=1).</summary>
public sealed class StatsProbe : LiveProbeCommand
{
    /// <inheritdoc />
    public override string Name => "probe stats";

    /// <inheritdoc />
    public override string Usage => ": their stat lists as read (base and full), their states, the collision round them, what the character wears";

    /// <inheritdoc />
    protected override int Probe(DiagnosticContext context, LiveGame game, DiagnosticArguments arguments)
    {
        var (reader, process, output) = (game.Reader, game.Process, context.Output);
        // The main player's stat lists as read (base and full), and their states, to check the reading against the game.
        var me = reader.ReadMainPlayer()!;
        output.WriteLine("base: " + string.Join(", ", me.BaseStats.Select(s => $"{s.Id}{(s.Layer > 0 ? $"[{s.Layer}]" : "")}={s.Value}")));
        output.WriteLine("full: " + string.Join(", ", me.Stats.Select(s => $"{s.Id}{(s.Layer > 0 ? $"[{s.Layer}]" : "")}={s.Value}")));
        output.WriteLine("states: " + string.Join(", ", me.States));
        output.WriteLine("shared stash tabs: " + reader.ReadPlayers().Count(p => p.HasState(StateId.SharedStash)));
        // The two arrays of state flags, as they change: those the unit is in now (+0xB30), and those it was in at any time of the game (+0xB50).
        var block = process.ReadPointer(unchecked(me.Address + 0x88));
        string StatesAt(nuint offset) => string.Join(", ", Enumerable.Range(0, 8).SelectMany(w => Enumerable.Range(0, 32)
            .Where(b => (process.ReadUInt32(unchecked(block + offset + (nuint)(4 * w))) & (1u << b)) != 0).Select(b => ((StateId)(uint)(32 * w + b)).ToString())));
        var (until, told) = (DateTime.UtcNow.AddSeconds(int.Parse(arguments.Option("seconds") ?? "0")), "");
        do
        {
            if (StatesAt(0xB30) is var now && now != told)
                output.WriteLine($"{DateTime.Now:HH:mm:ss.fff} in now: {told = now}");
            Thread.Sleep(50);
        }
        while (DateTime.UtcNow < until);
        output.WriteLine("in at any time: " + StatesAt(0xB50));
        // The game's collision round them: how often each flag bit is set in the loaded rooms, and the flags 12 round them.
        var collisions = reader.ReadRoomCollisions();
        output.WriteLine("collision bits: " + string.Join(", ", Enumerable.Range(0, 16)
            .Select(b => (Bit: 1 << b, Count: collisions.Sum(r => r.Cells.Count(c => c != 0xFFFF && (c & (1 << b)) != 0))))
            .Where(t => t.Count > 0).Select(t => $"0x{t.Bit:X}={t.Count}")));
        var flagGrid = new MapGrid(game.Act[me.Area]);
        foreach (var room in collisions)
            flagGrid.Overlay(room.Bounds, room.Cells);
        for (var dy = -12; dy <= 12; dy++)
            output.WriteLine(string.Join(" ", Enumerable.Range(-12, 25).Select(dx => new Point(me.Position.X + dx, me.Position.Y + dy))
                .Select(p => p == me.Position ? "  @@" : flagGrid.LiveFlags(p) is { } f ? f.ToString("X4") : "   ?")));
        output.WriteLine("objects: " + string.Join(", ", reader.ReadObjects().Where(o => Math.Abs(o.Position.X - me.Position.X) <= 12 && Math.Abs(o.Position.Y - me.Position.Y) <= 12)
            .Select(o => $"{o.Class} at {o.Position.X - me.Position.X},{o.Position.Y - me.Position.Y} mode {o.Mode}")));
        foreach (var item in reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Equipped))
            output.WriteLine($"{item.Quality} {item.Class}: " + string.Join(", ", item.Stats.Select(s => $"{s.Id}={s.Value}")));
        // Every (pointer, count) pair in the unit's stat block that reads as a stat list: where the full list sits.
        var statsEx = process.ReadPointer(unchecked(me.Address + 0x88));
        for (nuint offset = 0; offset < 0x200; offset += 8)
        {
            var list = process.ReadPointer(unchecked(statsEx + offset));
            var count = process.ReadUInt64(unchecked(statsEx + offset + 8));
            if (list == 0 || count is 0 or > 511)
                continue;
            try
            {
                var bytes = process.ReadBytes(list, (int)count * 8);
                var ids = Enumerable.Range(0, (int)count).Select(i => (StatId)BitConverter.ToInt16(bytes, i * 8 + 2)).ToList();
                if (ids.All(id => Enum.IsDefined(id)))
                    output.WriteLine($"+0x{offset:X}: {count} stats: " + string.Join(", ", Enumerable.Range(0, (int)count)
                        .Select(i => $"{(StatId)BitConverter.ToInt16(bytes, i * 8 + 2)}={BitConverter.ToInt32(bytes, i * 8 + 4)}")));
            }
            catch (Exception error) when (error is not D2Dotnet.Automation.World.AutomationInterruptedException)
            {
                // not readable: not a list
            }
        }
        return 0;
    }
}

/// <summary><c>d2dotnet probe keys</c> (was D2_KEYS=1).</summary>
public sealed class KeysProbe : LiveProbeCommand
{
    /// <inheritdoc />
    public override string Name => "probe keys";

    /// <inheritdoc />
    public override string Usage => ": the skill hotkey slots as read (skill and key), and the raw skill blob";

    /// <inheritdoc />
    protected override int Probe(DiagnosticContext context, LiveGame game, DiagnosticArguments arguments)
    {
        var (reader, process, output) = (game.Reader, game.Process, context.Output);
        // The skill hotkey slots as read (skill and key), and the raw skill blob's first words, to check the reading.
        var bindings = reader.ReadKeyBindings();
        for (var i = 0; i < bindings.Skills.Count; i++)
            output.WriteLine($"slot {i + 1}: {bindings.Skills[i].Skill} key {bindings.Skills[i].Keys.VirtualKey()?.ToString() ?? "-"}");
        var raw = process.ReadBytes(unchecked(process.ModuleBaseAddress + (nuint)0x1E12330), 0x1c * 17);
        for (var i = 0; i < 17; i++)
            output.WriteLine($"raw {i}: {Convert.ToHexString(raw, i * 0x1c, 0x1c)}");
        return 0;
    }
}

/// <summary><c>d2dotnet probe gear [--stats]</c> (was D2_GEAR=1, D2_GEARSTATS=1).</summary>
public sealed class GearProbe : LiveProbeCommand
{
    /// <inheritdoc />
    public override string Name => "probe gear";

    /// <inheritdoc />
    public override string Usage => "[--stats]: every item the character wears, carries or stashes, with its quality and score; their sets; their needs";

    /// <inheritdoc />
    protected override int Probe(DiagnosticContext context, LiveGame game, DiagnosticArguments arguments)
    {
        var (reader, output, data, gear) = (game.Reader, context.Output, game.Data, game.Gear);
        // (The bot's Act, read before its Items were used: its getter sets their difficulty and runeword bases.)
        _ = game.Act;
        // Read only (safe beside a running bot): every item the player wears, carries or stashes, with its quality and score.
        foreach (var item in reader.ReadInventory().Items.OrderBy(i => i.Location))
        {
            var gearPlayer = game.Player();
            var worn = reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Equipped).ToList();
            var gain = item.Location == ItemLocation.Equipped ? null : gear.Gain(item, gearPlayer, worn);
            var named = item.Quality switch
            {
                ItemQuality.Set => data.SetItems.Find(item.FileIndex) is { } set ? $" \"{set.Name}\" ({set.Set})" : "",
                ItemQuality.Unique => data.UniqueItems.Find(item.FileIndex) is { } unique ? $" \"{unique.Name}\"" : "",
                _ => "",
            };
            output.WriteLine($"{item.Location} {item.Position}: {item.Quality} {(item.IsEthereal ? "ethereal " : "")}{(item.IsPersonalized ? "personalized " : "")}{item.Class}{named}{(item.IsIdentified ? "" : " (unidentified)")}, score {gear.Score(item, gearPlayer.Class):F0}"
                             + (gain is { } g ? $", the set {g:+0;-0} with it{(game.Outfits.Best().Holds(item.Id) ? " (in their best outfit)" : "")}" : "")
                             + (arguments.Flag("stats")
                                 ? $" | {string.Join(", ", item.Stats.Where(st => st.Id is not (StatId.Durability or StatId.MaxDurability or StatId.Quantity)).Select(st => st.Layer == 0 ? $"{st.Id}={st.Value}" : $"{st.Id}[{st.Layer}]={st.Value}"))}"
                                 : ""));
        }

        {
            // Their own points, the best of it all together, and one that waits for points.
            var character = game.Player();
            output.WriteLine($"Level {character.Level}, {character.BaseStats.GetValue(StatId.Strength)} strength and {character.BaseStats.GetValue(StatId.Dexterity)} dexterity of their own.");
            var best = game.Outfits.Best();
            output.WriteLine($"Best together: {string.Join(", ", best.Pieces.Select(p => $"{p.Class} ({p.Location})"))} (worth {best.Worth:F1}).");
            // What each worn piece is worth to the outfit: the best of all without it, and what takes its place.
            var all = reader.ReadInventory().Items;
            foreach (var piece in best.Pieces.Where(p => p.Location == ItemLocation.Equipped))
            {
                var without = game.Outfits.Best(character, [.. all.Where(i => i.Id != piece.Id)]);
                output.WriteLine($"  without the worn {piece.Class}: worth {without.Worth - best.Worth:+0.0;-0.0}, in its place {string.Join(", ", without.Pieces.Where(p => !best.Holds(p.Id)).Select(p => $"{p.Class} ({p.Location})").DefaultIfEmpty("nothing"))}.");
            }

            if (game.Outfits.Waiting() is { } waiting)
                output.WriteLine($"{waiting.Lacks} short of {waiting.For} (the outfit {waiting.Gain:+0;-0}: {waiting.Why}).");
            // The set items the character owns, set by set: what each set's pieces together would add with their bonuses.
            var gearPlayer = game.Player();
            var worn = reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Equipped).ToList();
            var owned = reader.ReadInventory().Items.Where(i => i.Location is ItemLocation.Inventory or ItemLocation.Stash).ToList();
            foreach (var set in owned.Concat(worn).Where(i => i.Quality == ItemQuality.Set && data.SetItems.Find(i.FileIndex) is not null)
                         .GroupBy(i => data.SetItems.Find(i.FileIndex)!.Set))
            {
                var pieces = set.ToList();
                var bonuses = data.StatsOf(data.SetBonuses(pieces.Select(i => i.FileIndex)));
                var wearable = pieces.Where(i => i.Location != ItemLocation.Equipped && gear.CanWear(gearPlayer, i)).ToList();
                output.WriteLine($"Set {set.Key}: {string.Join(", ", pieces.Select(i => $"{data.SetItems.Find(i.FileIndex)!.Name} ({i.Location}{(i.Location == ItemLocation.Equipped || gear.CanWear(gearPlayer, i) ? "" : ", cannot wear")})"))}; "
                                 + $"bonuses together: {(bonuses.Count == 0 ? "none" : string.Join(", ", bonuses.Select(st => st.Layer == 0 ? $"{st.Id}={st.Value}" : $"{st.Id}[{st.Layer}]={st.Value}")))}"
                                 + (wearable.Count > 0 ? $"; wearing the wearable ones: the set {gear.GainOf(wearable, gearPlayer, worn)?.ToString("+0;-0") ?? "cannot (a shield with a two-handed weapon)"}" : ""));
            }

            var group = gear.SetGroup(gearPlayer, worn, owned);
            output.WriteLine(group.Count == 0 ? "No set group worth wearing together." : $"Set group worth wearing together: {string.Join(", ", group.Select(i => data.SetItems.Find(i.FileIndex)?.Name))}, the set {gear.GainOf(group, gearPlayer, worn):+0;-0}.");
        }

        var needs = gear.NeedsOf(game.Player().Class);
        output.WriteLine($"Needs: skills {string.Join(", ", needs.Skills.Select(k => $"{k.Key}={k.Value}"))}; tabs {string.Join(", ", needs.SkillTabs.Select(k => $"{k.Key}={k.Value}"))}.");
        return 0;
    }
}

/// <summary><c>d2dotnet probe runewords</c> (was D2_RUNEWORDS=1).</summary>
public sealed class RunewordsProbe : LiveProbeCommand
{
    /// <inheritdoc />
    public override string Name => "probe runewords";

    /// <inheritdoc />
    public override string Usage => ": the runes owned, the runewords they make, and each one's best base for them or the mercenary";

    /// <inheritdoc />
    protected override int Probe(DiagnosticContext context, LiveGame game, DiagnosticArguments arguments)
    {
        var (reader, output, data, gear) = (game.Reader, context.Output, game.Data, game.Gear);
        // Read only: the runes owned, the runewords they make, and each one's best base among the game's normal items
        // (with as many sockets as it has runes) for them or the mercenary, with what it would add.
        var difficulty = game.Act.Difficulty;
        var runewords = game.Runewords;
        var owned = runewords.OwnedRunes();
        output.WriteLine($"Runes: {string.Join(", ", owned.OrderByDescending(r => r.Value).Select(r => $"{r.Value} {r.Key}"))}.");
        var gearPlayer = game.Player();
        output.WriteLine($"Wanted (best base kind per runeword, real socket limits): {string.Join("; ", runewords.Wanted())}.");
        output.WriteLine($"Countess rune chances per run ({difficulty}): {string.Join(", ", data.Items.Where(i => i.Code.Length == 3 && i.Code[0] == 'r' && char.IsDigit(i.Code[1])).Select(i => (i.Id, Chance: runewords.CountessChance(i.Id, difficulty))).Where(c => c.Chance > 0).Select(c => $"{c.Id.ToString().Replace("Rune", "", StringComparison.Ordinal)} {c.Chance:P1}"))}.");
        output.WriteLine($"Countess target: {runewords.CountessTarget(difficulty, 30)?.ToString() ?? "none"}.");
        var hireling = reader.ReadMonsters().FirstOrDefault(m => m.IsMercenary && m.GetStat(StatId.Life) > 0);
        output.WriteLine(hireling is null
            ? "No mercenary in sight."
            : $"Mercenary {hireling.Class}, level {hireling.GetStat(StatId.Level)}, strength {hireling.GetStat(StatId.Strength)}, dexterity {hireling.GetStat(StatId.Dexterity)}; wears "
              + string.Join(", ", reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Mercenary).Select(i => $"{i.Quality} {i.Class} ({gear.MercenarySlotOf(i, hireling.Class)}, score {gear.MercenaryScore(i):F0})")));
        foreach (var runeword in runewords.Makeable(owned))
        {
            var bases = data.Items.Where(i => i.Type.Length > 0 && i.RequiredLevel <= gearPlayer.Level && i.Code == i.NormalCode)
                .Select(i => RunewordPlanner.Planned(i, runeword.Runes.Count))
                .Where(b => runewords.Fits(runeword, b)).ToList();
            var plans = bases.Select(b => runewords.BestFor(b, owned)).OfType<RunewordPlan>().OrderByDescending(p => p.Gain).ToList();
            if (hireling is not null && bases.FirstOrDefault(b => gear.MercenarySlotOf(b, hireling.Class) != GearSlot.None) is { } forThem)
            {
                var made = runewords.Made(runeword, forThem);
                output.WriteLine($"    for them in a {forThem.Class}: score {gear.MercenaryScore(made):F0}, can wear {GearEvaluator.MercenaryCanWear(hireling, made)} (needs level {forThem.Info?.RequiredLevel}, strength {forThem.Info?.RequiredStrength}, dexterity {forThem.Info?.RequiredDexterity}), upgrade {gear.IsMercenaryUpgrade(made, hireling, reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Mercenary).ToList())}");
            }
            var stats = data.StatsOf(runeword.Properties);
            output.WriteLine($"{runeword.Name} ({string.Join(" ", runeword.Runes)}) in {string.Join("/", runeword.Types)}: {string.Join(", ", stats.Select(st => st.Layer == 0 ? $"{st.Id}={st.Value}" : $"{st.Id}[{st.Layer}]={st.Value}"))}"
                             + Environment.NewLine + $"    {(plans.Count == 0 ? $"not worth making ({bases.Count} bases the character or they could wear)" : $"best: {plans[0]}{(plans.Count > 1 ? $"; then {string.Join("; ", plans.Skip(1).Take(2))}" : "")}")}");
        }

        return 0;
    }
}

/// <summary><c>d2dotnet probe path &lt;x,y&gt; [--block-row x1,x2,y]</c> (was D2_PATH, D2_BLOCKROW).</summary>
public sealed class PathProbe : LiveProbeCommand
{
    /// <inheritdoc />
    public override string Name => "probe path";

    /// <inheritdoc />
    public override string Usage => "<x,y> [--block-row x1,x2,y]: times a path search from them to the world subtile on their level";

    /// <inheritdoc />
    protected override int RequiredArguments => 1;

    /// <inheritdoc />
    protected override int Probe(DiagnosticContext context, LiveGame game, DiagnosticArguments arguments)
    {
        var (reader, output) = (game.Reader, context.Output);
        // Times a path search from the player to "x,y" (world subtiles) on the player's level.
        var parts = arguments.At(0)!.Split(',');
        var to = new Point(int.Parse(parts[0]), int.Parse(parts[1]));
        var me = reader.ReadMainPlayer()!;
        var grid = game.GridHere();
        var level = game.Act[me.Area];
        output.WriteLine($"{me.Area} {level.Bounds} from {me.Position} (walkable {grid.IsWalkable(me.Position)}) to {to} (walkable {grid.IsWalkable(to)}, level {grid.LevelAt(to)?.Id})");
        // --block-row "x1,x2,y": that row (and the next) made a wall first.
        var rowSpec = arguments.Option("block-row");
        if (rowSpec is { Length: > 0 })
        {
            var r = rowSpec.Split(',').Select(int.Parse).ToArray();
            for (var x = r[0]; x <= r[1]; x++)
            {
                grid.Block(new Point(x, r[2]));
                grid.Block(new Point(x, r[2] + 1));
            }
        }

        var watch = System.Diagnostics.Stopwatch.StartNew();
        var path = grid.FindPath(me.Position, to);
        if (path is not null && rowSpec is not null)
            output.WriteLine(string.Join(" ", path.Where((_, i) => i % 15 == 0).Select(p => $"{p.X},{p.Y}")));
        output.WriteLine($"FindPath: {(path is null ? "none" : path.Count + " steps")} in {watch.ElapsedMilliseconds} ms{(path is { Count: > 0 } ? $", ending at {path[^1]}" : "")}");
        // The walkable map round the target (# blocked, . open, X the target), and the game's flags there.
        for (var y = to.Y - 8; y <= to.Y + 8; y++)
            output.WriteLine(string.Concat(Enumerable.Range(to.X - 12, 25).Select(x => x == to.X && y == to.Y ? 'X' : grid.IsWalkable(new Point(x, y)) ? '.' : '#'))
                             + "   " + string.Join(" ", Enumerable.Range(to.X - 3, 7).Select(x => grid.LiveFlags(new Point(x, y))?.ToString("X") ?? "-")));
        foreach (var o in reader.ReadObjects().Where(o => o.Position.DistanceTo(to) <= 12))
            output.WriteLine($"  object {o.Class} at {o.Position}");
        return 0;
    }
}

/// <summary><c>d2dotnet probe near [--scan tables] [--scan-next hex]</c> (was D2_NEAR=1, D2_SCAN, D2_SCANNEXT).</summary>
public sealed class NearProbe : LiveProbeCommand
{
    /// <inheritdoc />
    public override string Name => "probe near";

    /// <inheritdoc />
    public override string Usage => "[--scan tables] [--scan-next hex]: the monsters and objects within 30 of them, and the walkable map round them";

    /// <inheritdoc />
    protected override int Probe(DiagnosticContext context, LiveGame game, DiagnosticArguments arguments)
    {
        var (reader, output) = (game.Reader, context.Output);
        // The monsters and objects within 30 of the player (class, place, mode, selectable), and the walkable map round them (# wall).
        var me = reader.ReadMainPlayer()!;
        output.WriteLine($"{me.Area} at {me.Position}");
        foreach (var m in reader.ReadMonsters().OrderBy(m => me.Position.DistanceTo(m.Position)))
            output.WriteLine($"  monster {m.Class} ({(int)m.Class}) id {m.Id.Value} at {m.Position}, {me.Position.DistanceTo(m.Position):F0} away, type {m.Type}, enemy {m.IsEnemy}"
                             + (m.IsMercenary ? $", MERCENARY life {m.GetStat(StatId.Life)} max {m.GetStat(StatId.MaxLife)} ({m.LifePercent}%), stats: {string.Join(" ", m.Stats.Select(st => $"{st.Id}={st.Value}"))}" : ""));
        if (arguments.Option("scan") is { Length: > 0 } scanTables)
        {
            var next = arguments.Option("scan-next") is { Length: > 0 } scanNext
                ? Convert.ToInt32(scanNext, 16)
                : GameReader.DefaultScanNext;
            foreach (var g in reader.ScanUnitTables(int.Parse(scanTables), next).GroupBy(u => (u.Table, u.Type)))
                output.WriteLine($"  table {g.Key.Table}: {g.Count()} units of type {g.Key.Type}, buckets {g.Min(u => u.Bucket)}-{g.Max(u => u.Bucket)}"
                                 + (g.Key.Type == 1 ? $": classes {string.Join(" ", g.Select(u => u.Class).Distinct().Order())}" : ""));
        }

        foreach (var (unitClass, mode, at) in reader.ReadMonsterUnits().OrderBy(u => me.Position.DistanceTo(u.Position)))
            output.WriteLine($"  unit class {unitClass} ({(MonsterId)unitClass}) mode {mode} at {at}, {me.Position.DistanceTo(at):F0} away");
        foreach (var o in reader.ReadObjects().Where(o => me.Position.DistanceTo(o.Position) <= 30).OrderBy(o => me.Position.DistanceTo(o.Position)))
            output.WriteLine($"  {o.Class} ({(int)o.Class}) at {o.Position}, {me.Position.DistanceTo(o.Position):F0} away, mode {o.Mode}, selectable {o.IsSelectable}, door {o.IsDoor}");
        var grid = game.GridHere();
        for (var y = me.Position.Y - 20; y <= me.Position.Y + 50; y += 2)
        {
            var row = new System.Text.StringBuilder();
            for (var x = me.Position.X - 30; x <= me.Position.X + 30; x++)
                row.Append(x == me.Position.X && Math.Abs(y - me.Position.Y) < 2 ? '@' : grid.IsWalkable(new Point(x, y)) ? '.' : '#');
            output.WriteLine($"{y,6} {row}");
        }
        return 0;
    }
}

/// <summary><c>d2dotnet probe flags</c> (was D2_FLAGS=1).</summary>
public sealed class FlagsProbe : LiveProbeCommand
{
    /// <inheritdoc />
    public override string Name => "probe flags";

    /// <inheritdoc />
    public override string Usage => ": the game's raw collision words in the loaded rooms of their area, how many cells hold each, one example of each";

    /// <inheritdoc />
    protected override int Probe(DiagnosticContext context, LiveGame game, DiagnosticArguments arguments)
    {
        var (reader, output) = (game.Reader, context.Output);
        // The game's raw collision words in the loaded rooms of their area: how many cells hold each, and one example of
        // each (lava and water against walls: which flags stop missiles).
        var me = reader.ReadMainPlayer()!;
        output.WriteLine($"{me.Area} at {me.Position}");
        var counts = new Dictionary<ushort, (int Count, Point At)>();
        foreach (var room in reader.ReadRoomCollisions().Where(r => r.Area == me.Area))
            for (var y = room.Bounds.Y; y < room.Bounds.Bottom; y++)
                for (var x = room.Bounds.X; x < room.Bounds.Right; x++)
                {
                    var p = new Point(x, y);
                    counts[room[p]] = counts.TryGetValue(room[p], out var c) ? (c.Count + 1, c.At) : (1, p);
                }
        foreach (var (flags, (count, at)) in counts.OrderByDescending(kv => kv.Value.Count))
            output.WriteLine($"  {flags:X4}: {count} cells, e.g. {at}");
        return 0;
    }
}

/// <summary><c>d2dotnet probe sockets</c> (was D2_SOCKETS=1).</summary>
public sealed class SocketsProbe : LiveProbeCommand
{
    /// <inheritdoc />
    public override string Name => "probe sockets";

    /// <inheritdoc />
    public override string Usage => ": the socket count of every normal or superior weapon and armour near them, as read and as the bot takes it";

    /// <inheritdoc />
    protected override int Probe(DiagnosticContext context, LiveGame game, DiagnosticArguments arguments)
    {
        // Read only: the socket count of every normal or superior weapon and armour near them (carried, stashed, on the
        // ground): the NumSockets stat as read, what the bot takes it for, and the fingerprint it is remembered by.
        foreach (var i in game.Reader.ReadInventory().Items.Where(i => i.Quality is ItemQuality.Normal or ItemQuality.Superior && i.TypeCode is not null
                     && i.Info?.InventoryHeight >= 2 && i.Location is ItemLocation.Inventory or ItemLocation.Stash or ItemLocation.Ground or ItemLocation.Mercenary or ItemLocation.Equipped))
            context.Output.WriteLine($"{i.Location} {i.Quality} {i.Class} {i.Id.Value}: NumSockets read {i.GetStat(StatId.NumSockets)?.ToString() ?? "none"}, taken as {game.Runewords.Sockets(i)}, socketed flag {i.IsSocketed}; {RunewordPlanner.Fingerprint(i)}");
        return 0;
    }
}
