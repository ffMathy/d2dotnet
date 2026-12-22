// The commands that play the game (stage 67 of the architecture's migration), on the library's L3/L4 types: the SampleBot's
// composite probes D2_GOTO, D2_VISIT, D2_HOME and D2_CHORES, moved from Program.cs (GoalHost.Run.cs at stage 65) with
// their comments, over the GameAgent where they called the bot (its travel, walk, retreat and town visit); and the
// scripts of stage 59's AgentScript (D2_RUN="act 2"...), which `d2dotnet run` takes over. Their environment's other
// variables are options (D2_VIA --via, D2_DUMP --dump), the console the session's output. They run inside what plays the
// game (the SampleBot, D2_RUN set by `d2dotnet run`), in its GameSession.
using D2Dotnet.Automation;
using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Town;
using D2Dotnet.Automation.Goals;
using D2Dotnet.Automation.Quests;
using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Tools.Commands;

/// <summary>
/// A command that plays the game: its name, its usage, and its body over the session. The positional arguments it needs
/// are checked first; when one is missing, its usage is shown (exit 1).
/// </summary>
public abstract class GameCommand : IGameCommand
{
    /// <inheritdoc />
    public abstract string Name { get; }

    /// <inheritdoc />
    public abstract string Usage { get; }

    /// <inheritdoc />
    public virtual bool IsRun => false;

    /// <summary>How many positional arguments the command needs.</summary>
    protected virtual int RequiredArguments => 0;

    /// <inheritdoc />
    public Task<int> RunAsync(GameSession session, DiagnosticArguments arguments, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(arguments);
        if (arguments.Positional.Count < RequiredArguments)
        {
            session.Output.WriteLine($"Usage: d2dotnet {Name} {Usage}");
            return Task.FromResult(1);
        }

        return RunCoreAsync(session, arguments, cancellationToken);
    }

    /// <summary>The command's body.</summary>
    protected abstract Task<int> RunCoreAsync(GameSession session, DiagnosticArguments arguments, CancellationToken cancellationToken);
}

/// <summary>
/// One of the scripts over the <see cref="GameAgent"/> (stage 59's AgentScript, D2_RUN="act 2"): run as the bot's run,
/// their corpse first; 0 when it did what was asked, 1 when not, 2 for words it does not take.
/// </summary>
public abstract class AgentScriptCommand : GameCommand
{
    /// <inheritdoc />
    public sealed override bool IsRun => true;

    /// <inheritdoc />
    protected sealed override async Task<int> RunCoreAsync(GameSession session, DiagnosticArguments arguments, CancellationToken cancellationToken)
    {
        if (await RunScriptAsync(session.Agent, arguments.Positional, cancellationToken).ConfigureAwait(false) is not { } result)
        {
            session.Output.WriteLine($"D2_RUN: \"{Name} {string.Join(' ', arguments.Positional)}\" is no command ({GameCommandRunner.ScriptCommands}).");
            return 2;
        }

        return result ? 0 : 1;
    }

    /// <summary>The script's body: whether it did what was asked, or null when <paramref name="rest"/> is not its words.</summary>
    protected abstract Task<bool?> RunScriptAsync(GameAgent agent, IReadOnlyList<string> rest, CancellationToken cancellationToken);

    /// <summary>Runs <paramref name="step"/>, then says whether <paramref name="done"/> holds.</summary>
    // (AgentScript.DoAsync, moved.)
    protected static async Task<bool?> DoAsync(Func<Task> step, Func<bool> done)
    {
        ArgumentNullException.ThrowIfNull(step);
        ArgumentNullException.ThrowIfNull(done);
        await step().ConfigureAwait(false);
        return done();
    }
}

/// <summary><c>d2dotnet run goto &lt;Area:x,y&gt; [--via &lt;Area&gt;]</c> (was D2_GOTO, D2_VIA).</summary>
public sealed class GotoCommand : GameCommand
{
    /// <inheritdoc />
    public override string Name => "run goto";

    /// <inheritdoc />
    public override string Usage => "<Area:x,y> [--via <Area>]: travels there (fighting on the way) and walks up to the point";

    /// <inheritdoc />
    protected override int RequiredArguments => 1;

    /// <inheritdoc />
    protected override async Task<int> RunCoreAsync(GameSession session, DiagnosticArguments arguments, CancellationToken cancellationToken)
    {
        var (agent, reader, output) = (session.Agent, session.Reader, session.Output);
        // Travels to "Area:x,y" (the bot's own travel, fighting on the way) and walks up to the point.
        var parts = arguments.Positional[0].Split(':');
        var c = parts[1].Split(',').Select(int.Parse).ToArray();
        // (--via, was D2_VIA: an area to go to first, a waypoint's.)
        if (arguments.Option("via") is { Length: > 0 } via)
            await agent.Travel.ToAsync(Enum.Parse<AreaId>(via, ignoreCase: true), cancellationToken).ConfigureAwait(false);
        await agent.Travel.ToAsync(Enum.Parse<AreaId>(parts[0], ignoreCase: true), cancellationToken).ConfigureAwait(false);
        await agent.Travel.WalkUpToAsync(new Point(c[0], c[1]), arriveWithin: 3, cancellationToken).ConfigureAwait(false);
        output.WriteLine($"At {reader.ReadMainPlayer()!.Position} in {reader.ReadMainPlayer()!.Area}.");
        return 0;
    }
}

/// <summary>
/// <c>d2dotnet run visit &lt;Area[:via]&gt; [--dump &lt;file&gt;]</c> (was D2_VISIT, D2_DUMP), or <c>d2dotnet run visit
/// &lt;someone&gt;</c> (an NPC or a monster: to the NPC's town, then up to them).
/// </summary>
public sealed class VisitCommand : GameCommand
{
    /// <inheritdoc />
    public override string Name => "run visit";

    /// <inheritdoc />
    public override string Usage =>
        "<Area[:via]> [--dump <file>] | <someone>: to an area (its rooms and collision against the map written, then back to town), or up to someone (Akara)";

    /// <inheritdoc />
    protected override int RequiredArguments => 1;

    /// <inheritdoc />
    protected override async Task<int> RunCoreAsync(GameSession session, DiagnosticArguments arguments, CancellationToken cancellationToken)
    {
        var (agent, reader, output) = (session.Agent, session.Reader, session.Output);
        var visitSpec = arguments.Positional[0];
        if (!Enum.TryParse<AreaId>(visitSpec.Split(':')[0], ignoreCase: true, out _)
            && Enum.TryParse<MonsterId>(visitSpec, ignoreCase: true, out var who))
        {
            // (Stage 67: someone visited, `run visit Akara`: to their town first when the character is elsewhere, as the agent's talk
            // goes, then up to them where they are seen, else where the level places them.)
            if (TownNpcs.NpcTown(who) is { } town && agent.State.Player.Area != town)
                await agent.Travel.ToAsync(town, cancellationToken).ConfigureAwait(false);
            await agent.Travel.WalkToAsync(who, cancellationToken).ConfigureAwait(false);
            var me = reader.ReadMainPlayer()!;
            var them = reader.ReadMonsters().FirstOrDefault(m => m.Class == who);
            output.WriteLine($"At {me.Position} in {me.Area}{(them is null ? $"; {who} not in sight" : $", {me.Position.DistanceTo(them.Position):F0} from {who}")}.");
            return them is null ? 1 : 0;
        }

        // "Area[:via]": travels there (the bot's own travel, fighting; through "via" first, a waypoint's), and writes each
        // loaded room whose collision differs from the generated map to --dump (default collision-dump.txt): the game's
        // and the map's raw flags side by side. Then back to town. On trouble: back to town.
        var parts = visitSpec.Split(':');
        var dump = arguments.Option("dump") ?? "collision-dump.txt";
        try
        {
            if (parts.Length > 1)
                await agent.Travel.ToAsync(Enum.Parse<AreaId>(parts[1], ignoreCase: true), cancellationToken).ConfigureAwait(false);
            await agent.Travel.ToAsync(Enum.Parse<AreaId>(parts[0], ignoreCase: true), cancellationToken).ConfigureAwait(false);
            session.Clock.Sleep(TimeSpan.FromMilliseconds(1500), "Main", cancellationToken);
            var grid = session.GridHere();
            var level = grid.Levels[0];
            // The game's rooms against the generated ones: lvlprest row and file.
            var gameRooms = reader.ReadLevelRooms();
            output.WriteLine($"{level.Id}: the game has {gameRooms.Count} rooms, the map {level.Rooms.Count}.");
            foreach (var mine in level.Rooms)
            {
                var theirs = gameRooms.FirstOrDefault(r => r.Bounds == mine.Bounds);
                var same = theirs is not null && theirs.LevelPreset == mine.LevelPreset && theirs.MapFile == mine.MapFile;
                output.WriteLine($"  tile {mine.Bounds.X},{mine.Bounds.Y}: map lvlprest {mine.LevelPreset} file {mine.MapFile}; game {(theirs is null ? "no such room" : $"lvlprest {theirs.LevelPreset} file {theirs.MapFile}")}{(same ? "" : "   <== differs")}");
            }

            using var writer = new StreamWriter(dump);
            foreach (var room in reader.ReadRoomCollisions().Where(r => r.Area == level.Id))
            {
                var rows = new List<string>();
                var differ = 0;
                for (var y = room.Bounds.Y; y < room.Bounds.Bottom; y++)
                {
                    var gameRow = new System.Text.StringBuilder();
                    var mapRow = new System.Text.StringBuilder();
                    for (var x = room.Bounds.X; x < room.Bounds.Right; x++)
                    {
                        var local = level.ToLocal(new Point(x, y));
                        var mapFlags = level.Collision!.Contains(local.X, local.Y) ? level.Collision[local] : (ushort)0xFFFF;
                        var gameFlags = room[new Point(x, y)];
                        if (((gameFlags ^ mapFlags) & 1) != 0)
                            differ++;
                        gameRow.Append((gameFlags & 1) != 0 ? '#' : '.');
                        mapRow.Append((mapFlags & 1) != 0 ? '#' : mapFlags == 0xFFFF ? ' ' : '.');
                    }

                    rows.Add($"{y,6} {gameRow}   {mapRow}");
                }

                writer.WriteLine($"{room.Area} room {room.Bounds.X},{room.Bounds.Y} {room.Bounds.Width}x{room.Bounds.Height} (level-local tile {(room.Bounds.X - level.Origin.X) / 5},{(room.Bounds.Y - level.Origin.Y) / 5}): {differ} differ (game | map)");
                if (differ > 0)
                    rows.ForEach(writer.WriteLine);
            }

            output.WriteLine($"Wrote {dump}.");
        }
        catch (Exception e) when (e is not D2Dotnet.Automation.World.AutomationInterruptedException)
        {
            output.WriteLine($"Trouble: {e.Message}");
        }

        await agent.Town.RetreatAsync("Back from a visit.", cancellationToken).ConfigureAwait(false);
        return 0;
    }
}

/// <summary><c>d2dotnet run home</c> (was D2_HOME=1).</summary>
public sealed class HomeCommand : GameCommand
{
    /// <inheritdoc />
    public override string Name => "run home";

    /// <inheritdoc />
    public override string Usage => ": to town by portal and healed there (their own retreat)";

    /// <inheritdoc />
    protected override async Task<int> RunCoreAsync(GameSession session, DiagnosticArguments arguments, CancellationToken cancellationToken)
    {
        var reader = session.Reader;
        // To town by portal and healed there (the bot's own retreat).
        await session.Agent.Town.RetreatAsync("A probe.", cancellationToken).ConfigureAwait(false);
        session.Output.WriteLine($"In {reader.ReadMainPlayer()!.Area}, life {reader.ReadMainPlayer()!.LifePercent}%.");
        return 0;
    }
}

/// <summary><c>d2dotnet run chores</c> (was D2_CHORES=1).</summary>
public sealed class ChoresCommand : GameCommand
{
    /// <inheritdoc />
    public override string Name => "run chores";

    /// <inheritdoc />
    public override string Usage => ": to town and the town chores (the mercenary hired and dressed among them), then what the mercenary wears";

    /// <inheritdoc />
    protected override async Task<int> RunCoreAsync(GameSession session, DiagnosticArguments arguments, CancellationToken cancellationToken)
    {
        var (agent, reader, output) = (session.Agent, session.Reader, session.Output);
        // To town and the town chores only (hiring and dressing the mercenary among them), then what the mercenary wears.
        // (Stage 67: the agent's town visit, which sees the healer first, as --town's does; D2_CHORES visited without.)
        await agent.Travel.ToAsync(agent.State.Town, cancellationToken).ConfigureAwait(false);
        await agent.Town.VisitAsync(TownVisitProfile.Full, cancellationToken).ConfigureAwait(false);
        var mercenary = reader.ReadMonsters().FirstOrDefault(m => m.IsMercenary);
        output.WriteLine($"Mercenary: {mercenary?.Class.ToString() ?? "none"} (level {mercenary?.GetStat(StatId.Level)}, strength {mercenary?.GetStat(StatId.Strength)}, dexterity {mercenary?.GetStat(StatId.Dexterity)}); wears [{string.Join(", ", reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Mercenary).Select(i => $"{i.Quality} {i.Class}"))}].");
        foreach (var item in reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Inventory))
            output.WriteLine($"  carried {item.Quality} {item.Class}: mercenary slot {(mercenary is null ? "-" : session.Gear.MercenarySlotOf(item, mercenary.Class).ToString())}, score {session.Gear.MercenaryScore(item)}");
        return 0;
    }
}

/// <summary><c>d2dotnet run act &lt;N&gt;</c> (was D2_RUN="act N"): Act N completed through the goal runner.</summary>
public sealed class ActCommand : AgentScriptCommand
{
    /// <inheritdoc />
    public override string Name => "run act";

    /// <inheritdoc />
    public override string Usage => "<1-5>: the act's quests completed through the goal runner";

    /// <inheritdoc />
    protected override async Task<bool?> RunScriptAsync(GameAgent agent, IReadOnlyList<string> rest, CancellationToken cancellationToken) =>
        rest.Count == 1 && int.TryParse(rest[0], out var act) && act is >= 1 and <= 5
            ? await agent.Acts.CompleteAsync((ActId)(act - 1), cancellationToken: cancellationToken).ConfigureAwait(false)
            : null;
}

/// <summary><c>d2dotnet run quest &lt;QuestId&gt;</c> (was D2_RUN="quest ...").</summary>
public sealed class QuestCommand : AgentScriptCommand
{
    /// <inheritdoc />
    public override string Name => "run quest";

    /// <inheritdoc />
    public override string Usage => "<QuestId>: every part of the quest the catalogue has";

    /// <inheritdoc />
    protected override async Task<bool?> RunScriptAsync(GameAgent agent, IReadOnlyList<string> rest, CancellationToken cancellationToken) =>
        rest.Count == 1 && Enum.TryParse<QuestId>(rest[0], ignoreCase: true, out var quest)
            ? await agent.Quests.CompleteAsync(quest, cancellationToken).ConfigureAwait(false)
            : null;
}

/// <summary><c>d2dotnet run level &lt;N&gt;</c>: levelling, where the character levels best, until the character is of that level; no quest.</summary>
public sealed class LevelCommand : AgentScriptCommand
{
    /// <inheritdoc />
    public override string Name => "run level";

    /// <inheritdoc />
    public override string Usage => "<1-99>: levels until that level, where the character levels best, and nothing else";

    /// <inheritdoc />
    protected override async Task<bool?> RunScriptAsync(GameAgent agent, IReadOnlyList<string> rest, CancellationToken cancellationToken) =>
        rest.Count == 1 && int.TryParse(rest[0], out var level) && level is >= 1 and <= 99 && agent.Levelling is { } levelling
            ? await agent.RunGoalAsync(Goals.ReachLevel(level, levelling), cancellationToken).ConfigureAwait(false)
            : null;
}

/// <summary><c>d2dotnet run travel &lt;AreaId&gt;</c> (was D2_RUN="travel ...").</summary>
public sealed class TravelCommand : AgentScriptCommand
{
    /// <inheritdoc />
    public override string Name => "run travel";

    /// <inheritdoc />
    public override string Usage => "<AreaId>: to the area, by waypoint, portal, warps or walking";

    /// <inheritdoc />
    protected override async Task<bool?> RunScriptAsync(GameAgent agent, IReadOnlyList<string> rest, CancellationToken cancellationToken) =>
        rest.Count == 1 && Enum.TryParse<AreaId>(rest[0], ignoreCase: true, out var area)
            ? await DoAsync(() => agent.Travel.ToAsync(area, cancellationToken), () => agent.State.Player.Area == area).ConfigureAwait(false)
            : null;
}

/// <summary><c>d2dotnet run talk &lt;MonsterId&gt;</c> (was D2_RUN="talk ...").</summary>
public sealed class TalkCommand : AgentScriptCommand
{
    /// <inheritdoc />
    public override string Name => "run talk";

    /// <inheritdoc />
    public override string Usage => "<MonsterId>: to the NPC's town, up to them, their dialog opened and closed";

    /// <inheritdoc />
    protected override async Task<bool?> RunScriptAsync(GameAgent agent, IReadOnlyList<string> rest, CancellationToken cancellationToken) =>
        rest.Count == 1 && Enum.TryParse<MonsterId>(rest[0], ignoreCase: true, out var npc)
            ? await agent.Npcs.TalkToAsync(npc, cancellationToken).ConfigureAwait(false)
            : null;
}

/// <summary><c>d2dotnet run kill &lt;MonsterId&gt;</c> (was D2_RUN="kill ...").</summary>
public sealed class KillCommand : AgentScriptCommand
{
    /// <inheritdoc />
    public override string Name => "run kill";

    /// <inheritdoc />
    public override string Usage => "<MonsterId>: the monster in sight fought until dead, by its boss tactic";

    /// <inheritdoc />
    protected override async Task<bool?> RunScriptAsync(GameAgent agent, IReadOnlyList<string> rest, CancellationToken cancellationToken) =>
        rest.Count == 1 && Enum.TryParse<MonsterId>(rest[0], ignoreCase: true, out var monster)
            ? await agent.Combat.KillAsync(monster, cancellationToken).ConfigureAwait(false)
            : null;
}

/// <summary><c>d2dotnet run town</c> (was D2_RUN="town"): the full town visit.</summary>
public sealed class TownCommand : AgentScriptCommand
{
    /// <inheritdoc />
    public override string Name => "run town";

    /// <inheritdoc />
    public override string Usage => ": to town, the healer, then the full town visit";

    /// <inheritdoc />
    protected override async Task<bool?> RunScriptAsync(GameAgent agent, IReadOnlyList<string> rest, CancellationToken cancellationToken) =>
        rest.Count == 0
            ? await DoAsync(() => agent.Town.VisitAsync(TownVisitProfile.Full, cancellationToken), () => true).ConfigureAwait(false)
            : null;
}

/// <summary><c>d2dotnet run runeword best|&lt;name&gt; [mercenary]</c> (was D2_RUN="runeword ...").</summary>
public sealed class RunewordCommand : AgentScriptCommand
{
    /// <inheritdoc />
    public override string Name => "run runeword";

    /// <inheritdoc />
    public override string Usage => "best | <name> [mercenary]: the best runeword their runes make, or one by name, made in town";

    /// <inheritdoc />
    protected override async Task<bool?> RunScriptAsync(GameAgent agent, IReadOnlyList<string> rest, CancellationToken cancellationToken) => rest switch
    {
        ["best"] => await agent.Runewords.ObtainBestAsync(cancellationToken).ConfigureAwait(false),
        [var name] => await agent.Runewords.ObtainAsync(name, forMercenary: false, cancellationToken).ConfigureAwait(false),
        [var name, "mercenary"] => await agent.Runewords.ObtainAsync(name, forMercenary: true, cancellationToken).ConfigureAwait(false),
        _ => null,
    };
}

/// <summary><c>d2dotnet run game</c> (was D2_RUN="game"): every quest up to Hell.</summary>
public sealed class GameCompleteCommand : AgentScriptCommand
{
    /// <inheritdoc />
    public override string Name => "run game";

    /// <inheritdoc />
    public override string Usage => ": every quest of every act, up to Hell, through the goal runner";

    /// <inheritdoc />
    protected override async Task<bool?> RunScriptAsync(GameAgent agent, IReadOnlyList<string> rest, CancellationToken cancellationToken) =>
        rest.Count == 0
            ? await agent.RunGoalAsync(Goals.CompleteGame(Difficulty.Hell, QuestScope.AllQuests, agent.Catalog), cancellationToken).ConfigureAwait(false)
            : null;
}

/// <summary>The commands that play the game and are made of the library's types alone (stage 67).</summary>
public static class GameCommands
{
    /// <summary>Every such command, a new instance of each.</summary>
    public static IReadOnlyList<IGameCommand> All() =>
    [
        // The composite probes (was D2_GOTO, D2_VISIT, D2_HOME, D2_CHORES).
        new GotoCommand(),
        new PortalTimingCommand(),
        new SelfBlastCommand(),
        new CharacterScreenCommand(),
        new VisitCommand(),
        new HomeCommand(),
        new ChoresCommand(),
        // The scripts over the agent (was D2_RUN, AgentScript of stage 59).
        new ActCommand(),
        new QuestCommand(),
        new LevelCommand(),
        new TravelCommand(),
        new TalkCommand(),
        new KillCommand(),
        new TownCommand(),
        new RunewordCommand(),
        new GameCompleteCommand(),
    ];
}
