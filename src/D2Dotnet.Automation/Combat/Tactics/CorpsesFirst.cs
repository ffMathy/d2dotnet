using D2Dotnet.Automation.World;

namespace D2Dotnet.Automation.Combat;

/// <summary>
/// A corpse blown up as soon as one lies by a monster, for a build with the spell (<see cref="CorpseExplosionFollowUp"/>): before the golem, the curses, cover, a step back and any shot.
/// While a whole pack runs loose, a ring of bones (<see cref="Walls"/>) and a blast take turns.
/// </summary>
// (The user, 31 December 2026: "It is not using corpse explosion nearly enough. Doing so as soon as a corpse is available deals insane damage and should always be prioritized first." It came with
// the shot at the target only, the last of some thirty tactics, and a tick any of the others took had none. Each blast is 70 to 120 % of the dead one's life (skills.txt), where a Bone Spear takes
// a quarter of a Venom Lord's.)
public sealed class CorpsesFirst : IFightTactic
{
    // Below this much life the character first gets out of what burns, and the blast comes with their next shot: the cast is half a second stood there.
    private const int Low = 40;

    private readonly CorpseExplosionFollowUp _spell;
    private readonly TimeProvider _time;

    /// <summary>Blows them up through <paramref name="spell"/>.</summary>
    /// <param name="spell">Which corpse, and the cast.</param>
    /// <param name="clock">The time of the first cast.</param>
    public CorpsesFirst(CorpseExplosionFollowUp spell, IGameClock clock)
    {
        ArgumentNullException.ThrowIfNull(spell);
        ArgumentNullException.ThrowIfNull(clock);
        (_spell, _time) = (spell, clock.Time);
    }

    /// <summary>The walls that hold a pack off while its dead are blown up (null: none).</summary>
    // (Ten blasts one after the other at the Infector of Souls' twelve, immune to fire, took them to 80 % of their life on the whole; the walls never had their turn, all twelve came
    // up, and Osmund died; run4596 14:26:01-14:26:13, 31 December 2026. A blast reaches those held as well.)
    public WallThePack? Walls { get; init; }

    /// <inheritdoc/>
    // (After the way out of bars and the steps from a lightning or a death nova, 50 to 150; before the step out of the fire, 200: Venom Lords breathe it without end, and die of the blast.)
    public int Order => 160;

    /// <inheritdoc/>
    public async ValueTask<TacticResult> TryAsync(FightContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Player.LifePercent < Low)
            return TacticResult.Pass;
        // (With no corpse to blow up the walls have their own turn: cast here all the same, they went before every shot, five rings and two Bone Spears in fifteen seconds among 18 in the Frozen River,
        // none killed; run4606 17:20:39-17:20:53, 31 December 2026.)
        if (!_spell.HasOne(context.Player))
            return TacticResult.Pass;
        if (Walls is { } walls && await walls.WhilePackIsLooseAsync(context, cancellationToken).ConfigureAwait(false) == TacticResult.Handled)
            return TacticResult.Handled;
        if (!await _spell.BeforeAttackAsync(context.Player, cancellationToken).ConfigureAwait(false))
            return TacticResult.Pass;
        var session = context.Session;
        session.FirstCast ??= (_time.GetUtcNow().UtcDateTime - session.Started).TotalMilliseconds;
        session.Attacks++;
        session.MovesWithoutAttack = 0;
        return TacticResult.Handled;
    }
}
