using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Navigation;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Interaction;

// Stage 33 of docs/architecture.md: the SampleBot's Bot.TalkTo, OpenDialog and CloseDialog (Bot.Objects.cs), with the
// town of each town NPC (Bot.Tables.cs's NpcTowns, the facts' TownNpcs.NpcTown since stage 9), moved verbatim with their comments. The
// walk is the Walker's, the journey to another act's town the Traveler's, the click through memory was the seam's
// ClickUnit then, the trail's screenshot the seam's Proof. The NPC menu (Steps.Panels.NpcDialog, L2) opens and closes a dialog through
// Steps.Panels.INpcDialogOpener, which this implements (stage 69, step 6: was the ILegacyNpcDialog seam the bot forwarded
// here; a panel may not call up into L3), and so does the new-game path (Session.GameSessionManager, was ILegacySession);
// the waypoints' CloseDialog still came through ILegacyNavigation then (this travels, the travel takes waypoints, a waypoint
// that did not take her closes the dialog).
// Stage 69 (step 12): the ILegacyNavigation seam is retired: the act's map is the IActMap (the ActMapCache), the click on
// an NPC the IUnitClicks' ClickAsync (the UnitRef the bot made of the seam's arguments), the failure the ProofTrail's; the
// waypoints close a dialog through INpcDialogOpener (Lazy), which this implements.
// Stage 69 (step 13): the ILegacyInteraction seam is retired: the trail's screenshot is the ProofTrail's Proof (the bot's
// Proof forwarded to it).

/// <summary>The town NPCs: walked up to, their dialog opened (through any quest speech), and closed again.</summary>
public sealed class NpcInteractor : INpcDialogOpener, INpcTalkSteps
{
    private RoutineRunner? _runner;

    /// <summary>
    /// Runs this one's routines when they are not nested in another's: the one runner from dependency injection, which
    /// tells the panel what she does from the routines' marks (docs/architecture/supervisor.md 7.4). Left unset, one of
    /// its own with the reporter.
    /// </summary>
    public RoutineRunner Runner { get => _runner ??= new RoutineRunner(_reporter); init => _runner = value; }

    private readonly HeartbeatPlayer _player;
    private readonly IPlayerGrid _grid;
    private readonly IActMap _act;
    private readonly IUnitClicks _clicks;
    private readonly ProofTrail _proof;
    private readonly IWalker _walker;
    private readonly ITraveler _traveler;
    private readonly GameReader _reader;
    private readonly IGameInput _input;
    private readonly IGameClock _clock;
    private readonly IActivityReporter _reporter;
    private readonly ILogger _logger;

    /// <summary>NPCs talked to through <paramref name="clicks"/>.</summary>
    /// <param name="player">Her, read afresh at a safe point.</param>
    /// <param name="grid">The level's grid where she stands.</param>
    /// <param name="act">The act's map (the level's NPC presets).</param>
    /// <param name="clicks">The click on an NPC, through the game's memory.</param>
    /// <param name="proof">The failure, pictured, and the trail's screenshot.</param>
    /// <param name="walker">The walk up to an NPC.</param>
    /// <param name="traveler">The journey to an NPC's town.</param>
    /// <param name="reader">The NPCs in sight and the menus.</param>
    /// <param name="input">The Escape that closes a dialog.</param>
    /// <param name="clock">The waits.</param>
    /// <param name="reporter">The step, for the panel.</param>
    /// <param name="logger">The log lines.</param>
    public NpcInteractor(HeartbeatPlayer player, IPlayerGrid grid, IActMap act, IUnitClicks clicks, ProofTrail proof, IWalker walker, ITraveler traveler,
        GameReader reader, IGameInput input, IGameClock clock, IActivityReporter reporter, ILogger<NpcInteractor>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(act);
        ArgumentNullException.ThrowIfNull(clicks);
        ArgumentNullException.ThrowIfNull(proof);
        ArgumentNullException.ThrowIfNull(walker);
        ArgumentNullException.ThrowIfNull(traveler);
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(reporter);
        (_player, _act, _clicks, _proof, _walker, _traveler, _reader, _input, _clock, _reporter) =
            (player, act, clicks, proof, walker, traveler, reader, input, clock, reporter);
        _grid = grid;
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    private MainPlayer Player() => _player.Player();

    private void Log(string line) => InteractionLog.Line(_logger, line);

    private DateTime Now() => _clock.Time.GetUtcNow().UtcDateTime;

    /// <summary>
    /// Walks up to the NPC and talks to them: opens their dialog, lets any quest speech run for up to
    /// <paramref name="speech"/> seconds, and closes it with Esc. False when the NPC is not in sight or the dialog did
    /// not open.
    /// </summary>
    public async Task<bool> TalkToAsync(MonsterId npc, int speech = 2, CancellationToken cancellationToken = default)
    {
        var talked = new StrongBox<bool>();
        await Runner.RunAsync(TalkTo(npc, talked, speech), cancellationToken: cancellationToken).ConfigureAwait(false);
        return talked.Value;
    }

    /// <inheritdoc/>
    // (The speech's step ends with the talk, as the task closes: "listening to Jerhyn" stood on the panel while she walked
    // to Meshif and sailed, 17 December 2026.)
    public Routine TalkTo(MonsterId npc, StrongBox<bool> talked, int speech = 2)
    {
        ArgumentNullException.ThrowIfNull(talked);
        return Routines.Under($"talking to {npc}", cancellationToken => TalkToCore(npc, talked, speech, cancellationToken));
    }

    private async IAsyncEnumerable<RoutineMark> TalkToCore(MonsterId npc, StrongBox<bool> talked, int speech, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        // (A quest speech, the click starting it, is enough: Tyrael has no menu, and Jerhyn after Duriel was clicked
        // three times through his speech, each click cutting it, and the Seven Tombs were never done.)
        var opened = new StrongBox<bool>();
        await foreach (var mark in OpenDialog(npc, opened, speechIsEnough: speech > 2)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
            yield return mark;
        if (!opened.Value)
            yield break;
        // Their menu up: no speech began, so there is none to let run (a quest the talk moves on moved at the click). Only a
        // speech begun is listened to. (Cain's menu stood open 6 s at every one of 19 talks after the Blackened Temple,
        // Hell, 18 December 2026; the 2 s of every plain talk likewise.)
        if (_reader.ReadMenus().NpcInteract)
        {
            await CloseDialogAsync(cancellationToken).ConfigureAwait(false);
            talked.Value = true;
            yield break;
        }

        yield return new RoutineMark($"listening to {npc}");
        // (How long a speech runs the game does not tell: speech caps it.)
        await _clock.DelayAsync(TimeSpan.FromMilliseconds(speech * 1000), "TalkTo", cancellationToken: cancellationToken).ConfigureAwait(false);
        await CloseDialogAsync(cancellationToken).ConfigureAwait(false);
        talked.Value = true;
    }

    /// <summary>Walks up to the NPC and clicks them, leaving their dialog open; false when it did not open.</summary>
    public async Task<bool> OpenDialogAsync(MonsterId npc, bool speechIsEnough = false, CancellationToken cancellationToken = default)
    {
        var opened = new StrongBox<bool>();
        // (A task of the panel's tree, "talking to Akara", its way there and its clicks the steps under it.)
        await Runner.RunAsync(Routines.Under($"talking to {npc}", OpenDialog(npc, opened, speechIsEnough)), cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        return opened.Value;
    }

    /// <summary>
    /// <see cref="OpenDialogAsync"/> as a routine (docs/architecture/supervisor.md, 7.4): a mark before the way to the
    /// NPC's town, each walk towards or up to them, and each click; <paramref name="opened"/> says at its end whether their
    /// dialog opened (or their speech began, when that is enough).
    /// </summary>
    /// <param name="npc">Whom to talk to.</param>
    /// <param name="opened">Set at the end: true when the dialog opened.</param>
    /// <param name="speechIsEnough">True when a speech begun is enough (a quest's talk).</param>
    public Routine OpenDialog(MonsterId npc, StrongBox<bool> opened, bool speechIsEnough = false)
    {
        ArgumentNullException.ThrowIfNull(opened);
        return cancellationToken => OpenDialogCore(npc, opened, speechIsEnough, cancellationToken);
    }

    private async IAsyncEnumerable<RoutineMark> OpenDialogCore(MonsterId npc, StrongBox<bool> opened, bool speechIsEnough,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        // An NPC of another act's town: there first. (After Countess runs the new game began in the Rogue Encampment,
        // and the Golden Bird's Meshif and Alkor were looked for there, between the stash and the town's middle, twenty
        // times over.)
        // (The town each town NPC stands in, not Cain or Tyrael, who stand in several: the facts' TownNpcs, which was
        // Bot.NpcTowns.)
        if (TownNpcs.NpcTown(npc) is { } npcTown && Player().Area != npcTown)
        {
            Log($"{npc} lives in {npcTown}: going there first.");
            yield return new RoutineMark($"going to {npcTown}, where {npc} lives");
            await foreach (var mark in Journeys.To(_traveler, npcTown)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
        }

        var level = _act.Act[Player().Area];
        // A click that started the NPC's quest speech instead of the menu (a text box at the top, no menu: Akara after
        // the Forgotten Tower, Cain after Tristram): the next click, from where she stands, opens the menu.
        var spoke = false;
        for (var attempt = 0; attempt < 4; attempt++)
        {
            if (_reader.ReadMonsters().FirstOrDefault(m => m.Class == npc) is not { } who)
            {
                // Out of sight (units are in memory only near the player): walk to where the level places the NPC, else
                // towards the town's centre, where the NPCs stand.
                // Some NPCs have no preset of their own but stand at an object placed for them (Hratli's start and end
                // positions): try each in turn, the end one first.
                var homes = level.Presets.Where(p => p.Kind == PresetKind.Npc && p.ClassId == (int)npc)
                    .Concat(level.Presets.Where(p => p.Kind == PresetKind.Object
                        && Enum.GetName((ObjectId)p.ClassId) is { } name && name.StartsWith(npc.ToString(), StringComparison.Ordinal)
                        // (Or a place holder: Jerhyn stands at JerhynPlaceHolder1 before the palace and at 2 inside it once it
                        // is open, and after Duriel he was looked for at the town's centre, 17 December 2026.)
                        && (name.Contains("Position", StringComparison.Ordinal) || name.Contains("PlaceHolder", StringComparison.Ordinal)))
                        // (The later place first: where the NPC moves to as the act goes on.)
                        .OrderBy(p => Enum.GetName((ObjectId)p.ClassId)! is var name && (name.Contains("End", StringComparison.Ordinal) || name.EndsWith('2')) ? 0 : 1))
                    .Select(p => level.ToWorld(p.Position))
                    .Append(level.ToWorld(new Point(level.Collision!.Width / 2, level.Collision.Height / 2)))
                    .ToList();
                var home = homes[attempt % homes.Count];
                Log($"{npc} is not in sight: walking to {home}.");
                yield return new RoutineMark($"walking to where {npc} stands");
                // Until the NPC is in sight close by: one seen at the edge of the loaded units (Fara 17 away) drops out
                // again, and the next attempt walked to the town's centre and back, round and round.
                await foreach (var mark in Walks.To(_walker, _grid.GridHere(), home, 5, fight: false,
                    until: () => _reader.ReadMonsters().FirstOrDefault(m => m.Class == npc) is { } seen && Player().Position.DistanceTo(seen.Position) <= 12, what: npc.ToString())(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                    yield return mark;
                continue;
            }

            Log($"{npc}: attempt {attempt}, at {who.Position}, {Player().Position.DistanceTo(who.Position):F1} away, line {(_grid.GridHere().IsLineClear(Player().Position, who.Position) ? "clear" : "blocked")}.");
            // Up to the NPC on a side with nothing between (not behind a tent wall): the nearest such spot, another
            // one after a failed try.
            var grid = _grid.GridHere();
            var here = Player().Position;
            if (!spoke && (here.DistanceTo(who.Position) > 5 || !grid.IsLineClear(here, who.Position) || attempt > 0))
            {
                yield return new RoutineMark(attempt == 0 ? $"going up to {npc}" : $"coming at {npc} from another side");
                var tried = attempt;
                var way = grid.FindPathTo(here, p =>
                    p.DistanceTo(who.Position) is var d && d <= 4 && d >= 2 && grid.IsLineClear(p, who.Position)
                    && (tried == 0 || p.DistanceTo(here) >= 3), maxLength: 250);
                var (to, within) = way is { Count: > 0 } ? (way[^1], 1) : (who.Position, 4);
                await foreach (var mark in Walks.To(_walker, grid, to, within, fight: false, what: npc.ToString())(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                    yield return mark;
            }

            // NPCs wander: aim at where they are now, at heights up their body, and click once the game says the NPC
            // is under the cursor (a click on the ground beside them walks instead).
            // The click once she stands: the walk up ends with her still in her stride and its last move key on its way, and
            // a click then was not taken (run2943: 6 of some 55 first clicks after a walk-up, Lysander, Fara, Drognan, Elzix,
            // Greiz, each with her standing 2 away afterwards in her town stance, not walked up, no menu; the next click, from
            // where she stood, opened it at once; the same at Akara, Kashya, Charsi, Drehya, Malah, Larzuk... in the runs
            // before). She stands a frame or two after the walk; StopCap caps it.
            yield return new RoutineMark($"clicking {npc}");
            var walkedUp = Player().Mode;
            await _clock.PollAsync(() => Player().IsIdle, StopCap, "OpenDialog.Stop", cancellationToken).ConfigureAwait(false);
            var npcNow = _reader.ReadMonsters().FirstOrDefault(m => m.Id == who.Id) ?? who;
            var before = Player();
            if (await _clicks.ClickAsync(new UnitRef(UnitType.Monster, who.Id, npcNow.Position, $"Npc:{(int)npc}", null, (0, -50)), cancellationToken: cancellationToken).ConfigureAwait(false))
            {
                var clickedAt = Now();
                var deadline = clickedAt.AddSeconds(4);
                var moved = false;
                spoke = false;
                // (Which panel flags came on after the click, to find the speech's: it shows no menu, and the memory
                // was not known to tell it; 17 December 2026, Cain's "Excellent! You have a Horadric Staff" taken as a
                // click missed.)
                var flagsBefore = _reader.ReadPanelFlagsSet().ToHashSet();
                var flagsCame = new SortedSet<int>();
                while (Now() < deadline && !_reader.ReadMenus().NpcInteract)
                {
                    flagsCame.UnionWith(_reader.ReadPanelFlagsSet().Where(f => !flagsBefore.Contains(f)));
                    // Standing beside the NPC with no menu: the click was not taken (or began their speech); clicked again
                    // at once rather than after 4 s and a walk to another side (24 s at Cain). The game shows a click not
                    // taken at once: one on an NPC either walks her up to them or, in reach, opens the menu within a few
                    // frames. So: she never left the spot the click found her on, standing, for NotTakenAfter. A speech
                    // begun cannot be told from that in the game's memory, so a talk that may end on the speech
                    // (speechIsEnough), and a walk up that ended without a menu, still give it SpeechAfter. (Was 1.2 s for
                    // every click: 1.2 s standing at each one not taken, run2943.)
                    var me = Player();
                    moved |= me.Position != before.Position || !me.IsIdle;
                    if (me.IsIdle && Now() - clickedAt > (moved || speechIsEnough ? SpeechAfter : NotTakenAfter)
                        && me.Position.DistanceTo((_reader.ReadMonsters().FirstOrDefault(m => m.Id == who.Id) ?? who).Position) <= 4)
                    {
                        spoke = true;
                        break;
                    }

                    await _clock.DelayAsync(GameFrame, "OpenDialog", cancellationToken: cancellationToken).ConfigureAwait(false);
                }

                if (_reader.ReadMenus().NpcInteract)
                {
                    // (How long the game took, to check NotTakenAfter against: logged only when it was slower than that.)
                    if (Now() - clickedAt > NotTakenAfter)
                        Log($"{npc}: the dialog opened {(Now() - clickedAt).TotalMilliseconds:F0} ms after the click ({(moved ? "she walked up" : "from where she stood")}){Came(flagsCame)}.");
                    // (What the talk is for is shown again once the menu is up: the runner puts it back as the task ends.)
                    opened.Value = true;
                    yield break;
                }

                if (spoke && speechIsEnough)
                {
                    Log($"{npc}: the click began their speech; it is let run, not clicked through{Came(flagsCame)}.");
                    yield return new RoutineMark($"listening to {npc}");
                    opened.Value = true;
                    yield break;
                }

                // (Cain in Nightmare's camp took four tries at 2,2 away with the line clear, 24 s: why each failed.)
                Log($"{npc}: clicked, but no dialog in {(Now() - clickedAt).TotalMilliseconds:F0} ms ({(spoke ? moved ? "she walked up and stood" : "the click not taken: she never moved" : "gave up")}); "
                    + $"after the walk her mode {walkedUp}, at the click {before.Mode} at {before.Position}{Came(flagsCame)}, menus {_reader.ReadMenus()}, now {Player().Position.DistanceTo((_reader.ReadMonsters().FirstOrDefault(m => m.Id == who.Id) ?? who).Position):F1} away, her mode {Player().Mode}.");
                _proof.Proof($"{npc}-no-dialog");
            }
            else
                Log($"{npc}: the click did not land on them (at {npcNow.Position}).");
        }

        _proof.Failure($"Could not open {npc}'s dialog.");
    }

    // The panel flags that came on after a click, for the log.
    private static string Came(IReadOnlyCollection<int> flags) =>
        flags.Count == 0 ? "" : $"; panel flags that came on: {string.Join(", ", flags.Select(f => $"0x{f:X2}"))}";

    // One of the game's frames (25 a second): how often the game can show what a click did.
    private static readonly TimeSpan GameFrame = TimeSpan.FromSeconds(1.0 / 25);

    // A click on an NPC not taken: she has neither moved nor got the menu after this. In reach the menu comes a server
    // frame after the click (single player: the client's packet read the next frame, the answer the one after), out of
    // reach she starts walking the frame after; 8 frames is twice the slowest of those with room for a busy frame.
    private static readonly TimeSpan NotTakenAfter = 8 * GameFrame;

    // A click that may have begun the NPC's quest speech: the memory shows no sign of one, so it is given this before the
    // next click (the old wait for every click, kept for these).
    private static readonly TimeSpan SpeechAfter = TimeSpan.FromSeconds(1.2);

    // Caps the wait for her to stand after the walk up: she stands a frame or two after the walk's last step; the cap
    // only keeps a stance the reads miss from holding the click.
    private static readonly TimeSpan StopCap = 10 * GameFrame;

    // (The opener's: the NPC menu's and the new-game path's open, without the speech's leave.)
    Task<bool> INpcDialogOpener.OpenDialogAsync(MonsterId npc, CancellationToken cancellationToken) =>
        OpenDialogAsync(npc, cancellationToken: cancellationToken);

    /// <summary>Closes an NPC dialog and anything it opened (a speech, a shop) with Esc.</summary>
    public async Task CloseDialogAsync(CancellationToken cancellationToken = default)
    {
        for (var i = 0; i < 3 && (_reader.ReadMenus() is { NpcInteract: true } or { NpcShop: true }); i++)
        {
            _input.PressKey(VirtualKeys.Escape);
            // (Until both are closed; an Esc too many would open the game's own menu, so the next waits as long as it did.)
            await _clock.PollAsync(() => _reader.ReadMenus() is { NpcInteract: false, NpcShop: false }, TimeSpan.FromMilliseconds(300), "CloseDialog", cancellationToken).ConfigureAwait(false);
        }
    }
}
