using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using System.Collections.Immutable;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Movement;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Quests.Act3;

// Stage 56 of docs/architecture.md: the moat trick of the SampleBot's MephistoQuest (QuestsAct3.cs) moved verbatim into
// MephistoMoatTactic, an encounter-specific IBossTactic beside the Guardian's quest: its spots and pauses, its lure in up to
// five rounds, its fight from the far side. The bot's calls became the seams' (bot.Movement.MoveTo the IMovement's, the blink
// asked of the mobilities as stage 41 and 50 had it, TopUpMana, her portal and the fight by unit ILegacyActQuests'), Bot.Log
// the quests' logger, Stuck a NavigationStuckException, Clock.Sleep and DateTime.UtcNow the services' clock (with the same
// names). CanUse is section 7's: a blink that crosses the water (Teleport and the mana for it), asked in town too. The quest
// travels and falls back to the plain fight itself; the tactic says whether he was lured (FightAtTheMoat), which the
// IBossTactic's bool could not. Departure from section 3's "registers into L3's chain", and why: the Guardian's quest holds
// it; in the BossFighter's chain it would be asked by KillBoss after the walk up to him (fought on the way, he is not
// lured), and the plain fallback's KillBoss would ask it again.

/// <summary>How the moat trick went.</summary>
public enum MoatOutcome
{
    /// <summary>He would not be lured to the water's edge: the plain fight is left.</summary>
    NotLured,

    /// <summary>He was lured and fought from the far side (dead, or still alive after ten fights).</summary>
    Fought,
}

/// <summary>
/// Mephisto in the Durance of Hate's third level by the moat trick (kolbot's Mephisto.js, its spots and pauses): she shows
/// herself at the moat's near end, goes round it to the far side, where he follows to the water's edge and stands stuck,
/// and fights him from there; his lightning took her from full life to dead in five seconds face to face.
/// </summary>
public sealed class MephistoMoatTactic : IBossTacticSteps
{
    // (The level is a fixed map: the same world spots in every game.)
    private static readonly Point Bait = new(17563, 8072);
    private static readonly Point Stand = new(17610, 8094);
    private static readonly Point ShortOfHim = new(17566, 8069);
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
    /// True when she has a blink that crosses the water (Teleport and the mana for it), wherever she stands.
    /// </summary>
    // (Stage 41 of docs/architecture.md: the moat needs a blink, asked of the movement, in town too: Teleport and the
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
        var killed = new StrongBox<bool>();
        await _services.Runner.RunAsync(Fight(context, killed), cancellationToken: cancellationToken).ConfigureAwait(false);
        return killed.Value;
    }

    /// <inheritdoc/>
    public Routine Fight(BossContext context, StrongBox<bool> killed)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(killed);
        var outcome = new StrongBox<MoatOutcome>();
        return FightAtTheMoat(context, outcome)
            .Then(Routines.Do("", _ => { killed.Value = outcome.Value == MoatOutcome.Fought && !_services.ReadMonsters().Any(context.IsBoss); return Task.CompletedTask; }));
    }

    /// <summary>
    /// In his level: lured to the moat's far side and fought from there; <see cref="MoatOutcome.NotLured"/> when he would
    /// not follow in five rounds.
    /// </summary>
    public async Task<MoatOutcome> FightAtTheMoatAsync(BossContext context, CancellationToken cancellationToken = default)
    {
        var outcome = new StrongBox<MoatOutcome>();
        await _services.Runner.RunAsync(FightAtTheMoat(context, outcome), cancellationToken: cancellationToken).ConfigureAwait(false);
        return outcome.Value;
    }

    /// <summary><see cref="FightAtTheMoatAsync"/> as a routine: the lure's rounds and the fight marked, the walks and fights nested.</summary>
    /// <param name="context">Mephisto and her.</param>
    /// <param name="outcome">Set to how it went.</param>
    public Routine FightAtTheMoat(BossContext context, StrongBox<MoatOutcome> outcome)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(outcome);
        return ct => FightAtTheMoatCore(context, outcome, ct);
    }

    private async IAsyncEnumerable<RoutineMark> FightAtTheMoatCore(BossContext context, StrongBox<MoatOutcome> outcome, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var bot = _services;
        var clock = _services.Clock;
        Monster? Mephisto() => bot.ReadMonsters().FirstOrDefault(context.IsBoss);
        // (The walk stops once he is near: fought on the way, he is not lured.)
        bool Near() => Mephisto() is { } m && bot.Player().Position.DistanceTo(m.Position) <= 40;
        bool AtTheMoat() => bot.Player().Position.DistanceTo(Stand) <= 8 && Mephisto() is { } m && Stand.DistanceTo(m.Position) <= 30;
        // Back through her own portal (it stands at the moat) with him still there: the fight at once, no new lure (the
        // walk back to the bait took her through his lightning).
        var lured = AtTheMoat();
        if (lured)
            Log("Back at the moat with Mephisto still there: fighting at once.");
        else
        {
            // Mana for the teleports first, short of his reach (with 20 she walked the round and he stayed put).
            await foreach (var mark in bot.Walk(ShortOfHim, arriveWithin: 25, until: Near, what: "the moat, short of Mephisto's reach")(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
            await _services.TopUpManaAsync(80, cancellationToken: cancellationToken).ConfigureAwait(false);
            if (!Near())
                await foreach (var mark in bot.Walk(ShortOfHim, arriveWithin: 4, until: Near, what: "the moat, short of Mephisto's reach")(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                    yield return mark;
        }

        for (var round = 0; round < 5 && !lured; round++)
        {
            if (round > 0)
                await _services.TopUpManaAsync(70, cancellationToken: cancellationToken).ConfigureAwait(false);
            yield return new RoutineMark($"luring Mephisto round the moat (round {round + 1})");
            await MoveToAsync(Bait, cancellationToken: cancellationToken).ConfigureAwait(false);
            // (Until he is in sight: 350 ms and twenty looks 250 ms apart before, the same 5.35 s as its cap.)
            if (!await clock.UntilAsync(() => Mephisto() is not null, TimeSpan.FromMilliseconds(5350), "MephistoQuest.Run", cancellationToken).ConfigureAwait(false))
                throw new NavigationStuckException("Mephisto is not in sight from the moat.");
            foreach (var (spot, pause) in Round)
            {
                await MoveToAsync(spot, cancellationToken: cancellationToken).ConfigureAwait(false);
                if (spot != Stand)
                {
                    // (Kept: the lure's pauses are his walk round the moat, timed against him live, not a wait for a sign.)
                    await clock.DelayAsync(TimeSpan.FromMilliseconds(pause), "MephistoQuest.Run", cancellationToken: cancellationToken).ConfigureAwait(false);
                    continue;
                }

                // The way out cast while he is still coming round (not after, under his lightning), then he is waited
                // for only until he is in reach.
                var until = clock.Time.GetUtcNow().AddMilliseconds(pause);
                if (await _services.OpenPortalHereAsync(cancellationToken: cancellationToken).ConfigureAwait(false))
                    Log("A town portal standing at the moat.");
                if (until - clock.Time.GetUtcNow() is var left && left > TimeSpan.Zero)
                    await clock.UntilAsync(() => Mephisto() is { } m && bot.Player().Position.DistanceTo(m.Position) <= 27, left, "MephistoQuest.Run",
                        cancellationToken).ConfigureAwait(false);
            }

            await foreach (var mark in bot.FightNearby(10)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
            await MoveToAsync(Stand, cancellationToken: cancellationToken).ConfigureAwait(false);
            lured = Mephisto() is { } him && bot.Player().Position.DistanceTo(him.Position) <= 27;
            Log(lured ? $"Mephisto lured to the moat (at {Mephisto()!.Position})." : $"Mephisto not lured (round {round + 1}).");
        }

        if (!lured)
        {
            outcome.Value = MoatOutcome.NotLured;
            yield break;
        }

        bot.Proof("Mephisto at the moat");
        yield return new RoutineMark("fighting Mephisto across the moat");
        if (await _services.OpenPortalHereAsync(cancellationToken: cancellationToken).ConfigureAwait(false))
            Log("A town portal standing for the fight with Mephisto.");
        // Her spot held while she fights: the fight casts from it, never walks closer or round the wall to him (both led into
        // his Blood Lords and the Council's hydras, and she died: 18 December 2026, 07:06:37).
        using var held = _services.Acts.Held.Hold(Stand, 8, "the moat's far side");
        for (var fight = 0; fight < 10 && Mephisto() is { } him && !(him.LifePercent == 0 && bot.Player().Position.DistanceTo(him.Position) <= 30); fight++)
        {
            if (bot.Player().Position.DistanceTo(Stand) > 3)
                await MoveToAsync(Stand, cancellationToken: cancellationToken).ConfigureAwait(false);
            await foreach (var mark in Fights.With(_services.Acts.MonsterFight, him.Id, seconds: 60)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
        }

        outcome.Value = MoatOutcome.Fought;
        yield break;
    }

    private void Log(string line) => QuestSteps.Log(_services.Logger, line);

    // A teleport there (across the water when need be), else a walk.
    // (Stage 29 of docs/architecture.md: the one IMovement.MoveTo, which is this: already within 3 nothing, a teleport
    // there, else a walk along the paths to within 2, nothing fought.)
    private Task<bool> MoveToAsync(Point spot, CancellationToken cancellationToken) => _movement.MoveToAsync(spot, cancellationToken);
}
