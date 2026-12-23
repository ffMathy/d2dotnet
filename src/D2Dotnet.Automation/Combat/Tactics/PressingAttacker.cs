using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.World;

namespace D2Dotnet.Automation.Combat;

// Stage 36 of the architecture's migration: the first rule of what stage 35 left as the SampleBot's LegacyFightTail (Bot.Fight.cs),
// moved verbatim with its comments; the attack is the IAttackStrategy's (ICombat.Attack), the time the clock's.

/// <summary>Hit at arm's length by another while the target is further: the one beside them first.</summary>
public sealed class PressingAttacker : IFightTactic
{
    private static readonly HammerPositioning Hammers = new();

    private readonly MonsterQueries _monsters;
    private readonly IAttackStrategy _attack;
    private readonly TimeProvider _time;

    /// <summary>Attacks the one pressing them with <paramref name="attack"/>.</summary>
    /// <param name="monsters">The enemies near them, and which are immune.</param>
    /// <param name="attack">The class's attack.</param>
    /// <param name="clock">The time of the first cast.</param>
    public PressingAttacker(MonsterQueries monsters, IAttackStrategy attack, IGameClock clock)
    {
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(attack);
        ArgumentNullException.ThrowIfNull(clock);
        (_monsters, _attack, _time) = (monsters, attack, clock.Time);
    }

    /// <summary>Their style: hammers that would pass by the one beside them are not cast from there, the fight turns to it (null: always cast).</summary>
    public ICharacterProfileProvider? Profiles { get; init; }

    /// <inheritdoc/>
    public int Order => 900;

    /// <inheritdoc/>
    public async ValueTask<TacticResult> TryAsync(FightContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        var session = context.Session;
        var (player, monster) = (context.Player, context.Target);
        // Hit at arm's length by another (a pack pinning them in a doorway while the character moved for a shot at a shaman
        // behind it, their mana full and their life going): the one beside them first, before any walking for the target.
        if (player.Position.DistanceTo(monster.Position) > 3
            && _monsters.Enemies(player.Position, 3).FirstOrDefault(m => m.Id != monster.Id && !_monsters.IsImmune(player, m)) is { } pressing)
        {
            // One the hammers pass by from here becomes the target, for the step onto their way (MoveIntoReach): cast where the character stood
            // for a Horadrim Ancient further off, 29 of them hit nothing in 30 s; run3960 22:55:13-22:55:43, 23 December 2026. Once each: one that
            // cannot be stepped round is cast at all the same.
            if (Profiles?.For(player).Style.Kind == CombatKind.Stationary && !Hammers.HasShot(player, pressing, context.Grid)
                && session.HandedOverTo.Add(pressing.Id))
            {
                session.Another = pressing;
                return TacticResult.End("another in range");
            }

            session.FirstCast ??= (_time.GetUtcNow().UtcDateTime - session.Started).TotalMilliseconds;
            await _attack.AttackAsync(player, pressing, cancellationToken: cancellationToken).ConfigureAwait(false);
            session.Attacks++;
            return TacticResult.Handled;
        }

        return TacticResult.Pass;
    }
}
