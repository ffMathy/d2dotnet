using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Combat;

/// <summary>
/// Lays their strongest area skill on a spot where monsters are about to come out (Baal's waves), so they come out into it:
/// Meteor or Blizzard for a sorceress, Fissure or Firestorm for a druid, Fire Blast for an assassin, whatever their
/// profile's table holds. (kolbot's Baal.js casts its sorceresses', druids' and assassins' area skills at the waves' spot
/// before each wave the same way; the Diablo II wiki: the waves come out in front of the throne.)
/// </summary>
public sealed class AreaPrecast
{
    private readonly HeartbeatPlayer _player;
    private readonly SkillTableAttack _skills;
    private readonly CrowdBlast _blast;

    /// <summary>The skill's choice and the cast at a spot.</summary>
    public AreaPrecast(HeartbeatPlayer player, SkillTableAttack skills, CrowdBlast blast)
    {
        (_player, _skills, _blast) = (player, skills, blast);
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(skills);
        ArgumentNullException.ThrowIfNull(blast);
    }

    /// <summary>How far each area skill reaches (<see cref="CastReach"/>); null: <see cref="RangedPositioning.CastRange"/>.</summary>
    public CastReach? Reach { get; init; }

    /// <summary>A trapper's traps, laid instead of an area skill (null: none).</summary>
    public TrapsAhead? Traps { get; init; }

    /// <summary>A Hammerdin's hammers, thrown where they will come until they are there (null: none).</summary>
    public HammersAhead? Hammers { get; init; }

    /// <summary>A trapper's traps laid by <paramref name="at"/>; false for any other build (<see cref="TrapsAhead.LayAsync"/>).</summary>
    /// <param name="at">Where they will come.</param>
    /// <param name="why">What for, in a player's words.</param>
    /// <param name="until">Ends it early, asked between two traps.</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    public async Task<bool> LayTrapsAsync(Point at, string why, Func<bool>? until = null, CancellationToken cancellationToken = default) =>
        Traps is not null && await Traps.LayAsync(at, why, until, cancellationToken).ConfigureAwait(false);

    /// <summary>Casts their area skill at <paramref name="at"/>; false when the character has none the character can cast now, or it did not go.</summary>
    /// <param name="at">Where they will come out.</param>
    /// <param name="why">What for, in a player's words.</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    public async Task<bool> LayAsync(Point at, string why, CancellationToken cancellationToken = default)
    {
        if (await LayTrapsAsync(at, why, cancellationToken: cancellationToken).ConfigureAwait(false))
            return true;
        var character = _player.Player();
        if (_skills.AreaSkillToLay(character) is not { } skill || character.Position.DistanceTo(at) > (Reach?.Of(skill, RangedPositioning.CastRange) ?? RangedPositioning.CastRange))
            return false;
        return await _blast.CastAsync(character, skill, at, why, cancellationToken).ConfigureAwait(false);
    }
}
