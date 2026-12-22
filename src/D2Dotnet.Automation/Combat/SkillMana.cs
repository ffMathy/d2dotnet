using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Movement;
using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Combat;

// Moved verbatim from the SampleBot's Bot.CanCast and Bot.ManaCostOf (Bot.Fight.cs) at stage 69 of the architecture's migration
// (step 2), with their comments. The game data, their ways of moving (the bot's Mobilities, read at each ask: they are
// built after this) and whose profile is read (the game scope's, else their class's, as Bot read it) are given to it.

/// <summary>Whether the character has the mana for a skill, and what a skill costs.</summary>
public sealed class SkillMana
{
    private readonly GameDatabase _data;
    private readonly Func<IReadOnlyList<IMobility>> _mobilities;
    private readonly Func<MainPlayer, CharacterProfile> _profileOf;

    /// <summary>The mana rules over <paramref name="data"/>'s skills.</summary>
    /// <param name="data">The skills' mana costs.</param>
    /// <param name="mobilities">Their ways of moving: the skills one of them casts keep the mana of their profile's reserve.</param>
    /// <param name="profileOf">The profile the character plays with (the game scope's, else their class's).</param>
    public SkillMana(GameDatabase data, Func<IReadOnlyList<IMobility>> mobilities, Func<MainPlayer, CharacterProfile> profileOf)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(mobilities);
        ArgumentNullException.ThrowIfNull(profileOf);
        (_data, _mobilities, _profileOf) = (data, mobilities, profileOf);
    }

    /// <summary>The mana a hop leaves for the fight: what their profile's reserved spells cost (see <see cref="CanCast"/>).</summary>
    /// <param name="player">Them.</param>
    public double MobilityReserveOf(MainPlayer player)
    {
        ArgumentNullException.ThrowIfNull(player);
        return _profileOf(player).MobilityManaReserve.Sum(s => ManaCostOf(player, s));
    }

    /// <summary>The skill's mana cost at their level of it (0 when unknown).</summary>
    /// <param name="player">Them.</param>
    /// <param name="skill">The skill.</param>
    public double ManaCostOf(MainPlayer player, SkillId skill)
    {
        ArgumentNullException.ThrowIfNull(player);
        return player.Skills.TryGetValue(skill, out var points) && _data.Skills.Find(skill) is { } info ? info.ManaCost(Math.Max(1, (int)points.Level)) : 0;
    }

    /// <summary>
    /// How many casts of the cheapest attack the character plays now (their profile's table, as played with their points) their
    /// mana pays for; null when one of those attacks costs nothing or none is played.
    /// </summary>
    /// <param name="player">Them.</param>
    public int? CastsLeft(MainPlayer player)
    {
        ArgumentNullException.ThrowIfNull(player);
        var played = _profileOf(player).AsPlayed(player).Skills.Played(s => player.Skills.TryGetValue(s, out var points) ? points.Level : 0);
        if (played.Count == 0)
            return null;
        var cheapest = played.Min(s => ManaCostOf(player, s));
        return cheapest <= 0 ? null : (int)((player.GetStat(StatId.Mana) ?? 0) / cheapest);
    }

    /// <summary>
    /// True when the player has the skill and the mana for it at its current level (mana is in whole points). A skill
    /// the player has at level 0 counts as level 1: a new Sorceress's Fire Bolt reads 0 and is cast. Teleport also
    /// leaves the mana for one Fire Ball and one Meteor (those the character has): hops spent their mana, and the character met Diablo at 2%.
    /// Not when <paramref name="fleeing"/>: the hop out of a danger (fire, lightning, a curse, a boss beside them) comes
    /// before the casts the reserve keeps the mana for (run2254: "No Teleport: not the mana for it (42)" three times
    /// beside a Council member, the character walked away from it instead, and died).
    /// (Stage 41 of the architecture's migration: the skills whose mana is kept are their profile's MobilityManaReserve, Fire Ball
    /// and Meteor for the Fire Sorceress, and they are kept for a skill one of their ways of moving casts, Teleport.)
    /// </summary>
    /// <param name="player">Them.</param>
    /// <param name="skill">The skill.</param>
    /// <param name="fleeing">Fleeing: no mana kept back.</param>
    public bool CanCast(MainPlayer player, SkillId skill, bool fleeing = false)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (skill is SkillId.AttackSkill or SkillId.None)
            return true;
        if (!player.Skills.TryGetValue(skill, out var points))
            return false;
        var mana = player.GetStat(StatId.Mana) ?? 0;
        var reserve = !fleeing && _mobilities().Any(m => m.RequiredSkills.Contains(skill))
            ? _profileOf(player).MobilityManaReserve.Sum(s => ManaCostOf(player, s))
            : 0;
        // (One that is held costs little a frame, but the game starts it only with its startmana.)
        return _data.Skills.Find(skill) is not { } info
            || mana >= Math.Max(info.ManaCost(Math.Max(1, (int)points.Level)), _data.SkillTraits.Find(skill)?.StartMana ?? 0) + reserve;
    }
}
