using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Migration;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Combat;

// Stage 34 of docs/architecture.md: the SampleBot's Bot.FightNearby (Bot.Fight.cs), moved verbatim with its comments.
// The choice of the next monster is the ITargetSelector's (SummonersFirstSelector, the same order), the reads the
// MonsterQueries', the monsters given up on the TargetBlacklist's; the fight of one monster is still the bot's
// (ILegacyCombat.Fight, stage 35's FightEngine). The bot's FightNearby forwards here.
// Stage 62: FightNearbyAsync, each fight of one monster awaited, a token passed down.

/// <summary>Clears the enemies near her: summoners first, then those in a clear line, then those she can walk to.</summary>
public sealed class AreaClearer
{
    private readonly MonsterQueries _monsters;
    private readonly TargetBlacklist _blacklist;
    private readonly ITargetSelector _selector;
    private readonly ILegacyCombat _legacy;
    private readonly IActivityReporter _reporter;

    /// <summary>Clears through the seam's fight, picking with <paramref name="selector"/>.</summary>
    /// <param name="monsters">The enemies near her and what they are.</param>
    /// <param name="blacklist">The monsters given up on.</param>
    /// <param name="selector">The next monster to fight.</param>
    /// <param name="legacy">Her read, the grid, the retreat and the fight of one monster.</param>
    /// <param name="reporter">The step on the panel.</param>
    public AreaClearer(MonsterQueries monsters, TargetBlacklist blacklist, ITargetSelector selector, ILegacyCombat legacy, IActivityReporter reporter)
    {
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(blacklist);
        ArgumentNullException.ThrowIfNull(selector);
        ArgumentNullException.ThrowIfNull(legacy);
        ArgumentNullException.ThrowIfNull(reporter);
        (_monsters, _blacklist, _selector, _legacy, _reporter) = (monsters, blacklist, selector, legacy, reporter);
    }

    private string Step
    {
        get => _reporter.Step;
        set => _reporter.Step = value;
    }

    /// <summary>
    /// Fights the enemies within <paramref name="range"/> until none is left: summoners first (shamans, nests, Blood
    /// Raven: what makes more monsters), from a little further; then those a missile can reach in a straight line, then
    /// the others the player can walk to within twice the range.
    /// </summary>
    public async Task FightNearbyAsync(int range, Func<Monster, bool>? worth = null, CancellationToken cancellationToken = default)
    {
        var skipped = new HashSet<UnitId>();
        var outer = Step;
        while (true)
        {
            Step = $"{outer} (looking for a fight)";
            if (!_legacy.Retreating && _legacy.Player() is { Level: < MonsterQueries.DeadlyBelowLevel } me
                && _monsters.Enemies(me.Position, 25).FirstOrDefault(_monsters.IsDeadly) is { } deadly)
                throw new TooDangerousException($"{deadly.Class} (lightning enchanted, mods [{string.Join(", ", deadly.Mods)}]) is {me.Position.DistanceTo(deadly.Position):F0} away; too dangerous below level {MonsterQueries.DeadlyBelowLevel}.");
            var player = _legacy.Player();
            var grid = _legacy.GridHere();
            var enemies = _monsters.Enemies(player.Position, range + MonsterQueries.SummonerReach)
                .Where(m => !skipped.Contains(m.Id) && !_blacklist.GivenUp(m.Id) && !_blacklist.Hopeless(player, m) && !_monsters.IsImmune(player, m) && (player.Position.DistanceTo(m.Position) <= range || _monsters.IsSummoner(m)))
                .Where(m => worth?.Invoke(m) != false)
                .ToList();
            var target = _selector.Next(player, grid, enemies);
            if (target is null)
            {
                Step = outer; // (else each call nests one more "(looking for a fight)")
                return;
            }

            // (A search limited to the fight distance: a full one across a big level, for a monster on the far side of
            // a wall, takes seconds each.)
            if (!grid.IsLineClear(player.Position, target.Position, RangedPositioning.MissileHalfWidth)
                && grid.FindPathTo(player.Position, p => p.DistanceTo(target.Position) <= 2, maxLength: 2 * _legacy.FightRange) is null)
            {
                skipped.Add(target.Id); // behind walls and far round (or no way at all): leave it
                continue;
            }

            await _legacy.FightAsync(target.Id, seconds: _monsters.IsSummoner(target) || target.Type is not (MonsterType.Normal or MonsterType.Minion) ? 30 : 12, cancellationToken: cancellationToken).ConfigureAwait(false);
            skipped.Add(target.Id); // one fight each per round: one that ended at once ("no way to it") is not picked again
        }
    }
}
