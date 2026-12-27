using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Maps;

namespace D2Dotnet.Automation.Combat;

/// <summary>
/// One that runs out of their reach is let go and not run after: the fight with it ends, and it is left alone until it comes back
/// (<see cref="Runaways"/>). Not a boss with a name of their own: a quest may want them.
/// </summary>
public sealed class LetThemRun : IFightTactic
{
    /// <summary>How far a build that swings goes for a target, in subtiles: a run of a second or so.</summary>
    public const int MeleeReach = 10;

    // Away from them at this many subtiles a second it runs (a walking monster's 3 and up), and is not shuffling about.
    private const double Runs = 2;

    private readonly Runaways _runaways;
    private readonly MonsterMotionTracker _motion;
    private readonly ICharacterProfileProvider _profiles;

    // It has run when it is this much farther from where the character stands than it was: not one walking about far off, nor one the character hopped from.
    private const int Gone = 3;

    // Their own steps of so many subtiles and more: a hop, after which its running is looked at anew.
    private const int Hop = 6;

    // Where the target stood when the character could last hit it, in the fight under way.
    private (UnitId Id, Point At)? _reached;

    // Where the target was first seen since the character last hopped, and the character.
    private (UnitId Id, Point At, Point Character)? _seen;

    /// <summary>Which classes are bosses of their own, by the game's table, never let go either (null: the act bosses alone).</summary>
    // (Blood Raven, who the game holds as a plain unique, was given up as "ran off" at 58 and 48 % of their life, the character at 97 %, and
    // four times the character went to town and came back for the rest; run3894 07:42:49 to 07:53:12, 23 December 2026.)
    public Func<MonsterId, bool>? Boss { get; init; }

    /// <summary>Which are gone after all the same, however far they ran within the fight (null: none): see <see cref="MonsterQueries.WoundedHealer"/>.</summary>
    // (A member of Hell's High Council at 17 % walked off to 21 away and was left alone: 65 % a quarter of a minute later, healed by the others; run4232 07:46:40-07:46:55,
    // 27 December 2026.)
    public Func<Monster, bool>? Finished { get; init; }

    /// <summary>The rule.</summary>
    /// <param name="runaways">Those that ran.</param>
    /// <param name="motion">Which way each goes.</param>
    /// <param name="profiles">How far their build reaches.</param>
    public LetThemRun(Runaways runaways, MonsterMotionTracker motion, ICharacterProfileProvider profiles)
    {
        ArgumentNullException.ThrowIfNull(runaways);
        ArgumentNullException.ThrowIfNull(motion);
        ArgumentNullException.ThrowIfNull(profiles);
        (_runaways, _motion, _profiles) = (runaways, motion, profiles);
    }

    /// <inheritdoc/>
    /// <remarks>Before all that goes after a target: <see cref="LineOfSight"/>, <see cref="Approach"/> and <see cref="MoveIntoReach"/>.</remarks>
    public int Order => 1050;

    /// <inheritdoc/>
    public ValueTask<TacticResult> TryAsync(FightContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        var (player, monster) = (context.Player, context.Target);
        if (monster.Type == MonsterType.SuperUnique || DefaultSurvivalPolicy.ActBosses.Contains(monster.Class) || Boss?.Invoke(monster.Class) == true || Finished?.Invoke(monster) == true)
            return new(TacticResult.Pass);
        var reach = !_profiles.For(player).Style.FightsFromAfar ? MeleeReach : context.Reach;
        var off = player.Position.DistanceTo(monster.Position);
        if (_seen is not { } known || known.Id != monster.Id || known.Character.DistanceTo(player.Position) >= Hop || player.Position.DistanceTo(known.At) > off)
            _seen = known = (monster.Id, monster.Position, player.Position);
        var ran = off - player.Position.DistanceTo(known.At) >= Gone;
        var hidden = !context.Grid.IsLineClear(player.Position, monster.Position);
        if (off <= reach && !hidden)
        {
            _reached = (monster.Id, monster.Position);
            return new(TacticResult.Pass);
        }

        // (It ran, not the character: where it stood the character would reach it still.)
        var left = off > reach && _reached is { } last && last.Id == monster.Id && player.Position.DistanceTo(last.At) <= reach;
        var runs = _motion.VelocityOf(monster) is { } v && off > 0
            && (v.X * (monster.Position.X - player.Position.X) + v.Y * (monster.Position.Y - player.Position.Y)) / off >= Runs;
        // (Round a corner but near: it is had at the next step, unless it runs on.)
        if (!ran || (!left && !(runs && off > reach / 2.0)))
            return new(TacticResult.Pass);
        // (Out of sight within their reach it is back when it is half as near.)
        _runaways.RanOff(monster.Id, off > reach ? reach : reach / 2);
        _reached = null;
        return new(TacticResult.End($"ran off ({off:F0} away): left alone until it comes back"));
    }
}
