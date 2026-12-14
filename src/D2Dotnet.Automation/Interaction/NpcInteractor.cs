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
public sealed class NpcInteractor : INpcDialogOpener, INpcTalk
{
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
        // (A quest speech, the click starting it, is enough: Tyrael has no menu, and Jerhyn after Duriel was clicked
        // three times through his speech, each click cutting it, and the Seven Tombs were never done.)
        if (!await OpenDialogAsync(npc, speechIsEnough: speech > 2, cancellationToken).ConfigureAwait(false))
            return false;
        await _clock.DelayAsync(TimeSpan.FromMilliseconds(speech * 1000), "TalkTo", cancellationToken: cancellationToken).ConfigureAwait(false);
        await CloseDialogAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>Walks up to the NPC and clicks them, leaving their dialog open; false when it did not open.</summary>
    public async Task<bool> OpenDialogAsync(MonsterId npc, bool speechIsEnough = false, CancellationToken cancellationToken = default)
    {
        // An NPC of another act's town: there first. (After Countess runs the new game began in the Rogue Encampment,
        // and the Golden Bird's Meshif and Alkor were looked for there, between the stash and the town's middle, twenty
        // times over.)
        // (The town each town NPC stands in, not Cain or Tyrael, who stand in several: the facts' TownNpcs, which was
        // Bot.NpcTowns.)
        if (TownNpcs.NpcTown(npc) is { } npcTown && Player().Area != npcTown)
        {
            Log($"{npc} lives in {npcTown}: going there first.");
            await _traveler.TravelToAsync(npcTown, cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        var level = _act.Act[Player().Area];
        // A click that started the NPC's quest speech instead of the menu (a text box at the top, no menu: Akara after
        // the Forgotten Tower, Cain after Tristram): the next click, from where she stands, opens the menu.
        var spoke = false;
        // (What the talk is for: shown again once the menu is up.)
        var outer = _reporter.Step;
        for (var attempt = 0; attempt < 4; attempt++)
        {
            _reporter.Step = $"opening {npc}'s dialog, attempt {attempt}";
            if (_reader.ReadMonsters().FirstOrDefault(m => m.Class == npc) is not { } who)
            {
                // Out of sight (units are in memory only near the player): walk to where the level places the NPC, else
                // towards the town's centre, where the NPCs stand.
                // Some NPCs have no preset of their own but stand at an object placed for them (Hratli's start and end
                // positions): try each in turn, the end one first.
                var homes = level.Presets.Where(p => p.Kind == PresetKind.Npc && p.ClassId == (int)npc)
                    .Concat(level.Presets.Where(p => p.Kind == PresetKind.Object
                        && Enum.GetName((ObjectId)p.ClassId) is { } name && name.StartsWith(npc.ToString(), StringComparison.Ordinal)
                        && name.Contains("Position", StringComparison.Ordinal))
                        .OrderBy(p => Enum.GetName((ObjectId)p.ClassId)!.Contains("End", StringComparison.Ordinal) ? 0 : 1))
                    .Select(p => level.ToWorld(p.Position))
                    .Append(level.ToWorld(new Point(level.Collision!.Width / 2, level.Collision.Height / 2)))
                    .ToList();
                var home = homes[attempt % homes.Count];
                Log($"{npc} is not in sight: walking to {home}.");
                // Until the NPC is in sight close by: one seen at the edge of the loaded units (Fara 17 away) drops out
                // again, and the next attempt walked to the town's centre and back, round and round.
                await _walker.WalkToAsync(_grid.GridHere(), home, arriveWithin: 5, fight: false,
                    until: () => _reader.ReadMonsters().FirstOrDefault(m => m.Class == npc) is { } seen && Player().Position.DistanceTo(seen.Position) <= 12, what: npc.ToString(), cancellationToken: cancellationToken).ConfigureAwait(false);
                continue;
            }

            Log($"{npc}: attempt {attempt}, at {who.Position}, {Player().Position.DistanceTo(who.Position):F1} away, line {(_grid.GridHere().IsLineClear(Player().Position, who.Position) ? "clear" : "blocked")}.");
            // Up to the NPC on a side with nothing between (not behind a tent wall): the nearest such spot, another
            // one after a failed try.
            var grid = _grid.GridHere();
            var here = Player().Position;
            if (!spoke && (here.DistanceTo(who.Position) > 5 || !grid.IsLineClear(here, who.Position) || attempt > 0))
            {
                var tried = attempt;
                var way = grid.FindPathTo(here, p =>
                    p.DistanceTo(who.Position) is var d && d <= 4 && d >= 2 && grid.IsLineClear(p, who.Position)
                    && (tried == 0 || p.DistanceTo(here) >= 3), maxLength: 250);
                if (way is { Count: > 0 })
                    await _walker.WalkToAsync(grid, way[^1], arriveWithin: 1, fight: false, what: npc.ToString(), cancellationToken: cancellationToken).ConfigureAwait(false);
                else
                    await _walker.WalkToAsync(grid, who.Position, arriveWithin: 4, fight: false, what: npc.ToString(), cancellationToken: cancellationToken).ConfigureAwait(false);
            }

            // NPCs wander: aim at where they are now, at heights up their body, and click once the game says the NPC
            // is under the cursor (a click on the ground beside them walks instead).
            var npcNow = _reader.ReadMonsters().FirstOrDefault(m => m.Id == who.Id) ?? who;
            if (await _clicks.ClickAsync(new UnitRef(UnitType.Monster, who.Id, npcNow.Position, $"Npc:{(int)npc}", null, (0, -50)), cancellationToken: cancellationToken).ConfigureAwait(false))
            {
                var clickedAt = Now();
                var deadline = clickedAt.AddSeconds(4);
                spoke = false;
                while (Now() < deadline && !_reader.ReadMenus().NpcInteract)
                {
                    // Standing beside the NPC with no menu after a second: the click began their speech (or missed);
                    // clicked again at once rather than after 4 s and a walk to another side (24 s at Cain).
                    if (Now() - clickedAt > TimeSpan.FromSeconds(1.2) && Player() is { Mode: 1 or 5 } still
                        && still.Position.DistanceTo((_reader.ReadMonsters().FirstOrDefault(m => m.Id == who.Id) ?? who).Position) <= 4)
                    {
                        spoke = true;
                        break;
                    }

                    await _clock.DelayAsync(TimeSpan.FromMilliseconds(30), "OpenDialog", cancellationToken: cancellationToken).ConfigureAwait(false);
                }

                if (_reader.ReadMenus().NpcInteract)
                {
                    _reporter.Step = outer;
                    return true;
                }

                if (spoke && speechIsEnough)
                {
                    Log($"{npc}: the click began their speech; it is let run, not clicked through.");
                    _reporter.Step = $"listening to {npc}";
                    return true;
                }

                // (Cain in Nightmare's camp took four tries at 2,2 away with the line clear, 24 s: why each failed.)
                Log($"{npc}: clicked, but no dialog in 4 s; menus {_reader.ReadMenus()}, now {Player().Position.DistanceTo((_reader.ReadMonsters().FirstOrDefault(m => m.Id == who.Id) ?? who).Position):F1} away, her mode {Player().Mode}.");
                _proof.Proof($"{npc}-no-dialog");
            }
            else
                Log($"{npc}: the click did not land on them (at {npcNow.Position}).");
        }

        _proof.Failure($"Could not open {npc}'s dialog.");
        return false;
    }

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
