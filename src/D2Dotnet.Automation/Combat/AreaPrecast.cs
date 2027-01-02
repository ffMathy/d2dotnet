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

    /// <summary>A mana potion drunk before what is to come: true while one is at work (null: none is drunk).</summary>
    public Func<bool>? Potion { get; init; }

    // Whether what stays on the ground for so long is still there when they come, at the soonest in so long.
    internal static bool StaysUntil(TimeSpan stays, TimeSpan comesIn) => stays > TimeSpan.Zero && comesIn <= stays;

    /// <summary>
    /// Casts the area skill that stays where it is cast (a Blizzard's rain, a Meteor's fall, a Fissure) at <paramref name="at"/>, from when it is still there as they come, again each time the
    /// game lets it; false when the character has none, or it is too soon.
    /// </summary>
    /// <param name="at">Where they will come out.</param>
    /// <param name="why">What for, in a player's words.</param>
    /// <param name="comesIn">In how long they come at the soonest.</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    internal async Task<bool> LayLastingAsync(Point at, string why, TimeSpan comesIn, CancellationToken cancellationToken = default)
    {
        var character = _player.Player();
        // (A quarter of the mana kept for the fight.)
        return character.GetStat(StatId.Mana) >= character.GetStat(StatId.MaxMana) / 4 && _skills.LastingSkillToLay(character) is var (skill, stays) && StaysUntil(stays, comesIn)
            && Reaches(character, skill, at) && await _blast.CastAsync(character, skill, at, why, cancellationToken).ConfigureAwait(false);
    }

    private bool Reaches(MainPlayer character, SkillId skill, Point at) =>
        character.Position.DistanceTo(at) <= (Reach?.Of(skill, RangedPositioning.CastRange) ?? RangedPositioning.CastRange);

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
        if (_skills.AreaSkillToLay(character) is not { } skill || !Reaches(character, skill, at))
            return false;
        return await _blast.CastAsync(character, skill, at, why, cancellationToken).ConfigureAwait(false);
    }
}
