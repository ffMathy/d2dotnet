// The probes that play the game through the bot itself (stage 67 of docs/architecture.md): `d2dotnet run orifice` and the
// raw reverse-engineering probes of `d2dotnet re ...` that send input, moved verbatim from Program.cs (GoalHost.Run.cs at
// stage 65) with their comments. Their bodies use the bot beyond what the library's GameAgent offers (its keys, panels,
// clicks, aim and screenshots), so they stay the SampleBot's, run in its GameSession when D2_RUN names them (`d2dotnet re
// move 5,5` starts the SampleBot with that script), until stage 69 deletes the probes left here. Their environment's other
// variables are options (D2_TELE --tele, D2_TELEPX --pixels, D2_TELEDIR --directions, D2_STEP --step, D2_COLUMN
// --column, D2_TWICE --twice, D2_TABLES --tables), the console the session's output. The probes that aimed by screen
// position or wrote the hover by hand (D2_HOVERCLICK, D2_CLICKWARP, D2_OPENDOOR, D2_CLICKBOX, D2_SWEEP, D2_HOOK) are
// gone: a unit is clicked through ClickTargets.Interact (CLAUDE.md).
using D2Dotnet;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using D2Dotnet.Tools;
using D2Dotnet.Tools.Commands;
using Microsoft.Extensions.DependencyInjection;

/// <summary>A probe that plays the game through the bot: its body over the bot and the session.</summary>
internal abstract class BotCommand(string name, string usage, int requiredArguments = 0) : GameCommand
{
    public sealed override string Name => name;

    public sealed override string Usage => usage;

    protected sealed override int RequiredArguments => requiredArguments;

    protected sealed override Task<int> RunCoreAsync(GameSession session, DiagnosticArguments arguments, CancellationToken cancellationToken) =>
        RunAsync(session.Services.GetRequiredService<Bot>(), session, arguments, cancellationToken);

    protected abstract Task<int> RunAsync(Bot bot, GameSession session, DiagnosticArguments arguments, CancellationToken cancellationToken);
}

/// <summary>The SampleBot's own game commands (named in D2Dotnet.Tools' <see cref="SampleBotCommands.Hosted"/>).</summary>
internal static class HostedCommands
{
    /// <summary>Every one, a new instance of each, in the order of <see cref="SampleBotCommands.Hosted"/>.</summary>
    public static IReadOnlyList<IGameCommand> All()
    {
        string Usage(string name) => SampleBotCommands.Hosted.Single(c => c.Name == name).Usage;
        return
        [
            new Orifice(Usage("run orifice")),
            new Move(Usage("re move")),
            new Moves(Usage("re moves")),
            new TeleRange(Usage("re telerange")),
            new TownPortalProbe(Usage("re tp")),
            new TrapDoor(Usage("re trapdoor")),
            new Enter(Usage("re enter")),
            new HoverCast(Usage("re hovercast")),
            new Recover(Usage("re recover")),
            new Press(Usage("re press")),
            new Hire(Usage("re hire")),
            new EmptyCube(Usage("re emptycube")),
            new PotStat(Usage("re potstat")),
            new PotScan(Usage("re potscan")),
            new PotLists(Usage("re potlists")),
            new States(Usage("re states")),
            new Players(Usage("re players")),
            new Inventory(Usage("re inv")),
            new StashTabs(Usage("re stashtabs")),
            new Bind(Usage("re bind")),
        ];
    }

    // (was D2_ORIFICE=1)
    private sealed class Orifice(string usage) : BotCommand("run orifice", usage)
    {
        protected override async Task<int> RunAsync(Bot bot, GameSession session, DiagnosticArguments arguments, CancellationToken cancellationToken)
        {
            var (reader, output) = (session.Reader, session.Output);
            // The orifice clicked: which widget opens, and a screenshot with the inventory open and the staff on the cursor.
            await bot.ClearCursorAsync(cancellationToken: cancellationToken);
            bot.ClosePanels();
            await bot.TravelToAsync(bot.Town, cancellationToken: cancellationToken);
            await bot.VisitTownAsync(D2Dotnet.Automation.Activities.TownVisitProfile.Full, bot.Ui, cancellationToken: cancellationToken);
            for (var trip = 0; trip < 4; trip++)
            {
                try
                {
                    await bot.TravelToAsync(Act2.TrueTomb(bot)!.Value, cancellationToken: cancellationToken);
                    await bot.WalkToAsync(bot.GridHere(), bot.PresetPosition(ObjectId.HoradricOrifice)!.Value, arriveWithin: 5, fight: true, cancellationToken: cancellationToken);
                    await bot.FightNearbyAsync(20, cancellationToken: cancellationToken);
                    break;
                }
                catch (NeedTown) when (trip < 3)
                {
                    // (A "no room" errand: ignored by the probe.)
                }
            }

            var shownBefore = reader.ReadWidgets().Values.Where(w => w.IsShown).Select(w => w.Name).ToHashSet();
            output.WriteLine($"Used: {await bot.UseObjectAsync(ObjectId.HoradricOrifice, until: () => reader.ReadMenus().IsAnyPanelOpen, cancellationToken: cancellationToken)}");
            Clock.Sleep(TimeSpan.FromMilliseconds(800), "Main");
            var shownAfter = reader.ReadWidgets().Values.Where(w => w.IsShown).Select(w => w.Name).ToHashSet();
            output.WriteLine($"Shown now, not before: [{string.Join(", ", shownAfter.Except(shownBefore))}]; menus {reader.ReadMenus()}.");
            bot.Screenshot("orifice-open");
            await InventoryPanel.OpenAsync(bot, cancellationToken: cancellationToken);
            var staff = reader.ReadInventory().Items.FirstOrDefault(i => i.Location == ItemLocation.Inventory && i.Class == ItemId.HoradricStaff);
            if (staff is not null)
            {
                bot.Ui.ClickRightPanel(InventoryPanel.CentreOf(staff));
                Clock.Sleep(TimeSpan.FromMilliseconds(500), "Main");
            }

            bot.Screenshot("orifice-staff-held");
            output.WriteLine($"Shown with the inventory: [{string.Join(", ", reader.ReadWidgets().Values.Where(w => w.IsShown).Select(w => w.Name))}].");
            return 0;
        }
    }

    // (was D2_MOVE="x,y;x,y", D2_TELE=1)
    private sealed class Move(string usage) : BotCommand("re move", usage, requiredArguments: 1)
    {
        protected override async Task<int> RunAsync(Bot bot, GameSession session, DiagnosticArguments arguments, CancellationToken cancellationToken)
        {
            var (reader, output) = (session.Reader, session.Output);
            // Force-moves to each "x,y" in turn ("x,y;x,y"), printing where she ends up, and a screenshot after.
            foreach (var spec in arguments.Positional[0].Split(';'))
            {
                var c = spec.Split(',').Select(int.Parse).ToArray();
                var target = new Point(c[0], c[1]);
                var reached = arguments.Flag("tele") ? await bot.TeleportToAsync(target, cancellationToken: cancellationToken) : await bot.MoveToAsync(target, cancellationToken: cancellationToken);
                Clock.Sleep(TimeSpan.FromMilliseconds(600), "Main");
                output.WriteLine($"to {target}: at {reader.ReadMainPlayer()!.Position} (reached {reached})");
            }

            bot.Screenshot("D2_MOVE");
            return 0;
        }
    }

    // (was D2_MOVES=1)
    private sealed class Moves(string usage) : BotCommand("re moves", usage)
    {
        protected override async Task<int> RunAsync(Bot bot, GameSession session, DiagnosticArguments arguments, CancellationToken cancellationToken)
        {
            var (reader, output) = (session.Reader, session.Output);
            // A force move 6 subtiles each way: where the player ends up (to see whether something holds her).
            foreach (var (dx, dy) in new[] { (6, 0), (-6, 0), (0, 6), (0, -6), (4, 4), (-4, -4) })
            {
                var from = reader.ReadMainPlayer()!.Position;
                var moved = await bot.MoveToAsync(new Point(from.X + dx, from.Y + dy), cancellationToken: cancellationToken);
                output.WriteLine($"({dx}, {dy}) from {from}: {(moved ? "moved" : "did not")}, now {reader.ReadMainPlayer()!.Position}, walkable target {bot.GridHere().IsWalkable(new Point(from.X + dx, from.Y + dy))}.");
            }

            return 0;
        }
    }

    // (was D2_TELERANGE=1, D2_TELEPX, D2_TELEDIR)
    private sealed class TeleRange(string usage) : BotCommand("re telerange", usage)
    {
        protected override async Task<int> RunAsync(Bot bot, GameSession session, DiagnosticArguments arguments, CancellationToken cancellationToken)
        {
            var (reader, output, window) = (session.Reader, session.Output, bot.Window);
            // How far one Teleport reaches in each direction on screen: casts aimed at points further and further out (on
            // screen and past its edges), each followed by one the opposite way, printing where she lands.
            var directions = new (string Name, double X, double Y)[]
                { ("up", 0, -1), ("down", 0, 1), ("left", -1, 0), ("right", 1, 0), ("up-left", -0.7071, -0.7071), ("down-right", 0.7071, 0.7071), ("up-right", 0.7071, -0.7071), ("down-left", -0.7071, 0.7071) };
            foreach (var pixels in (arguments.Option("pixels") ?? "250,330,420,520,650").Split(',').Select(int.Parse))
                foreach (var (name, sx, sy) in directions.Where(d => arguments.Option("directions") is not { Length: > 0 } only || only.Split(',').Contains(d.Name)))
                {
                    var me = reader.ReadMainPlayer()!;
                    while (!bot.CanCast(me, SkillId.Teleport) || (me.ManaPercent ?? 0) < 12)
                    {
                        Clock.Sleep(TimeSpan.FromMilliseconds(500), "Main");
                        me = reader.ReadMainPlayer()!;
                    }
                    // Reference pixels (720 high) to subtiles: across is (dx - dy) * 19.8, down (dx + dy) * 9.9.
                    var (a, b) = (sx * pixels / 19.8, sy * pixels / 9.9);
                    var target = new Point(me.Position.X + (int)Math.Round((a + b) / 2), me.Position.Y + (int)Math.Round((b - a) / 2));
                    var walkableThere = bot.GridHere().IsWalkable(target);
                    var moved = await bot.TeleportToAsync(target, quick: true, raw: true, cancellationToken: cancellationToken);
                    Clock.Sleep(TimeSpan.FromMilliseconds(300), "Main");
                    var at = reader.ReadMainPlayer()!.Position;
                    output.WriteLine($"{pixels}px {name}: aimed {Math.Sqrt((target.X - me.Position.X) * (target.X - me.Position.X) + (target.Y - me.Position.Y) * (target.Y - me.Position.Y)):F1} at {target} "
                        + $"(walkable {walkableThere}, screen {window.ToScreen(me.Position, target)}, clickable {window.IsClickable(window.ToScreen(me.Position, target))}), moved {moved}, "
                        + $"landed {Math.Sqrt((at.X - me.Position.X) * (at.X - me.Position.X) + (at.Y - me.Position.Y) * (at.Y - me.Position.Y)):F1} off, {Math.Sqrt((at.X - target.X) * (at.X - target.X) + (at.Y - target.Y) * (at.Y - target.Y)):F1} from the aim");
                    if (moved)
                        await bot.TeleportToAsync(me.Position, quick: true, cancellationToken: cancellationToken);
                }

            output.WriteLine($"window {window.ClientArea()}");
            return 0;
        }
    }

    // (was D2_TP=1)
    private sealed class TownPortalProbe(string usage) : BotCommand("re tp", usage)
    {
        protected override async Task<int> RunAsync(Bot bot, GameSession session, DiagnosticArguments arguments, CancellationToken cancellationToken)
        {
            // Opens a town portal and steps through it (the bot's own TownPortalHome), timed.
            var started = DateTime.UtcNow;
            session.Output.WriteLine($"From {session.Reader.ReadMainPlayer()!.Area}: home {await bot.TownPortalHomeAsync("a test of the town portal", cancellationToken: cancellationToken)} after {(DateTime.UtcNow - started).TotalSeconds:F1} s.");
            bot.FlushScreenshots();
            return 0;
        }
    }

    // (was D2_TRAPDOOR=1)
    private sealed class TrapDoor(string usage) : BotCommand("re trapdoor", usage)
    {
        protected override async Task<int> RunAsync(Bot bot, GameSession session, DiagnosticArguments arguments, CancellationToken cancellationToken)
        {
            var (reader, output) = (session.Reader, session.Output);
            // Clicks the nearest warp-opening object (an opened trap door) through the game's memory, and says where she is.
            var me = reader.ReadMainPlayer()!;
            foreach (var o in reader.ReadObjects().Where(o => o.Position.DistanceTo(me.Position) < 20))
                output.WriteLine($"  object {o.Class} {o.Id.Value} at {o.Position}, mode {o.Mode}, interact {o.InteractType}");
            var door = reader.ReadObjects().Where(o => o.OpensWarp).MinBy(o => o.Position.DistanceTo(me.Position))!;
            await bot.Clicks.InteractAsync(UnitType.Object, door.Id, door.Position, cancellationToken: cancellationToken);
            Clock.Sleep(TimeSpan.FromMilliseconds(5000), "Main");
            output.WriteLine($"Now in {reader.ReadMainPlayer()!.Area} at {reader.ReadMainPlayer()!.Position}.");
            return 0;
        }
    }

    // (was D2_ENTER=<Area>, D2_STEP)
    private sealed class Enter(string usage) : BotCommand("re enter", usage, requiredArguments: 1)
    {
        protected override async Task<int> RunAsync(Bot bot, GameSession session, DiagnosticArguments arguments, CancellationToken cancellationToken)
        {
            var (reader, output) = (session.Reader, session.Output);
            // Enters the level's exit to the named area (the bot's own EnterWarp), and says where the player is after.
            var destination = Enum.Parse<AreaId>(arguments.Positional[0], ignoreCase: true);
            var me = reader.ReadMainPlayer()!;
            var level = bot.Act[me.Area];
            var exit = level.Exits.First(e => e.Destination == destination);
            if (arguments.Option("step") is { Length: > 0 } stepSpec)
            {
                var d = stepSpec.Split(',').Select(int.Parse).ToArray();
                await bot.MoveToAsync(new Point(me.Position.X + d[0], me.Position.Y + d[1]), cancellationToken: cancellationToken);
                output.WriteLine($"Stepped from {me.Position} to {reader.ReadMainPlayer()!.Position}.");
            }

            await bot.EnterWarpAsync(level.ToWorld(exit.Position), destination, cancellationToken: cancellationToken);
            output.WriteLine($"Now in {reader.ReadMainPlayer()!.Area}.");
            return 0;
        }
    }

    // (was D2_HOVERCAST=1)
    private sealed class HoverCast(string usage) : BotCommand("re hovercast", usage)
    {
        protected override Task<int> RunAsync(Bot bot, GameSession session, DiagnosticArguments arguments, CancellationToken cancellationToken)
        {
            var (reader, output) = (session.Reader, session.Output);
            // The hover override's proof: the nearest monster held as hovered while the cursor aims the opposite way; three
            // casts of the right skill. Its life falling means the casts went at the held unit, not at the cursor.
            var me = bot.Player();
            if (bot.Enemies(me.Position, 25).Where(m => me.Position.DistanceTo(m.Position) >= 8).OrderByDescending(m => m.LifePercent).FirstOrDefault() is not { } target)
            {
                output.WriteLine("No monster within 25.");
                return Task.FromResult(1);
            }

            // Fire Bolt: one target, no blast (Fire Ball's would hit it from anywhere near).
            if (ClassCombat.KeyFor(bot, SkillId.FireBolt) is { } boltKey)
            {
                bot.Input.PressKey(boltKey);
                Clock.Sleep(TimeSpan.FromMilliseconds(200), "Main");
                me = bot.Player();
            }

            var away = new Point(me.Position.X * 2 - target.Position.X, me.Position.Y * 2 - target.Position.Y);
            output.WriteLine($"{target.Class} {target.Id.Value} at {target.Position}, {me.Position.DistanceTo(target.Position):F0} away, life {target.LifePercent}%; aiming at {away} (the other way), casting {me.RightSkill}, mana {me.GetStat(StatId.Mana)}.");
            using (bot.Hover!.Holding(UnitType.Monster, target.Id))
            {
                for (var i = 0; i < 3; i++)
                {
                    bot.Aim(bot.Player().Position, away, 0);
                    bot.Input.RightClickStandingStill();
                    Clock.Sleep(TimeSpan.FromMilliseconds(900), "Main");
                    var now = reader.ReadMonsters().FirstOrDefault(m => m.Id == target.Id);
                    output.WriteLine($"  cast {i + 1}: its life {(now is null ? "gone (dead)" : $"{now.LifePercent}%")}, mana {bot.Player().GetStat(StatId.Mana)}.");
                    if (now is null || now.LifePercent == 0)
                        break;
                }
            }

            return Task.FromResult(0);
        }
    }

    // (was D2_RECOVER=1)
    private sealed class Recover(string usage) : BotCommand("re recover", usage)
    {
        protected override async Task<int> RunAsync(Bot bot, GameSession session, DiagnosticArguments arguments, CancellationToken cancellationToken)
        {
            // To town, and the quest items lying there picked up.
            await bot.TravelToAsync(bot.Town, cancellationToken: cancellationToken);
            await bot.RecoverQuestItemsAsync(cancellationToken: cancellationToken);
            session.Output.WriteLine($"Horadric Staff carried: {bot.HasItem(ItemId.HoradricStaff)}.");
            return 0;
        }
    }

    // (was D2_PRESS=<hex,hex>)
    private sealed class Press(string usage) : BotCommand("re press", usage, requiredArguments: 1)
    {
        protected override Task<int> RunAsync(Bot bot, GameSession session, DiagnosticArguments arguments, CancellationToken cancellationToken)
        {
            var (reader, output) = (session.Reader, session.Output);
            // Presses keys (hex virtual-key codes, comma separated) with the cursor on the player, then shows what changed.
            var shownBefore = reader.ReadWidgets().Values.Where(w => w.IsShown).Select(w => w.Name).ToHashSet();
            var me = bot.Player();
            bot.Aim(me.Position, me.Position, 0);
            foreach (var key in arguments.Positional[0].Split(','))
            {
                bot.Input.PressKey(Convert.ToInt32(key, 16));
                Clock.Sleep(TimeSpan.FromMilliseconds(400), "Main");
            }

            Clock.Sleep(TimeSpan.FromMilliseconds(1000), "Main");
            bot.Screenshot("pressed");
            var shownAfter = reader.ReadWidgets().Values.Where(w => w.IsShown).Select(w => w.Name).ToHashSet();
            output.WriteLine($"Shown now, not before: [{string.Join(", ", shownAfter.Except(shownBefore))}]; gone: [{string.Join(", ", shownBefore.Except(shownAfter))}]; mercenary {reader.ReadMonsters().FirstOrDefault(m => m.IsMercenary)?.Class.ToString() ?? "none"}; gold {reader.ReadInventory().Gold}.");
            return Task.FromResult(0);
        }
    }

    // (was D2_HIRE=<option>)
    private sealed class Hire(string usage) : BotCommand("re hire", usage, requiredArguments: 1)
    {
        protected override async Task<int> RunAsync(Bot bot, GameSession session, DiagnosticArguments arguments, CancellationToken cancellationToken)
        {
            var (reader, output) = (session.Reader, session.Output);
            // The hireling NPC's menu and what its option opens: the widgets shown before and after, and screenshots.
            var npc = bot.Town == AreaId.LutGholein ? MonsterId.Greiz : MonsterId.Kashya;
            await bot.TravelToAsync(bot.Town, cancellationToken: cancellationToken);
            var shownBefore = reader.ReadWidgets().Values.Where(w => w.IsShown).Select(w => w.Name).ToHashSet();
            output.WriteLine($"Mercenary now: {reader.ReadMonsters().FirstOrDefault(m => m.IsMercenary)?.Class.ToString() ?? "none"}; dialog: {await bot.OpenDialogAsync(npc, cancellationToken: cancellationToken)}");
            Clock.Sleep(TimeSpan.FromMilliseconds(800), "Main");
            bot.Screenshot("hire-menu");
            var me = bot.Player();
            bot.Aim(me.Position, me.Position, 0);
            bot.Input.PressKey(0x24);
            for (var i = 0; i < int.Parse(arguments.Positional[0]); i++)
            {
                Clock.Sleep(TimeSpan.FromMilliseconds(120), "Main");
                bot.Input.PressKey(Interop.VkDown);
            }

            Clock.Sleep(TimeSpan.FromMilliseconds(120), "Main");
            bot.Input.PressKey(Interop.VkReturn);
            Clock.Sleep(TimeSpan.FromMilliseconds(1500), "Main");
            bot.Screenshot("hire-after");
            var shownAfter = reader.ReadWidgets().Values.Where(w => w.IsShown).Select(w => w.Name).ToHashSet();
            output.WriteLine($"Shown now, not before: [{string.Join(", ", shownAfter.Except(shownBefore))}]; gone: [{string.Join(", ", shownBefore.Except(shownAfter))}]; menus {reader.ReadMenus()}.");
            return 0;
        }
    }

    // (was D2_EMPTYCUBE=1)
    private sealed class EmptyCube(string usage) : BotCommand("re emptycube", usage)
    {
        protected override async Task<int> RunAsync(Bot bot, GameSession session, DiagnosticArguments arguments, CancellationToken cancellationToken)
        {
            var (reader, output) = (session.Reader, session.Output);
            // Takes everything out of the Horadric Cube (HoradricCube.EmptyCube), and lists what is left in it.
            output.WriteLine($"In the cube: {string.Join(", ", reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Cube).Select(i => i.Class))}.");
            output.WriteLine($"Emptied: {await HoradricCube.EmptyCubeAsync(bot, cancellationToken: cancellationToken)}.");
            output.WriteLine($"Left in the cube: {string.Join(", ", reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Cube).Select(i => i.Class))}.");
            return 0;
        }
    }

    // (was D2_POTSTAT=1, D2_COLUMN, D2_TWICE)
    private sealed class PotStat(string usage) : BotCommand("re potstat", usage)
    {
        protected override Task<int> RunAsync(Bot bot, GameSession session, DiagnosticArguments arguments, CancellationToken cancellationToken)
        {
            var (reader, output) = (session.Reader, session.Output);
            // Stat 74 (hpregen, a healing potion's) and 26 (manarecovery) in the player's full and base stats, every 400 ms
            // around a potion from the belt.
            void Show(string when)
            {
                var me = reader.ReadMainPlayer()!;
                output.WriteLine($"{when}: life {me.GetStat(StatId.Life)}/{me.GetStat(StatId.MaxLife)}, full 74={me.Stats.GetValue((StatId)74)} 26={me.Stats.GetValue((StatId)26)}, base 74={me.BaseStats.GetValue((StatId)74)}");
            }

            Show("before");
            bot.Press(bot.Keys.UseBelt[int.Parse(arguments.Option("column") ?? "0")]);
            for (var i = 1; i <= 40; i++)
            {
                Clock.Sleep(TimeSpan.FromMilliseconds(400), "Main");
                Show($"+{i * 400} ms");
                if (i == 3 && arguments.Flag("twice"))
                {
                    bot.Press(bot.Keys.UseBelt[int.Parse(arguments.Option("column") ?? "0")]);
                    output.WriteLine("(the second potion)");
                }
            }

            return Task.FromResult(0);
        }
    }

    // (was D2_POTSCAN=1, D2_COLUMN)
    private sealed class PotScan(string usage) : BotCommand("re potscan", usage)
    {
        protected override Task<int> RunAsync(Bot bot, GameSession session, DiagnosticArguments arguments, CancellationToken cancellationToken)
        {
            var (reader, output, process) = (session.Reader, session.Output, session.Services.GetRequiredService<GameProcess>());
            // Where a healing potion's remaining healing is: the player unit and every block one or two pointers from it
            // (0x2000 bytes each), snapshot before a potion from the belt and three times after; the 32-bit words that were 0,
            // then positive and shrinking (or growing: an elapsed count) are printed.
            var unit = reader.ReadPlayers().First(p => p.IsMainPlayer).Address;
            var blocks = new List<(string Name, nuint At)> { ("unit", unit) };
            void AddPointers(string name, nuint at, int depth)
            {
                byte[] bytes;
                try { bytes = process.ReadBytes(at, 0x400); } catch (Exception error) when (error is not D2Dotnet.Automation.World.AutomationInterruptedException) { return; }
                for (var o = 0; o < 0x400; o += 8)
                {
                    var ptr = (nuint)BitConverter.ToUInt64(bytes, o);
                    if (ptr <= 0x10000 || ptr >= 0x7FFFFFFFFFFF || blocks.Any(b => b.At == ptr))
                        continue;
                    blocks.Add(($"{name}[+0x{o:X}]", ptr));
                    if (depth > 0)
                        AddPointers($"{name}[+0x{o:X}]", ptr, depth - 1);
                }
            }

            AddPointers("unit", unit, 1);
            uint[] Words(nuint at)
            {
                try
                {
                    var bytes = process.ReadBytes(at, 0x2000);
                    return Enumerable.Range(0, 0x2000 / 4).Select(i => BitConverter.ToUInt32(bytes, i * 4)).ToArray();
                }
                catch (Exception error) when (error is not D2Dotnet.Automation.World.AutomationInterruptedException)
                {
                    return new uint[0x2000 / 4];
                }
            }

            var snaps = new List<List<uint[]>> { blocks.Select(b => Words(b.At)).ToList() };
            var lives = new List<int?> { reader.ReadMainPlayer()!.GetStat(StatId.Life) };
            bot.Press(bot.Keys.UseBelt[int.Parse(arguments.Option("column") ?? "0")]);
            foreach (var wait in new[] { 500, 1500, 1500 })
            {
                Clock.Sleep(TimeSpan.FromMilliseconds(wait), "Main");
                snaps.Add(blocks.Select(b => Words(b.At)).ToList());
                lives.Add(reader.ReadMainPlayer()!.GetStat(StatId.Life));
            }

            output.WriteLine($"Blocks: {blocks.Count}; life {string.Join(" -> ", lives)}.");
            for (var b = 0; b < blocks.Count; b++)
            {
                for (var w = 0; w < 0x2000 / 4; w++)
                {
                    var v = snaps.Select(sn => sn[b][w]).ToArray();
                    var shrinking = v[0] == 0 && v[1] > 0 && v[1] < 1_000_000 && v[2] < v[1] && v[3] < v[2];
                    var growing = v[0] == 0 && v[1] > 0 && v[1] < 1_000_000 && v[2] > v[1] && v[3] > v[2];
                    if (shrinking || growing)
                        output.WriteLine($"  {blocks[b].Name} 0x{blocks[b].At:X} +0x{w * 4:X}: {string.Join(" -> ", v)}");
                }
            }

            return Task.FromResult(0);
        }
    }

    // (was D2_POTLISTS=1, D2_COLUMN)
    private sealed class PotLists(string usage) : BotCommand("re potlists", usage)
    {
        protected override Task<int> RunAsync(Bot bot, GameSession session, DiagnosticArguments arguments, CancellationToken cancellationToken)
        {
            var (reader, output, process) = (session.Reader, session.Output, session.Services.GetRequiredService<GameProcess>());
            // The player's chain of stat lists (statsEx+0x70, linked at +0x48) before and after a healing potion from the belt:
            // where the potion's state, its stats (the healing) and its end are.
            var unit = reader.ReadPlayers().First(p => p.IsMainPlayer);
            var statsEx = process.ReadPointer(unchecked(unit.Address + 0x88));
            void Dump(string when)
            {
                var me = reader.ReadMainPlayer()!;
                output.WriteLine($"== {when}: life {me.GetStat(StatId.Life)}/{me.GetStat(StatId.MaxLife)}, states [{string.Join(", ", me.States)}]");
                var seen = new HashSet<nuint>();
                string ListText(nuint list)
                {
                    var head = process.ReadBytes(list, 0x60);
                    var statsPtr = (nuint)BitConverter.ToUInt64(head, 0x30);
                    var count = BitConverter.ToUInt64(head, 0x38);
                    if (count is 0 or > 64 || statsPtr < 0x10000)
                        return "";
                    var raw = process.ReadBytes(statsPtr, (int)count * 8);
                    var stats = Enumerable.Range(0, (int)count).Select(i => $"{(StatId)BitConverter.ToInt16(raw, i * 8 + 2)}={BitConverter.ToInt32(raw, i * 8 + 4)}");
                    var words = string.Join(" ", Enumerable.Range(0, 0x30 / 4).Select(i => BitConverter.ToUInt32(head, i * 4).ToString("X")));
                    return $"{words} | {string.Join(", ", stats)}";
                }

                void Walk(nuint list, string how)
                {
                    for (var n = 0; list > 0x10000 && list < 0x7FFFFFFFFFFF && n < 30 && seen.Add(list); n++)
                    {
                        string text;
                        try { text = ListText(list); } catch (Exception error) when (error is not D2Dotnet.Automation.World.AutomationInterruptedException) { return; }
                        if (text.Length == 0)
                            return;
                        output.WriteLine($"  {how} 0x{list:X}: {text}");
                        Walk(process.ReadPointer(unchecked(list + 0x50)), how + ">50");
                        list = process.ReadPointer(unchecked(list + 0x48));
                        how += ">48";
                    }
                }

                for (var o = 0; o < 0x100; o += 8)
                    Walk(process.ReadPointer(unchecked(statsEx + (nuint)o)), $"[+0x{o:X}]");
            }

            Dump("before");
            var column = int.Parse(arguments.Option("column") ?? "0");
            bot.Press(bot.Keys.UseBelt[column]);
            foreach (var wait in new[] { 300, 1500, 3000 })
            {
                Clock.Sleep(TimeSpan.FromMilliseconds(wait), "Main");
                Dump($"after +{wait} ms");
            }

            return Task.FromResult(0);
        }
    }

    // (was D2_STATES=1)
    private sealed class States(string usage) : BotCommand("re states", usage)
    {
        protected override async Task<int> RunAsync(Bot bot, GameSession session, DiagnosticArguments arguments, CancellationToken cancellationToken)
        {
            var (reader, output, process) = (session.Reader, session.Output, session.Services.GetRequiredService<GameProcess>());
            // The player's stat block before and after an antidote (the Antidote state, 178, for 30 s): which words change
            // (where the state flags are).
            var unit = reader.ReadPlayers().First(p => p.IsMainPlayer);
            // The unit itself and every block a pointer in its first 0x300 bytes leads to.
            var blocks = new List<(string Name, nuint At)> { ("unit", unit.Address) };
            for (var o = 0; o < 0x300; o += 8)
            {
                var ptr = process.ReadPointer(unchecked(unit.Address + (nuint)o));
                if (ptr > 0x10000 && ptr < 0x7FFFFFFFFFFF)
                    blocks.Add(($"[unit+0x{o:X}]", ptr));
            }

            uint[] BlockWords(nuint at)
            {
                try
                {
                    var bytes = process.ReadBytes(at, 0x1000);
                    return Enumerable.Range(0, 0x1000 / 4).Select(i => BitConverter.ToUInt32(bytes, i * 4)).ToArray();
                }
                catch (Exception error) when (error is not D2Dotnet.Automation.World.AutomationInterruptedException)
                {
                    return new uint[0x1000 / 4];
                }
            }

            var snapshots = blocks.Select(x => BlockWords(x.At)).ToList();
            output.WriteLine($"Drank: {await InventoryPanel.DrinkAsync(bot, bot.Ui, PotionType.Antidote, cancellationToken: cancellationToken)}; states read before: [{string.Join(", ", reader.ReadMainPlayer()!.States)}].");
            Clock.Sleep(TimeSpan.FromMilliseconds(1500), "Main");
            for (var b = 0; b < blocks.Count; b++)
            {
                var after = BlockWords(blocks[b].At);
                for (var i = 0; i < after.Length; i++)
                {
                    // A single new bit (a state flag) is what is wanted; counters and positions change too.
                    var diff = snapshots[b][i] ^ after[i];
                    if (diff != 0 && (diff & (diff - 1)) == 0)
                        output.WriteLine($"  {blocks[b].Name}+0x{i * 4:X}: {snapshots[b][i]:X8} -> {after[i]:X8} (bit {System.Numerics.BitOperations.Log2(diff)})");
                }
            }

            output.WriteLine($"States read after: [{string.Join(", ", reader.ReadMainPlayer()!.States)}].");
            return 0;
        }
    }

    // (was D2_PLAYERS=1)
    private sealed class Players(string usage) : BotCommand("re players", usage)
    {
        protected override async Task<int> RunAsync(Bot bot, GameSession session, DiagnosticArguments arguments, CancellationToken cancellationToken)
        {
            var (reader, process) = (session.Reader, session.Services.GetRequiredService<GameProcess>());
            if (bot.PresetPosition(ObjectId.Bank) is { } bank && bot.Player().Position.DistanceTo(bank) > 8)
                await bot.WalkToAsync(bot.GridHere(), bank, arriveWithin: 5, fight: false, cancellationToken: cancellationToken);
            foreach (var p in reader.ReadPlayers())
                session.Output.WriteLine($"  {p.Name} id {p.Id.Value} main {p.IsMainPlayer} corpse {p.IsCorpse} at {p.Position} in {p.Area}, bytes 0x1A0..0x1AF: " +
                    string.Join(" ", process.ReadBytes(p.Address + 0x1A0, 16).Select(b => b.ToString("X2"))));
            bot.Screenshot("players");
            return 0;
        }
    }

    // (was D2_INV=1, D2_TABLES)
    private sealed class Inventory(string usage) : BotCommand("re inv", usage)
    {
        protected override async Task<int> RunAsync(Bot bot, GameSession session, DiagnosticArguments arguments, CancellationToken cancellationToken)
        {
            var (reader, output) = (session.Reader, session.Output);
            var inv = reader.ReadInventory();
            var carried = inv.Items.Where(i => i.Location == ItemLocation.Inventory).ToList();
            output.WriteLine($"Gold {inv.Gold}, stash {inv.StashGold.Sum()}, free cells {TownChores.FreeCellsOf(carried)}, belt {inv.Belt.Items.Count}/{inv.Belt.Rows * 4}.");
            foreach (var item in carried)
                output.WriteLine($"  {item.Quality} {item.Class} at {item.Position} {item.Info?.InventoryWidth}x{item.Info?.InventoryHeight}");
            output.WriteLine($"Main player id {reader.ReadMainPlayer()!.Id.Value}. Item units:");
            foreach (var u in reader.ReadItemUnits(int.Parse(arguments.Option("tables") ?? "1")).Where(u => u.Where != 3))
                output.WriteLine($"  {u.Class} {u.Id.Value} where {u.Where} owner {u.Owner} page {u.Page} flags 0x{u.Flags:X8} at {u.Position}");
            foreach (var group in inv.Items.GroupBy(i => i.Location))
                output.WriteLine($"  {group.Key}: {group.Count()}");
            await InventoryPanel.OpenAsync(bot, cancellationToken: cancellationToken);
            bot.Screenshot("inventory");
            await InventoryPanel.CloseAsync(bot, cancellationToken: cancellationToken);
            return 0;
        }
    }

    // (was D2_STASHTABS=1)
    private sealed class StashTabs(string usage) : BotCommand("re stashtabs", usage)
    {
        protected override async Task<int> RunAsync(Bot bot, GameSession session, DiagnosticArguments arguments, CancellationToken cancellationToken)
        {
            var (reader, output) = (session.Reader, session.Output);
            // The gems and runes tabs (Reign of the Warlock): every carried rune and gem put on its tab, the stacks read, then
            // one Eth (or whatever rune is stacked) taken back out by a click on its slot.
            if (!reader.ReadMainPlayer()!.Area.IsTown())
                await bot.TravelToAsync(bot.Town, cancellationToken: cancellationToken);
            void Dump(string when)
            {
                output.WriteLine($"-- {when}");
                var all = reader.ReadInventory().Items;
                foreach (var g in all.Where(i => i.Location == ItemLocation.SharedStash && i.Page >= 4).GroupBy(i => (i.Page, i.Class)))
                    output.WriteLine($"  tab unit {g.Key.Page}: {g.Count()} {g.Key.Class} (ids {string.Join(" ", g.Select(i => i.Id.Value))}) quantity {g.First().GetStat(StatId.Quantity)}");
                output.WriteLine($"  cursor: {string.Join(", ", all.Where(i => i.Location == ItemLocation.Cursor).Select(i => $"{i.Class} {i.Id.Value}"))}");
                output.WriteLine($"  carried runes and gems: {string.Join(", ", all.Where(i => i.Location == ItemLocation.Inventory && StashPanel.StackTab(i) is not null).Select(i => i.Class))}");
            }
            // The raw bytes of each stacked unit, to find the count (an Emerald stack of 2 against the others' 1).
            foreach (var i in reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.SharedStash && i.Page >= 4))
                if (reader.ReadItemBytes(i.Id) is { } raw)
                {
                    output.WriteLine($"== {i.Class} {i.Id.Value}");
                    output.WriteLine($"  unit  {Convert.ToHexString(raw.Unit)}");
                    output.WriteLine($"  data  {Convert.ToHexString(raw.Data)}");
                    output.WriteLine($"  stats {Convert.ToHexString(raw.StatsEx)}");
                }
            if (!await StashPanel.OpenAsync(bot, cancellationToken: cancellationToken))
                return 1;
            var emerald = reader.ReadInventory().Items.FirstOrDefault(i => i.Location == ItemLocation.SharedStash && i.Class == ItemId.Emerald);
            if (emerald is not null)
            {
                await StashPanel.ShowTabAsync(bot, StashPanel.GemsTab, cancellationToken: cancellationToken);
                bot.Screenshot("gems tab");
                output.WriteLine("Taking one Emerald out.");
                bot.Ui.ClickLeftPanel(StashPanel.SlotCentre(bot, emerald)!.Value);
                Clock.Sleep(TimeSpan.FromMilliseconds(600), "Main");
                Dump("clicked its slot");
                bot.Screenshot("gem taken");
                if (InventoryPanel.FreePlace(reader.ReadInventory().Items, 1, 1) is { } place)
                {
                    bot.Ui.ClickRightPanel(InventoryPanel.CentreOfCells(place, 1, 1));
                    Clock.Sleep(TimeSpan.FromMilliseconds(600), "Main");
                }
                Dump("put in the inventory");
            }
            Clock.Sleep(TimeSpan.FromMilliseconds(3000), "Main");
            return 0;
        }
    }

    // (was D2_BIND=1)
    private sealed class Bind(string usage) : BotCommand("re bind", usage)
    {
        protected override async Task<int> RunAsync(Bot bot, GameSession session, DiagnosticArguments arguments, CancellationToken cancellationToken)
        {
            var (reader, output) = (session.Reader, session.Output);
            // (Stage 20 of docs/architecture.md: the one bind list, so Teleport too, as the bot binds it.)
            await bot.Hotkeys.EnsureBoundAsync(ClassCombat.SkillsToBind(bot), cancellationToken: cancellationToken);
            // The skills bound to keys, and the skills the character has.
            foreach (var binding in bot.Keys.Skills.Where(b => b.Skill != SkillId.None))
                output.WriteLine($"  {binding.Skill} on {binding.Keys.Primary}/{binding.Keys.Secondary}");
            output.WriteLine("Skills: " + string.Join(", ", reader.ReadMainPlayer()!.Skills.Select(s => $"{s.Key} {s.Value.Level}")));
            output.WriteLine("Waypoints: " + string.Join(", ", reader.ReadMainPlayer()!.AvailableWaypoints));
            return 0;
        }
    }
}
