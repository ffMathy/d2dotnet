using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using System.Collections.Immutable;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Movement;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Quests.Act3;

// Stage 56 of the architecture's migration: the moat trick of the SampleBot's MephistoQuest (QuestsAct3.cs) moved verbatim into
// MephistoMoatTactic, an encounter-specific IBossTactic beside the Guardian's quest: its spots and pauses, its lure in up to
// five rounds, its fight from the far side. The bot's calls became the seams' (bot.Movement.MoveTo the IMovement's, the blink
// asked of the mobilities as stage 41 and 50 had it, TopUpMana, their portal and the fight by unit ILegacyActQuests'), Bot.Log
// the quests' logger, Stuck a NavigationStuckException, Clock.Sleep and DateTime.UtcNow the services' clock (with the same
// names). CanUse is section 7's: a blink that crosses the water (Teleport and the mana for it), asked in town too. The quest
// travels and falls back to the plain fight itself; the tactic says whether they were lured (FightAtTheMoat), which the
// IBossTactic's bool could not. Departure from section 3's "registers into L3's chain", and why: the Guardian's quest holds
// it; in the BossFighter's chain it would be asked by KillBoss after the walk up to them (fought on the way, they are not
// lured), and the plain fallback's KillBoss would ask it again.

/// <summary>How the moat trick went.</summary>
public enum MoatOutcome
{
    /// <summary>They would not be lured to the water's edge: the plain fight is left.</summary>
    NotLured,

    /// <summary>They were lured and fought from the far side (dead, or still alive after ten fights).</summary>
    Fought,
}

/// <summary>
/// Mephisto in the Durance of Hate's third level by the moat trick (kolbot's Mephisto.js, its spots and pauses): the character shows
/// themselves at the moat's near end, goes round it to the far side, where they follow to the water's edge and stands stuck,
/// and fights them from there; their lightning took them from full life to dead in five seconds face to face.
/// </summary>
public sealed class MephistoMoatTactic : IBossTactic
{
    private readonly StepScope _steps = new();

    // (The level is a fixed map: the same world spots in every game.)
    private static readonly Point Bait = new(17563, 8072);
    private static readonly Point Stand = new(17610, 8094);
    private static readonly Point ShortOfThem = new(17566, 8069);
    private static readonly ImmutableArray<(Point Spot, int Pause)> Round =
        [(new(17575, 8086), 350), (new(17584, 8091), 1200), (new(17600, 8095), 550), (Stand, 2500)];

    private readonly QuestServices _services;
    private readonly IMovement _movement;
    private readonly IReadOnlyList<IMobility> _mobilities;

    /// <summary>The moat trick through <paramref name="services"/>, moving by <paramref name="movement"/> with <paramref name="mobilities"/>.</summary>
    public MephistoMoatTactic(QuestServices services, IMovement movement, IReadOnlyList<IMobility> mobilities)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(movement);
        ArgumentNullException.ThrowIfNull(mobilities);
        (_services, _movement, _mobilities) = (services, movement, mobilities);
    }

    /// <inheritdoc/>
    public int Priority => 20;

    /// <summary>
    /// True when the character has a blink that crosses the water (Teleport and the mana for it), wherever the character stands.
    /// </summary>
    // (Stage 41 of the architecture's migration: the moat needs a blink, asked of the movement, in town too: Teleport and the
    // mana for it, as before; without one the plain fight, the quest's own fallback.)
    // (Stage 50: a blink that crosses the water, as the hidden walls ask: the Warlock's Blade Warp is not proven to.)
    public bool CanUse(BossContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var me = context.Player;
        return _mobilities.Any(m => m.Kind == MobilityKind.Blink && m.CanCrossHiddenWalls && m.Has(me));
    }

    /// <summary>Fights the boss until it is dead; false when it is still alive (or never seen).</summary>
    public async Task<bool> FightAsync(BossContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        return await FightAtTheMoatAsync(context, cancellationToken).ConfigureAwait(false) == MoatOutcome.Fought
               && !_services.ReadMonsters().Any(context.IsBoss);
    }

    /// <summary>
    /// In their level: lured to the moat's far side and fought from there; <see cref="MoatOutcome.NotLured"/> when they would
    /// not follow in five rounds.
    /// </summary>
    // (The lure's rounds and the fight marked, the walks and fights nested.)
    public async Task<MoatOutcome> FightAtTheMoatAsync(BossContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        MoatOutcome outcome = default;
        var bot = _services;
        var clock = _services.Clock;
        Monster? Mephisto() => bot.ReadMonsters().FirstOrDefault(context.IsBoss);
        // (The walk stops once they are near: fought on the way, they are not lured.)
        bool Near() => Mephisto() is { } m && bot.Player().Position.DistanceTo(m.Position) <= 40;
        bool AtTheMoat() => bot.Player().Position.DistanceTo(Stand) <= 8 && Mephisto() is { } m && Stand.DistanceTo(m.Position) <= 30;
        // Back through their own portal (it stands at the moat) with them still there: the fight at once, no new lure (the
        // walk back to the bait took them through their lightning).
        var lured = AtTheMoat();
        if (lured)
            Log("Back at the moat with Mephisto still there: fighting at once.");
        else
        {
            // Mana for the teleports first, short of their reach (with 20 the character walked the round and they stayed put).
            await bot.WalkAsync(ShortOfThem, arriveWithin: 25, until: Near, what: "the moat, short of Mephisto's reach", cancellationToken: cancellationToken).ConfigureAwait(false);
            await _services.TopUpManaAsync(80, cancellationToken: cancellationToken).ConfigureAwait(false);
            if (!Near())
                await bot.WalkAsync(ShortOfThem, arriveWithin: 4, until: Near, what: "the moat, short of Mephisto's reach", cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        for (var round = 0; round < 5 && !lured; round++)
        {
            if (round > 0)
                await _services.TopUpManaAsync(70, cancellationToken: cancellationToken).ConfigureAwait(false);
            await _steps.MarkAsync($"luring Mephisto round the moat (round {round + 1})", cancellationToken).ConfigureAwait(false);
            await MoveToAsync(Bait, cancellationToken: cancellationToken).ConfigureAwait(false);
            // (Until they are in sight: 350 ms and twenty looks 250 ms apart before, the same 5.35 s as its cap.)
            if (!await clock.UntilAsync(() => Mephisto() is not null, TimeSpan.FromMilliseconds(5350), "MephistoQuest.Run", cancellationToken).ConfigureAwait(false))
                throw new NavigationStuckException("Mephisto is not in sight from the moat.");
            foreach (var (spot, pause) in Round)
            {
                await MoveToAsync(spot, cancellationToken: cancellationToken).ConfigureAwait(false);
                if (spot != Stand)
                {
                    // (Kept: the lure's pauses are theirs walk round the moat, timed against them live, not a wait for a sign.)
                    await clock.DelayAsync(TimeSpan.FromMilliseconds(pause), "MephistoQuest.Run", cancellationToken: cancellationToken).ConfigureAwait(false);
                    continue;
                }

                // The way out cast while they are still coming round (not after, under their lightning), then they are waited
                // for only until they are in reach.
                var until = clock.Time.GetUtcNow().AddMilliseconds(pause);
                if (await _services.OpenPortalHereAsync(cancellationToken: cancellationToken).ConfigureAwait(false))
                    Log("A town portal standing at the moat.");
                if (until - clock.Time.GetUtcNow() is var left && left > TimeSpan.Zero)
                    await clock.UntilAsync(() => Mephisto() is { } m && bot.Player().Position.DistanceTo(m.Position) <= 27, left, "MephistoQuest.Run",
                        cancellationToken).ConfigureAwait(false);
            }

            await bot.FightNearbyAsync(10, cancellationToken: cancellationToken).ConfigureAwait(false);
            await MoveToAsync(Stand, cancellationToken: cancellationToken).ConfigureAwait(false);
            lured = Mephisto() is { } them && bot.Player().Position.DistanceTo(them.Position) <= 27;
            Log(lured ? $"Mephisto lured to the moat (at {Mephisto()!.Position})." : $"Mephisto not lured (round {round + 1}).");
        }

        if (!lured)
        {
            outcome = MoatOutcome.NotLured;
            return outcome;
        }

        bot.Proof("Mephisto at the moat");
        await _steps.MarkAsync("fighting Mephisto across the moat", cancellationToken).ConfigureAwait(false);
        if (await _services.OpenPortalHereAsync(cancellationToken: cancellationToken).ConfigureAwait(false))
            Log("A town portal standing for the fight with Mephisto.");
        // Their spot held while the character fights: the fight casts from it, never walks closer or round the wall to them (both led into
        // their Blood Lords and the Council's hydras, and the character died: 18 December 2026, 07:06:37).
        using var held = _services.Acts.Held.Hold(Stand, 8, "the moat's far side");
        for (var fight = 0; fight < 10 && Mephisto() is { } them && !(them.LifePercent == 0 && bot.Player().Position.DistanceTo(them.Position) <= 30); fight++)
        {
            if (bot.Player().Position.DistanceTo(Stand) > 3)
                await MoveToAsync(Stand, cancellationToken: cancellationToken).ConfigureAwait(false);
            await _services.Bus.InvokeAsync(new Combat.FightMonster(them.Id, Seconds: 60), cancellationToken).ConfigureAwait(false);
        }

        outcome = MoatOutcome.Fought;
        return outcome;
    }

    private void Log(string line) => QuestSteps.Log(_services.Logger, line);

    // A teleport there (across the water when need be), else a walk.
    // (Stage 29 of the architecture's migration: the one IMovement.MoveTo, which is this: already within 3 nothing, a teleport
    // there, else a walk along the paths to within 2, nothing fought.)
    private Task<bool> MoveToAsync(Point spot, CancellationToken cancellationToken) => _movement.MoveToAsync(spot, cancellationToken);
}
