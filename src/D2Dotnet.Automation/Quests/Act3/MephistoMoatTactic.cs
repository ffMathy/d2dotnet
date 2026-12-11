using System.Collections.Immutable;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Migration;
using D2Dotnet.Automation.Movement;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Quests.Act3;

// Stage 56 of docs/architecture.md: the moat trick of the SampleBot's MephistoQuest (QuestsAct3.cs) moved verbatim into
// MephistoMoatTactic, an encounter-specific IBossTactic beside the Guardian's quest: its spots and pauses, its lure in up to
// five rounds, its fight from the far side. The bot's calls are the seams' (bot.Movement.MoveTo the IMovement's, the blink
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
public sealed class MephistoMoatTactic : IBossTactic
{
    // (The level is a fixed map: the same world spots in every game.)
    private static readonly Point Bait = new(17563, 8072);
    private static readonly Point Stand = new(17610, 8094);
    private static readonly Point ShortOfHim = new(17566, 8069);
    private static readonly ImmutableArray<(Point Spot, int Pause)> Round =
        [(new(17575, 8086), 350), (new(17584, 8091), 1200), (new(17600, 8095), 550), (Stand, 2500)];

    private readonly QuestServices _services;
    private readonly ILegacyActQuests _acts;
    private readonly IMovement _movement;
    private readonly IReadOnlyList<IMobility> _mobilities;

    /// <summary>The moat trick through <paramref name="services"/> and <paramref name="acts"/>, moving by <paramref name="movement"/> with <paramref name="mobilities"/>.</summary>
    public MephistoMoatTactic(QuestServices services, ILegacyActQuests acts, IMovement movement, IReadOnlyList<IMobility> mobilities)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(acts);
        ArgumentNullException.ThrowIfNull(movement);
        ArgumentNullException.ThrowIfNull(mobilities);
        (_services, _acts, _movement, _mobilities) = (services, acts, movement, mobilities);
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
        ArgumentNullException.ThrowIfNull(context);
        return await FightAtTheMoatAsync(context, cancellationToken).ConfigureAwait(false) == MoatOutcome.Fought && !_services.Bot.ReadMonsters().Any(context.IsBoss);
    }

    /// <summary>
    /// In his level: lured to the moat's far side and fought from there; <see cref="MoatOutcome.NotLured"/> when he would
    /// not follow in five rounds.
    /// </summary>
    public async Task<MoatOutcome> FightAtTheMoatAsync(BossContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        var bot = _services.Bot;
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
            await bot.WalkToAsync(ShortOfHim, arriveWithin: 25, until: Near, cancellationToken: cancellationToken).ConfigureAwait(false);
            await _acts.TopUpManaAsync(80, cancellationToken: cancellationToken).ConfigureAwait(false);
            if (!Near())
                await bot.WalkToAsync(ShortOfHim, arriveWithin: 4, until: Near, cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        for (var round = 0; round < 5 && !lured; round++)
        {
            if (round > 0)
                await _acts.TopUpManaAsync(70, cancellationToken: cancellationToken).ConfigureAwait(false);
            await MoveToAsync(Bait, cancellationToken: cancellationToken).ConfigureAwait(false);
            await clock.DelayAsync(TimeSpan.FromMilliseconds(350), "MephistoQuest.Run", cancellationToken: cancellationToken).ConfigureAwait(false);
            for (var wait = 0; wait < 20 && Mephisto() is null; wait++)
                await clock.DelayAsync(TimeSpan.FromMilliseconds(250), "MephistoQuest.Run", cancellationToken: cancellationToken).ConfigureAwait(false);
            if (Mephisto() is null)
                throw new NavigationStuckException("Mephisto is not in sight from the moat.");
            foreach (var (spot, pause) in Round)
            {
                await MoveToAsync(spot, cancellationToken: cancellationToken).ConfigureAwait(false);
                if (spot != Stand)
                {
                    await clock.DelayAsync(TimeSpan.FromMilliseconds(pause), "MephistoQuest.Run", cancellationToken: cancellationToken).ConfigureAwait(false);
                    continue;
                }

                // The way out cast while he is still coming round (not after, under his lightning), then he is waited
                // for only until he is in reach.
                var until = clock.Time.GetUtcNow().AddMilliseconds(pause);
                if (await _acts.OpenPortalHereAsync(cancellationToken: cancellationToken).ConfigureAwait(false))
                    Log("A town portal standing at the moat.");
                while (clock.Time.GetUtcNow() < until && !(Mephisto() is { } m && bot.Player().Position.DistanceTo(m.Position) <= 27))
                    await clock.DelayAsync(TimeSpan.FromMilliseconds(100), "MephistoQuest.Run", cancellationToken: cancellationToken).ConfigureAwait(false);
            }

            await bot.FightNearbyAsync(10, cancellationToken: cancellationToken).ConfigureAwait(false);
            await MoveToAsync(Stand, cancellationToken: cancellationToken).ConfigureAwait(false);
            lured = Mephisto() is { } him && bot.Player().Position.DistanceTo(him.Position) <= 27;
            Log(lured ? $"Mephisto lured to the moat (at {Mephisto()!.Position})." : $"Mephisto not lured (round {round + 1}).");
        }

        if (!lured)
            return MoatOutcome.NotLured;

        bot.Proof("Mephisto at the moat");
        if (await _acts.OpenPortalHereAsync(cancellationToken: cancellationToken).ConfigureAwait(false))
            Log("A town portal standing for the fight with Mephisto.");
        for (var fight = 0; fight < 10 && Mephisto() is { } him && !(him.LifePercent == 0 && bot.Player().Position.DistanceTo(him.Position) <= 30); fight++)
        {
            if (bot.Player().Position.DistanceTo(Stand) > 3)
                await MoveToAsync(Stand, cancellationToken: cancellationToken).ConfigureAwait(false);
            await _acts.FightAsync(him.Id, seconds: 60, cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        if (Mephisto() is null)
        {
            Log("Mephisto killed.");
            bot.Proof("Mephisto killed");
        }

        return MoatOutcome.Fought;
    }

    private void Log(string line) => QuestSteps.Log(_services.Logger, line);

    // A teleport there (across the water when need be), else a walk.
    // (Stage 29 of docs/architecture.md: the one IMovement.MoveTo, which is this: already within 3 nothing, a teleport
    // there, else a walk along the paths to within 2, nothing fought.)
    private Task<bool> MoveToAsync(Point spot, CancellationToken cancellationToken) => _movement.MoveToAsync(spot, cancellationToken);
}
