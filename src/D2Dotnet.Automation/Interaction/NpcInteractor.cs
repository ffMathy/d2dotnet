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

// Stage 33 of the architecture's migration: the SampleBot's Bot.TalkTo, OpenDialog and CloseDialog (Bot.Objects.cs), with the
// town of each town NPC (Bot.Tables.cs's NpcTowns, the facts' TownNpcs.NpcTown since stage 9), moved verbatim with their comments. The
// walk is the Walker's, the journey to another act's town the Traveler's, the click through memory was the seam's
// ClickUnit then, the trail's screenshot the seam's Proof. The NPC menu (Steps.Panels.NpcDialog, L2) opens and closes a dialog through
// Steps.Panels.INpcDialogOpener, which this implements (stage 69, step 6: was the ILegacyNpcDialog seam the bot forwarded
// here; a panel may not call up into L3), and so does the new-game path (Session.GameSessionManager, was ILegacySession);
// the waypoints' CloseDialog still came through ILegacyNavigation then (this travels, the travel takes waypoints, a waypoint
// that did not take them closes the dialog).
// Stage 69 (step 12): the ILegacyNavigation seam is retired: the act's map is the IActMap (the ActMapCache), the click on
// an NPC the IUnitClicks' ClickAsync (the UnitRef the bot made of the seam's arguments), the failure the ProofTrail's; the
// waypoints close a dialog through INpcDialogOpener (Lazy), which this implements.
// Stage 69 (step 13): the ILegacyInteraction seam is retired: the trail's screenshot is the ProofTrail's Proof (the bot's
// Proof forwarded to it).

/// <summary>The town NPCs: walked up to, their dialog opened (through any quest speech), and closed again.</summary>
public sealed class NpcInteractor : INpcDialogOpener, INpcTalk
{
    private StepScope? _steps;

    /// <summary>
    /// The step scope its checkpoints and tasks are told in: the one from dependency injection, which tells the panel
    /// what the character does (.claude/rules/flow-and-interrupts.md). Left unset, one of its own.
    /// </summary>
    public StepScope Steps { get => _steps ??= new StepScope(_reporter); init => _steps = value; }

    private readonly HeartbeatPlayer _player;
    private readonly IPlayerGrid _grid;
    private readonly IActMap _act;
    private readonly IUnitClicks _clicks;
    private readonly ProofTrail _proof;
    private readonly Wolverine.IMessageBus _bus;
    private readonly ITraveler _traveler;
    private readonly GameReader _reader;
    private readonly IGameInput _input;
    private readonly IGameClock _clock;
    private readonly IActivityReporter _reporter;
    private readonly ILogger _logger;

    // Where each NPC was last seen on a town's map (kept with the map itself, so a new map of the town starts afresh): the
    // first place to look for one out of sight. (Larzuk has no preset of their own, so only the town's centre was left, 75 from
    // their smithy, and every look ended there at once: "Could not open Larzuk's dialog" four times in five minutes, run3712
    // 18:21-18:25, 20 December 2026.)
    private readonly ConditionalWeakTable<MapLevel, Dictionary<MonsterId, Point>> _seen = [];

    /// <summary>Closes a panel left open before an NPC is clicked (the inventory over the game takes the click).</summary>
    public PanelCloser? Panels { get; init; }

    /// <summary>NPCs talked to through <paramref name="clicks"/>.</summary>
    /// <param name="player">Them, read afresh at a safe point.</param>
    /// <param name="grid">The level's grid where the character stands.</param>
    /// <param name="act">The act's map (the level's NPC presets).</param>
    /// <param name="clicks">The click on an NPC, through the game's memory.</param>
    /// <param name="proof">The failure, pictured, and the trail's screenshot.</param>
    /// <param name="bus">The walk up to an NPC.</param>
    /// <param name="traveler">The journey to an NPC's town.</param>
    /// <param name="reader">The NPCs in sight and the menus.</param>
    /// <param name="input">The Escape that closes a dialog.</param>
    /// <param name="clock">The waits.</param>
    /// <param name="reporter">The step, for the panel.</param>
    /// <param name="logger">The log lines.</param>
    public NpcInteractor(HeartbeatPlayer player, IPlayerGrid grid, IActMap act, IUnitClicks clicks, ProofTrail proof, Wolverine.IMessageBus bus, ITraveler traveler,
        GameReader reader, IGameInput input, IGameClock clock, IActivityReporter reporter, ILogger<NpcInteractor>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(act);
        ArgumentNullException.ThrowIfNull(clicks);
        ArgumentNullException.ThrowIfNull(proof);
        ArgumentNullException.ThrowIfNull(bus);
        ArgumentNullException.ThrowIfNull(traveler);
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(reporter);
        (_player, _act, _clicks, _proof, _bus, _traveler, _reader, _input, _clock, _reporter) =
            (player, act, clicks, proof, bus, traveler, reader, input, clock, reporter);
        _grid = grid;
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    private MainPlayer Player() => _player.Player();

    private void Log(string line) => InteractionLog.Line(_logger, line);

    private DateTime Now() => _clock.Time.GetUtcNow().UtcDateTime;

    /// <summary>
    /// Walks up to the NPC and talks to them: opens their dialog, clicks a quest speech away, or lets one its quest
    /// waits for (<paramref name="speech"/> of 20 seconds or more) run, and closes the dialog with Esc. False when the NPC is not in sight or the dialog did
    /// not open.
    /// </summary>
    // (The task "talking to …": the speech's step ends with the talk, as the task closes: "listening to Jerhyn" stood on the
    // panel while the character walked to Meshif and sailed, 17 December 2026.)
    public async Task<bool> TalkToAsync(MonsterId npc, int speech = 2, CancellationToken cancellationToken = default) =>
        // (A run of its own: the step shown before it comes back after it.)
        (await Steps.RunForAsync(ct => TalkToCoreAsync(npc, speech, ct), cancellationToken: cancellationToken).ConfigureAwait(false)).Value!;

    private async Task<bool> TalkToCoreAsync(MonsterId npc, int speech, CancellationToken cancellationToken)
    {
        using (Steps.Task($"talking to {npc}"))
            return await TalkToCore(npc, speech, cancellationToken).ConfigureAwait(false);
    }

    private async Task<bool> TalkToCore(MonsterId npc, int speech, CancellationToken cancellationToken)
    {
        var before = _reader.ReadQuests();
        var quests = speech >= HeardOut ? before : null;
        // (A quest speech, the click starting it, is enough: Tyrael has no menu, and Jerhyn after Duriel was clicked
        // three times through their speech, each click cutting it, and the Seven Tombs were never done.)
        if (!await OpenDialogCore(npc, speechIsEnough: speech > 2, cancellationToken).ConfigureAwait(false))
            return false;
        // Their menu up: no speech began, so there is none to let run (a quest the talk moves on moved at the click). Only a
        // speech begun is listened to. (Cain's menu stood open 6 s at every one of 19 talks after the Blackened Temple,
        // Hell, 18 December 2026; the 2 s of every plain talk likewise.)
        if (_reader.IsNpcMenuUp())
        {
            await CloseDialogAsync(cancellationToken).ConfigureAwait(false);
            return true;
        }

        await Steps.MarkAsync($"listening to {npc}", cancellationToken).ConfigureAwait(false);
        // (Until the speech's panel is gone, where it was seen; else for as long as asked, which caps it either way.)
        var seen = _reader.IsNpcSpeaking();
        // (Tyrael has no menu to click a speech away for, and what theirs does is done as it begins: their portal stands a second after the
        // click. It scrolls for longer than a minute, and walking on ends it: run4079 09:58:59, 25 December 2026.)
        if (seen && npc == MonsterId.Tyrael)
            return true;
        // (One no quest waits to have heard out is clicked away at once, below: listened to for its 4 to 6 s first, it was still running every time,
        // and what quest it moved on had moved within 4 ms of that click, 12 of 16 talks; the other four moved none after the wait
        // either. Drognan's, 6 s: run3985 09:20:17, 24 December 2026.)
        if (seen && quests is not null)
            await _clock.UntilAsync(() => Moved(quests) || !_reader.IsNpcSpeaking(), TimeSpan.FromSeconds(speech), "TalkTo", cancellationToken).ConfigureAwait(false);
        else if (!seen)
            await _clock.DelayAsync(TimeSpan.FromMilliseconds(speech * 1000), "TalkTo", cancellationToken: cancellationToken).ConfigureAwait(false);
        // (But one that has to be heard out moves its quest on, and until that it is not over.)
        if (quests is not null && !Moved(quests))
        {
            var moved = await _clock.UntilAsync(() => Moved(quests) || (seen && !_reader.IsNpcSpeaking()), LongestSpeech - TimeSpan.FromSeconds(speech), "TalkTo.HeardOut", cancellationToken).ConfigureAwait(false) && Moved(quests);
            Log($"{npc}'s speech heard on past {speech} s: {(moved ? "a quest moved on" : seen && !_reader.IsNpcSpeaking() ? "over, and no quest moved on" : $"no quest moved on in {LongestSpeech.TotalSeconds:F0} s")}.");
        }

        // (One no quest waits to have heard out is clicked away, for their menu and out of it, and the quest it is about looked at only
        // then: Ormus's over the Gidbinn ran on past its 6 s, the quest read as not done with their ring already in the bag, and the character
        // went back to the jungle for a second Gidbinn; run3962 23:07:02, 23 December 2026.)
        if (quests is null && seen && _reader.IsNpcSpeaking())
        {
            await OpenDialogCore(npc, speechIsEnough: false, cancellationToken).ConfigureAwait(false);
            await CloseDialogAsync(cancellationToken).ConfigureAwait(false);
            var closed = Now();
            var on = await _clock.UntilAsync(() => Moved(before), MovesOnWithin, "TalkTo.MovesOn", cancellationToken).ConfigureAwait(false);
            Log($"{npc}'s speech clicked away: {(on ? $"a quest moved on, seen {(Now() - closed).TotalMilliseconds:F0} ms after" : "no quest moved on")}.");
            return true;
        }

        await CloseDialogAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    // A speech given this many seconds or more is one its quest waits for; the longest any is listened to (a cap: the game
    // tells its end by the quest alone).
    private const int HeardOut = 20;
    private static readonly TimeSpan LongestSpeech = TimeSpan.FromSeconds(60);

    private bool Moved(IReadOnlyDictionary<QuestId, QuestStatus> before) =>
        _reader.ReadQuests().Any(q => before.GetValueOrDefault(q.Key) != q.Value);

    /// <summary>Walks up to the NPC and clicks them, leaving their dialog open; false when it did not open.</summary>
    public async Task<bool> OpenDialogAsync(MonsterId npc, bool speechIsEnough = false, CancellationToken cancellationToken = default) =>
        // (A run of its own: the step shown before it comes back after it.)
        (await Steps.RunForAsync(ct => OpenDialogCoreAsync(npc, speechIsEnough, ct), cancellationToken: cancellationToken).ConfigureAwait(false)).Value!;

    private async Task<bool> OpenDialogCoreAsync(MonsterId npc, bool speechIsEnough, CancellationToken cancellationToken)
    {
        // (A task of the panel's tree, "talking to Akara", its way there and its clicks the steps under it.)
        using (Steps.Task($"talking to {npc}"))
            return await OpenDialogCore(npc, speechIsEnough, cancellationToken).ConfigureAwait(false);
    }

    // (A mark before the way to the NPC's town, each walk towards or up to them, and each click; true when their dialog
    // opened, or their speech began when that is enough.)
    private async Task<bool> OpenDialogCore(MonsterId npc, bool speechIsEnough, CancellationToken cancellationToken)
    {
        bool opened = default;
        // An NPC of another act's town: there first. (After Countess runs the new game began in the Rogue Encampment,
        // and the Golden Bird's Meshif and Alkor were looked for there, between the stash and the town's middle, twenty
        // times over.)
        // (The town each town NPC stands in, not Cain or Tyrael, who stand in several: the facts' TownNpcs, which was
        // Bot.NpcTowns.)
        if (TownNpcs.NpcTown(npc) is { } npcTown && Player().Area != npcTown)
        {
            Log($"{npc} lives in {npcTown}: going there first.");
            await Steps.MarkAsync($"going to {npcTown}, where {npc} lives", cancellationToken).ConfigureAwait(false);
            await _traveler.TravelToAsync(npcTown, cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        var level = _act.Act[Player().Area];
        // A click that started the NPC's quest speech instead of the menu (a text box at the top, no menu: Akara after
        // the Forgotten Tower, Cain after Tristram): the next click, from where the character stands, opens the menu.
        var spoke = false;
        // (A click that began a speech was taken: it is none of the tries, or an NPC with two things to say has used them all up before their
        // menu. Cain, two finds to identify: "Could not open DeckardCain3's dialog", their menu there at the next click; run4148 06:17:39-41,
        // 26 December 2026.)
        var speeches = 0;
        for (var attempt = 0; attempt < Attempts; attempt++)
        {
            if (_reader.ReadMonsters().FirstOrDefault(m => m.Class == npc) is not { } who)
            {
                // Out of sight (units are in memory only near the player): walk to where the level places the NPC, else
                // towards the town's centre, where the NPCs stand.
                // Some NPCs have no preset of their own but stand at an object placed for them (Hratli's start and end
                // positions): try each in turn, the end one first.
                // (Cain's in the Rogue Encampment is CainStartPosition, without the "Deckard": looked for at the town's centre
                // instead, 30 away, run3849.)
                // (Hratli stands at the dock until a quest of the act is under way, and by the forge from the next game on: two walks through all of Kurast
                // Docks, 20 s, at every character's first visits; run4128 01:00:37, run4129 01:01:52, 26 December 2026.)
                // (Hratli goes there once spoken to, with none of the act's quests begun yet: looked for at the dock again, 13 s of walking the wrong way at four of five visits; run4437 to run4443
                // 15:46:51-16:36:50, 29 December 2026.)
                var begun = _reader.ReadIntroducedActs().Contains(Player().Area.GetAct()) || _reader.ReadQuests().Any(q => q.Value != QuestStatus.None && q.Key.Act() == Player().Area.GetAct());
                var called = TownNpcs.DeckardCains.Contains(npc) ? "Cain" : npc.ToString();
                var homes = level.Presets.Where(p => p.Kind == PresetKind.Npc && p.ClassId == (int)npc)
                    .Concat(level.Presets.Where(p => p.Kind == PresetKind.Object
                        && Enum.GetName((ObjectId)p.ClassId) is { } name && name.StartsWith(called, StringComparison.Ordinal)
                        // (Or a place holder: Jerhyn stands at JerhynPlaceHolder1 before the palace and at 2 inside it once it
                        // is open, and after Duriel they were looked for at the town's centre, 17 December 2026.)
                        // (And Larzuk's: LarzukGreeting where they meet them, LarzukStandard by their forge; with neither they were looked
                        // for at the town's centre, round and round, run3784, 14:40, 21 December 2026.)
                        && (name.Contains("Position", StringComparison.Ordinal) || name.Contains("PlaceHolder", StringComparison.Ordinal)
                            || name.EndsWith("Greeting", StringComparison.Ordinal) || name.EndsWith("Standard", StringComparison.Ordinal)))
                        // (The later place first: where the NPC moves to as the act goes on; the first while nothing of the act has begun.)
                        .OrderBy(p => (Enum.GetName((ObjectId)p.ClassId)! is var name && (name.Contains("End", StringComparison.Ordinal) || name.EndsWith('2') || name.EndsWith("Standard", StringComparison.Ordinal))) == begun ? 0 : 1))
                    .Select(p => level.ToWorld(p.Position))
                    .Append(level.ToWorld(new Point(level.Collision!.Width / 2, level.Collision.Height / 2)))
                    .ToList();
                if (_seen.TryGetValue(level, out var seenAt) && seenAt.TryGetValue(npc, out var last))
                    homes.Insert(0, last);
                var home = homes[attempt % homes.Count];
                Log($"{npc} is not in sight: walking to {home}.");
                await Steps.MarkAsync($"walking to where {npc} stands", cancellationToken).ConfigureAwait(false);
                // Until the NPC is in sight close by: one seen at the edge of the loaded units (Fara 17 away) drops out
                // again, and the next attempt walked to the town's centre and back, round and round.
                await _bus.InvokeAsync(new Navigation.WalkTo(_grid.GridHere(), home, 5, Fight: false, Until: () => _reader.ReadMonsters().FirstOrDefault(m => m.Class == npc) is { } seen && Player().Position.DistanceTo(seen.Position) <= 12, What: npc.ToString()), cancellationToken).ConfigureAwait(false);
                continue;
            }

            _seen.GetOrCreateValue(level)[npc] = who.Position;
            Log($"{npc}: attempt {attempt}, at {who.Position}, {Player().Position.DistanceTo(who.Position):F1} away, line {(_grid.GridHere().IsLineClear(Player().Position, who.Position) ? "clear" : "blocked")}.");
            // Up to the NPC on a side with nothing between (not behind a tent wall): the nearest such spot, another
            // one after a failed try.
            var grid = _grid.GridHere();
            var here = Player().Position;
            if (!spoke && (here.DistanceTo(who.Position) > Beside || !grid.IsLineClear(here, who.Position) || attempt > 0))
            {
                await Steps.MarkAsync(attempt == 0 ? $"going up to {npc}" : $"coming at {npc} from another side", cancellationToken).ConfigureAwait(false);
                var tried = attempt;
                var way = grid.FindPathTo(here, p =>
                    p.DistanceTo(who.Position) is var d && d <= ComeUp && d >= 2 && grid.IsLineClear(p, who.Position)
                    && (tried == 0 || p.DistanceTo(here) >= 3), maxLength: 250);
                var (to, within) = way is { Count: > 0 } ? (way[^1], 1) : (who.Position, 4);
                // (Or till they have come up themselves: Atma had walked to meet them, was taken for one in the way to where Atma had stood, and
                // was stepped back from and gone round for 7 s, 2 away all the while; run4633 00:02:55, 2 January 2027.)
                bool CameUp() => tried == 0 && _reader.ReadMonsters().FirstOrDefault(m => m.Id == who.Id) is { } now && now.Position != who.Position
                    && Player().Position is var at && at.DistanceTo(now.Position) <= ComeUp && grid.IsLineClear(at, now.Position);
                await _bus.InvokeAsync(new Navigation.WalkTo(grid, to, within, Fight: false, Until: CameUp, What: npc.ToString()), cancellationToken).ConfigureAwait(false);
            }

            // NPCs wander: aim at where they are now, at heights up their body, and click once the game says the NPC
            // is under the cursor (a click on the ground beside them walks instead).
            // The click once the character stands: the walk up ends with them still in their stride and its last move key on its way, and
            // a click then was not taken (run2943: 6 of some 55 first clicks after a walk-up, Lysander, Fara, Drognan, Elzix,
            // Greiz, each with them standing 2 away afterwards in their town stance, not walked up, no menu; the next click, from
            // where the character stood, opened it at once; the same at Akara, Kashya, Charsi, Drehya, Malah, Larzuk... in the runs
            // before). The character stands a frame or two after the walk; StopCap caps it.
            await Steps.MarkAsync($"clicking {npc}", cancellationToken).ConfigureAwait(false);
            var walkedUp = Player().Mode;
            await _clock.PollAsync(() => Player().IsIdle, StopCap, "OpenDialog.Stop", cancellationToken).ConfigureAwait(false);
            // (A panel open over the game takes the click: the inventory, left open by the look at the stash, kept
            // Larzuk's dialog shut through every try, run3788 15:29:47-15:29:53, 21 December 2026.)
            if (_reader.ReadMenus() is { IsAnyPanelOpen: true, NpcInteract: false, NpcShop: false })
                Panels?.ClosePanels();
            var npcNow = _reader.ReadMonsters().FirstOrDefault(m => m.Id == who.Id) ?? who;
            var before = Player();
            // (A speech already up as the character clicks is the one the click takes down: its panel still stood 80 ms later, was taken for a new
            // speech, and the click at that one shut the menu just opened: 56 times in runs 4100-4144, Anya four clicks and a failure at run4144
            // 04:24:53, 26 December 2026. It counts as a speech again only once it was seen gone, or stands past NotTakenAfter.)
            var leaving = _reader.IsNpcSpeaking();
            var wasLeaving = leaving;
            TimeSpan? goneAfter = null;
            if (await _clicks.ClickAsync(new UnitRef(UnitType.Monster, who.Id, npcNow.Position, $"Npc:{(int)npc}", null, (0, -50)), cancellationToken: cancellationToken).ConfigureAwait(false))
            {
                var clickedAt = Now();
                var deadline = clickedAt.AddSeconds(4);
                var (moved, stood, speaking) = (false, clickedAt, false);
                spoke = false;
                // (Which panel flags came on after the click, to find the speech's: it shows no menu, and the memory
                // was not known to tell it; 17 December 2026, Cain's "Excellent! You have a Horadric Staff" taken as a
                // click missed.)
                var flagsBefore = _reader.ReadPanelFlagsSet().ToHashSet();
                var flagsCame = new SortedSet<int>();
                while (Now() < deadline && !_reader.IsNpcMenuUp())
                {
                    // Their speech, by its own panel: known the frame it begins. (Taken for a click not taken before, 0.3 s standing at each,
                    // 1.2 s where the speech is what the character came for.)
                    if (_reader.IsNpcSpeaking())
                    {
                        if (!leaving || Now() - clickedAt > NotTakenAfter)
                        {
                            spoke = speaking = true;
                            break;
                        }

                        // (The time for a click not taken runs from the speech's end.)
                        stood = Now();
                        await _clock.DelayAsync(GameFrame, "OpenDialog.SpeechShut", cancellationToken: cancellationToken).ConfigureAwait(false);
                        continue;
                    }

                    if (leaving)
                    {
                        leaving = false;
                        goneAfter = Now() - clickedAt;
                    }

                    flagsCame.UnionWith(_reader.ReadPanelFlagsSet().Where(f => !flagsBefore.Contains(f)));
                    // Standing beside the NPC with no menu: the click was not taken (or began their speech); clicked again
                    // at once rather than after 4 s and a walk to another side (24 s at Cain). The game shows a click not
                    // taken at once: one on an NPC either walks them up to them or, in reach, opens the menu within a few
                    // frames. So: the character never left the spot the click found them on, standing, for NotTakenAfter. A speech
                    // begun cannot be told from that in the game's memory, so a talk that may end on the speech
                    // (speechIsEnough) still gives it SpeechAfter. (Was 1.2 s for every click: 1.2 s standing at each one not
                    // taken, run2943.) After a walk up, from where the character came to stand: the menu came at most 573 ms after such a
                    // click, the walk included, and where none came the NPC was giving their speech (Charsi's "Hi there", run3890
                    // 06:54:52, 23 December 2026), which the next click ends.
                    var me = Player();
                    if (me.Position != before.Position || !me.IsIdle)
                    {
                        moved = true;
                        if (!me.IsIdle)
                            stood = Now();
                    }
                    if (me.IsIdle && Now() - (speechIsEnough ? clickedAt : stood) > (speechIsEnough ? SpeechAfter : NotTakenAfter)
                        && me.Position.DistanceTo((_reader.ReadMonsters().FirstOrDefault(m => m.Id == who.Id) ?? who).Position) <= Beside)
                    {
                        spoke = true;
                        break;
                    }

                    await _clock.DelayAsync(GameFrame, "OpenDialog", cancellationToken: cancellationToken).ConfigureAwait(false);
                }

                // (A menu told by its panel alone is looked at a frame later once more: a speech's panel comes with the same one.)
                if (!spoke && !_reader.ReadMenus().NpcInteract && _reader.IsNpcMenuUp())
                {
                    await _clock.DelayAsync(GameFrame, "OpenDialog", cancellationToken: cancellationToken).ConfigureAwait(false);
                    spoke = speaking = _reader.IsNpcSpeaking();
                }

                // Taken for a click not taken, but the menu may only be slow: up to a speech's time more before giving up. (Run3752 00:27:43-44: three clicks on Meshif, each "no
                // dialog in 330 ms, never moved", the trail's pictures of 00:27:44 showing their menu open; the character took Act 2's
                // last quest up again for it, ten minutes. The Barbarian and the Warlock likewise, at 02:40 and 13:07.)
                // (Before the last click only: at every other one a click truly not taken waited 880 ms for nothing, Asheara
                // at run3754 00:45:36.)
                if (spoke && !speaking && !moved && !speechIsEnough && attempt == Attempts - 1
                    && await _clock.UntilAsync(_reader.IsNpcMenuUp, SpeechAfter - NotTakenAfter, "OpenDialog.Late", cancellationToken).ConfigureAwait(false))
                    Log($"{npc}: the menu came late, {(Now() - clickedAt).TotalMilliseconds:F0} ms after the click, from where the character stood.");

                if (_reader.IsNpcMenuUp())
                {
                    // (How long the game took, to check NotTakenAfter against: logged only when it was slower than that.)
                    if (Now() - clickedAt > NotTakenAfter)
                        Log($"{npc}: the dialog opened {(Now() - clickedAt).TotalMilliseconds:F0} ms after the click ({(moved ? "the character walked up" : "from where the character stood")}){Came(flagsCame)}.");
                    // (What the talk is for is shown again once the menu is up: the runner puts it back as the task ends.)
                    return true;
                }

                if (spoke && speechIsEnough)
                {
                    Log($"{npc}: the click began their speech; it is not clicked again for the menu{Came(flagsCame)}.");
                    await Steps.MarkAsync($"listening to {npc}", cancellationToken).ConfigureAwait(false);
                    return true;
                }

                if (speaking)
                {
                    Log($"{npc}: their speech began {(Now() - clickedAt).TotalMilliseconds:F0} ms after the click: clicked away for their menu.");
                    if (++speeches <= MostSpeeches)
                        attempt--;
                    continue;
                }

                // (Cain in Nightmare's camp took four tries at 2,2 away with the line clear, 24 s: why each failed.)
                Log($"{npc}: clicked, but no dialog in {(Now() - clickedAt).TotalMilliseconds:F0} ms ({(wasLeaving ? $"their speech was up at the click, gone {goneAfter?.TotalMilliseconds:F0} ms after; " : "")}{(spoke ? moved ? "the character walked up and stood: their speech, by the look of it" : "the click not taken, or their speech began: the character never moved" : "gave up")}); "
                    + $"after the walk their mode {walkedUp}, at the click {before.Mode} at {before.Position}{Came(flagsCame)}, panel flags up now: [{string.Join(", ", _reader.ReadPanelFlagsSet().Select(f => $"0x{f:X2}"))}], menus {_reader.ReadMenus()}, now {Player().Position.DistanceTo((_reader.ReadMonsters().FirstOrDefault(m => m.Id == who.Id) ?? who).Position):F1} away, their mode {Player().Mode}.");
                _proof.Proof($"{npc}-no-dialog");
            }
            else
                Log($"{npc}: the click did not land on them (at {npcNow.Position}).");
        }

        _proof.Failure($"Could not open {npc}'s dialog.");
        return opened;
    }

    // The panel flags that came on after a click, for the log.
    private static string Came(IReadOnlyCollection<int> flags) =>
        flags.Count == 0 ? "" : $"; panel flags that came on: {string.Join(", ", flags.Select(f => $"0x{f:X2}"))}";

    // One of the game's frames (25 a second): how often the game can show what a click did.
    private static readonly TimeSpan GameFrame = TimeSpan.FromSeconds(1.0 / 25);

    // A quest a speech moves on is written a few of the game's frames after the speech ends: this caps the wait for it, as many talks move none.
    private static readonly TimeSpan MovesOnWithin = 12 * GameFrame;

    // How many clicks an NPC is given before the dialog is given up.
    private const int Attempts = 4;

    // How many speeches are clicked away before each counts as a try: a cap, for one that never ends. (Two in a row were seen at most.)
    private const int MostSpeeches = 4;

    // Near enough to an NPC to talk from where the character stands: not walked up to them first, and a click that does nothing there was not taken.
    // (The second was 4 before: clicked from 4,1 away, Fara after two speeches of theirs, a click not taken was waited on for the whole 4 s; run4439 15:28:00-15:28:04,
    // 29 December 2026.)
    private const double Beside = 5;

    // How near the character walks up to them, in subtiles.
    private const double ComeUp = 4;

    // A click on an NPC not taken: the character has neither moved nor got the menu after this. In reach the menu comes a server
    // frame after the click (single player: the client's packet read the next frame, the answer the one after), out of
    // reach the character starts walking the frame after; 8 frames is twice the slowest of those with room for a busy frame.
    private static readonly TimeSpan NotTakenAfter = 8 * GameFrame;

    // A click that may have begun the NPC's quest speech: the memory shows no sign of one, so it is given this before the
    // next click (the old wait for every click, kept for these).
    private static readonly TimeSpan SpeechAfter = TimeSpan.FromSeconds(1.2);

    // Caps the wait for them to stand after the walk up: the character stands a frame or two after the walk's last step; the cap
    // only keeps a stance the reads miss from holding the click.
    private static readonly TimeSpan StopCap = 10 * GameFrame;

    // (The opener's: the NPC menu's and the new-game path's open, without the speech's leave.)
    Task<bool> INpcDialogOpener.OpenDialogAsync(MonsterId npc, CancellationToken cancellationToken) =>
        OpenDialogAsync(npc, cancellationToken: cancellationToken);

    /// <summary>Closes an NPC dialog and anything it opened (a speech, a shop) with Esc.</summary>
    public async Task CloseDialogAsync(CancellationToken cancellationToken = default)
    {
        for (var i = 0; i < 3 && (_reader.IsNpcMenuUp() || _reader.ReadMenus().NpcShop); i++)
        {
            _input.PressKey(VirtualKeys.Escape);
            // (Until both are closed; an Esc too many would open the game's own menu, so the next waits as long as it did.)
            await _clock.PollAsync(() => !_reader.IsNpcMenuUp() && !_reader.ReadMenus().NpcShop, TimeSpan.FromMilliseconds(300), "CloseDialog", cancellationToken).ConfigureAwait(false);
        }
    }
}
