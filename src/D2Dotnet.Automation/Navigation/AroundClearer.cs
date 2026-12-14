using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.World;

namespace D2Dotnet.Automation.Navigation;

// Stage 69 (step 12) of docs/architecture.md: the SampleBot's Bot.ClearAroundAsync (Bot.Travel.cs), which the
// WarpTraveler asked through ILegacyNavigation.ClearAroundAsync before each attempt at a warp, moved verbatim with its
// comment. What changed: the retreat is the IWalkState's (was Bot.Retreating), her the HeartbeatPlayer's (Bot.Player()),
// the drink the IFieldUpkeep's (Bot.DrinkIfNeededAsync's), the enemies the MonsterQueries' (Bot.Enemies) and the fight
// the INearbyFight's (Bot.FightNearbyAsync's: the AreaClearer); the upkeep and the fight are taken late (Lazy), as the
// walk takes them: the upkeep's town trips and the fight both walk, and the walk travels.

/// <summary>Before each attempt at a warp: a potion when needed, and the monsters close by fought (nothing on a retreat).</summary>
public sealed class AroundClearer
{
    private readonly IWalkState _walk;
    private readonly HeartbeatPlayer _player;
    private readonly Lazy<IFieldUpkeep> _upkeep;
    private readonly MonsterQueries _monsters;
    private readonly Lazy<INearbyFight> _fight;

    /// <summary>The clear round her, fighting through <paramref name="fight"/>.</summary>
    /// <param name="walk">The retreat (nothing done while retreating).</param>
    /// <param name="player">Her, read afresh at a safe point.</param>
    /// <param name="upkeep">The survival check, taken late.</param>
    /// <param name="monsters">The enemies near her.</param>
    /// <param name="fight">The fight near her, taken late.</param>
    public AroundClearer(IWalkState walk, HeartbeatPlayer player, Lazy<IFieldUpkeep> upkeep, MonsterQueries monsters, Lazy<INearbyFight> fight)
    {
        ArgumentNullException.ThrowIfNull(walk);
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(upkeep);
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(fight);
        (_walk, _player, _upkeep, _monsters, _fight) = (walk, player, upkeep, monsters, fight);
    }

    /// <summary>What the monsters close by are to her (null: any is fought). With it, the way in is taken beside those that are no danger.</summary>
    public Engagement? Engagement { get; init; }

    /// <summary>A potion when needed, and the monsters within 8 fought within 10 (nothing on a retreat).</summary>
    /// <param name="cancellationToken">Ends the waits early.</param>
    // While searching the screen for a warp (seconds of cursor moves): a potion when needed (and out of the game when it
    // is too much), and the monsters close by fought.
    public async Task ClearAroundAsync(CancellationToken cancellationToken = default)
    {
        if (_walk.Retreating)
            return;
        var me = _player.Player();
        await _upkeep.Value.DrinkIfNeededAsync(me, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (Engagement is { Purpose: not FieldPurpose.Monsters } passing ? passing.At(me, me.Position, 12, ThreatStay.Working).IsDanger : _monsters.Enemies(me.Position, 8).Any())
            await _fight.Value.FightNearbyAsync(10, cancellationToken: cancellationToken).ConfigureAwait(false);
    }
}
