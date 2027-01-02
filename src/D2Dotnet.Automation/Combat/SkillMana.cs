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

    /// <summary>The level <paramref name="skill"/> works at for <paramref name="player"/>, what the gear adds included.</summary>
    internal int LevelOf(MainPlayer player, SkillId skill) => SkillLevels.Total(_data, player, skill);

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

    /// <summary>The share (percent) of all their mana from which a hop is dear (<see cref="IsDearHop"/>).</summary>
    // (Ysmira's 96 mana, a Teleport 24 of it, a Fire Ball 11: a quarter of the mana drunk in the Chaos Sanctuary went into hops, at 500
    // gold for the 150 of a Greater Mana Potion, some 80 a hop: six seconds of gold farming for one or two of running; run3995
    // 11:30:17-11:31:55, 24 December 2026.)
    public const int DearHop = 10;

    /// <summary>
    /// Whether a hop costs so much of all their mana that the fights would miss it: short ways are run then, and long ones hopped only while
    /// the orb is nearly full.
    /// </summary>
    /// <param name="player">Them.</param>
    /// <param name="hop">The skill the character hops with.</param>
    public bool IsDearHop(MainPlayer player, SkillId hop) =>
        ManaCostOf(player, hop) * 100 >= DearHop * (double)(player.GetStat(StatId.MaxMana) ?? int.MaxValue);

    /// <summary>
    /// How many casts of the cheapest attack the character plays now (their profile's table, as played with their points) their
    /// mana pays for; null when one of those attacks costs nothing or none is played.
    /// </summary>
    /// <param name="player">Them.</param>
    /// <param name="hurts">Whether a skill hurts any of those near: only such are counted, those kept for the immune among them; all
    /// the character plays when none does, or null.</param>
    // (The Grand Vizier of Chaos, whom no fire hurts: at 6 mana of 104 for 80 s, which paid for a Firestorm but hardly for the start of an
    // Arctic Blast, and so was not "out of mana"; run3874, 21:21:57, 22 December 2026.)
    public int? CastsLeft(MainPlayer player, Func<SkillId, bool>? hurts = null)
    {
        ArgumentNullException.ThrowIfNull(player);
        var table = _profileOf(player).AsPlayed(player).Skills;
        int Points(SkillId skill) => player.Skills.TryGetValue(skill, out var points) ? points.Learned : 0;
        var played = table.Played(Points);
        if (hurts is not null && played.Concat(table.InReserve(Points)).Where(hurts).ToList() is { Count: > 0 } hurting)
            played = hurting;
        if (played.Count == 0)
            return null;
        var cheapest = played.Min(s => Math.Max(ManaCostOf(player, s), _data.SkillTraits.Find(s)?.StartMana ?? 0));
        return cheapest <= 0 ? null : (int)((player.GetStat(StatId.Mana) ?? 0) / cheapest);
    }

    /// <summary>
    /// What one cast of the main attack costs: of those the character plays now, the one with the most points in it, the stronger of two with as many;
    /// 0 when the character plays none, or one that costs nothing.
    /// </summary>
    /// <param name="player">Them.</param>
    public double MainAttackCost(MainPlayer player)
    {
        ArgumentNullException.ThrowIfNull(player);
        return HasFreeAttack(player) || Played(player) is not { Count: > 0 } played ? 0
            : ManaCostOf(player, played.MaxBy(s => player.Skills.TryGetValue(s, out var points) ? points.Learned : 0));
    }

    /// <summary>True when every attack the character plays now costs no mana (a Paladin's Sacrifice): potions of it are no use to them.</summary>
    /// <param name="player">Them.</param>
    public bool AttacksForFree(MainPlayer player)
    {
        ArgumentNullException.ThrowIfNull(player);
        var played = Played(player);
        return played.Count > 0 && played.All(s => IsFree(player, s));
    }

    /// <summary>
    /// True when one of the attacks the character plays now costs no mana (a Paladin's Sacrifice beside Zeal): out of mana they
    /// fight on with it.
    /// </summary>
    /// <param name="player">Them.</param>
    public bool HasFreeAttack(MainPlayer player)
    {
        ArgumentNullException.ThrowIfNull(player);
        return Played(player).Any(s => IsFree(player, s));
    }

    private IReadOnlyList<SkillId> Played(MainPlayer player) =>
        [.. _profileOf(player).AsPlayed(player).Skills.Played(s => player.Skills.TryGetValue(s, out var points) ? points.Learned : 0)];

    private bool IsFree(MainPlayer player, SkillId skill) => Math.Max(ManaCostOf(player, skill), _data.SkillTraits.Find(skill)?.StartMana ?? 0) <= 0;

    /// <summary>How many casts of the main attack (<see cref="MainAttackCost"/>) a full pool of theirs pays for; null when it costs nothing.</summary>
    /// <param name="player">Them.</param>
    // (Of the main one, not the cheapest: Brakka's 113 mana pay for 56 Bashes and six War Crys, and by the Bashes no spare mana was carried: 147
    // blows of a wand at Blood Raven, run4145 04:40-04:43, 26 December 2026.)
    public int? CastsOfAFullPool(MainPlayer player)
    {
        ArgumentNullException.ThrowIfNull(player);
        return MainAttackCost(player) is > 0 and var cost ? (int)((player.GetStat(StatId.MaxMana) ?? 0) / cost) : null;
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
        // (An item's charge costs a charge, and no mana.)
        if (points.Charges > 0)
            return true;
        var mana = player.GetStat(StatId.Mana) ?? 0;
        var reserve = !fleeing && _mobilities().Any(m => m.RequiredSkills.Contains(skill))
            ? _profileOf(player).MobilityManaReserve.Sum(s => ManaCostOf(player, s))
            : 0;
        // (One that is held costs little a frame, but the game starts it only with its startmana.)
        return _data.Skills.Find(skill) is not { } info
            || mana >= Math.Max(info.ManaCost(Math.Max(1, (int)points.Level)), _data.SkillTraits.Find(skill)?.StartMana ?? 0) + reserve;
    }
}
