using System.Collections.Frozen;

namespace D2Dotnet.Game;

/// <summary>What kind of monster a unit is: a normal one, or one of the elite kinds.</summary>
public enum MonsterType
{
    /// <summary>A normal monster (also NPCs, mercenaries and summons).</summary>
    Normal,

    /// <summary>A champion.</summary>
    Champion,

    /// <summary>A minion of a unique or super unique.</summary>
    Minion,

    /// <summary>A unique (random boss).</summary>
    Unique,

    /// <summary>A super unique (named boss such as Bishibosh).</summary>
    SuperUnique,
}

/// <summary>A damage element a monster can be immune to.</summary>
public enum Element
{
    /// <summary>Fire (fire resistance).</summary>
    Fire,

    /// <summary>Cold (cold resistance).</summary>
    Cold,

    /// <summary>Lightning (lightning resistance).</summary>
    Lightning,

    /// <summary>Poison (poison resistance).</summary>
    Poison,

    /// <summary>Magic (magic resistance).</summary>
    Magic,
}

/// <summary>A monster unit: a monster, an NPC, a mercenary or a summon, alive or dead.</summary>
public sealed record Monster
{
    // Friendly NPCs (d2go IsGoodNPC's list, by id).
    private static readonly FrozenSet<MonsterId> FriendlyNpcs = new[]
    {
        146, 154, 147, 150, 155, 148, 244, 210, 175, 199, 198, 177, 178, 201, 202, 200, 331, 245, 264, 255,
        176, 252, 254, 253, 297, 246, 251, 367, 521, 257, 405, 265, 520, 512, 527, 515, 513, 511, 514, 266,
        408, 406,
    }.Select(id => (MonsterId)id).ToFrozenSet();

    /// <summary>The unit id.</summary>
    public UnitId Id { get; init; }

    /// <summary>The monster class (monstats.txt row).</summary>
    public MonsterId Class { get; init; }

    /// <summary>Normal or one of the elite kinds.</summary>
    public MonsterType Type { get; init; }

    /// <summary>
    /// The unique modifiers of a unique, super unique or champion (monumod.txt ids: 8 magic resistant, 9 fire
    /// enchanted, 17 lightning enchanted, 18 cold enchanted...); empty for others. Read from the monster data (+0x20);
    /// observed in Reign of the Warlock: Rakanishu [17, 6] as in superuniques.txt, a unique Foul Crow [17], a unique
    /// Skeleton Archer [26] (teleport), a unique Carver [9], normal monsters [].
    /// </summary>
    public IReadOnlyList<int> Mods { get; init; } = [];

    /// <summary>
    /// For a super unique: its superuniques.txt row (<see cref="Data.GameDatabase.SuperUniques"/>), which tells two of
    /// one level apart (Shenk and Dac Farren in the Bloody Foothills); null for others. Read from the monster data
    /// (+0x2A: classic's boss index, +0x26, moved on by 4 like the type flag and the modifiers).
    /// </summary>
    public int? SuperUniqueId { get; init; }

    /// <summary>The position, in world subtiles.</summary>
    public Point Position { get; init; }

    /// <summary>The animation mode (monmode.txt: 0 death, 1 neutral, 2 walk, 3 get hit, 4 and 5 attacks, 12 dead...).</summary>
    public uint Mode { get; init; }

    /// <summary>The states on a unique or super unique (a curse, a chill), as the game keeps them for a player; empty for the others, not read.</summary>
    public IReadOnlyList<StateId> States { get; init; } = [];

    /// <summary>True when the mouse is over the monster.</summary>
    public bool IsHovered { get; init; }

    /// <summary>
    /// The monster's stats, as the game stores them (signed 32-bit values, not rescaled), in the game's order. A stat
    /// (id and layer) the game lists twice is listed once, with its last value. The game client does not know most
    /// monsters' hit points: their life is a share of <see cref="FullLife"/> and they have no max life (see
    /// <see cref="LifePercent"/>).
    /// </summary>
    public StatList Stats { get; init; } = StatList.Empty;

    /// <summary>
    /// The life of a monster at full health when the game only gives its share (128 in 1/256 units): every living
    /// monster of a Reign of the Warlock game, mercenary included, read this before being hit.
    /// </summary>
    public const int FullLife = 128 * 256;

    /// <summary>The value of a stat from <see cref="Stats"/>; null when the monster does not have it.</summary>
    public int? GetStat(StatId id, ushort layer = 0) => Stats.GetValue(id, layer);

    /// <summary>
    /// The monster's life in percent (0 to 100). The game gives a monster's life as its share of <see cref="FullLife"/>
    /// (a mercenary too, though their max life is their real one: 32,768 of 134,400 at full health, and 19,712 to 32,256
    /// wounded); a life above <see cref="FullLife"/> is real points, over its max life (a mercenary read 68,096 once).
    /// Null when it has no life stat (a monster that has died); 0 only with no life left, 1 for a living one with less than that.
    /// </summary>
    public int? LifePercent
    {
        get
        {
            if (GetStat(StatId.Life) is not { } life)
                return null;
            var max = life > FullLife && GetStat(StatId.MaxLife) is { } m && m > 0 ? m : FullLife;
            // (A mercenary with less than 1 % of their life passed for dead, and a potion had them at 59 % ten seconds later: run4061 05:28:26, 25 December 2026.)
            return (int)Math.Clamp(life * 100L / max, life > 0 ? 1 : 0, 100);
        }
    }

    /// <summary>
    /// True when the monster's resistance to <paramref name="element"/> is 100 or more; false when it has no such
    /// resistance stat.
    /// </summary>
    public bool IsImmune(Element element) => GetStat(element switch
    {
        Element.Fire => StatId.FireResist,
        Element.Cold => StatId.ColdResist,
        Element.Lightning => StatId.LightningResist,
        Element.Poison => StatId.PoisonResist,
        Element.Magic => StatId.MagicResist,
        _ => throw new ArgumentOutOfRangeException(nameof(element), element, null),
    }) >= 100;

    /// <summary>A hireling: act 1 rogue, act 2 guard, act 3 iron wolf or act 5 barbarian.</summary>
    public bool IsMercenary => Class is MonsterId.Guard or MonsterId.Act5Hireling1Hand or MonsterId.Act5Hireling2Hand
        or MonsterId.IronWolf or MonsterId.Rogue2;

    /// <summary>
    /// A player summon: druid summons and spirits, necromancer golems and skeletons, valkyrie, shadows, and the
    /// Warlock's demons (Summon Goatman, Summon Tainted, Summon Defiler: skills.txt's <c>summon</c> column names
    /// monstats.txt's <c>wargoatman</c>, <c>warbighead</c> and its Defiler). A monster the Warlock binds (Bind Demon)
    /// keeps its own class and is not told apart here. An Assassin's traps (Wake of Fire, the sentries, Wake of Inferno)
    /// are theirs too, never targets.
    /// </summary>
    public bool IsPet => Class is MonsterId.DruHawk or MonsterId.DruSpiritWolf or MonsterId.DruFenris or MonsterId.HeartOfWolverine
        or MonsterId.OakSage or MonsterId.DruBear or MonsterId.DruPlaguePoppy or MonsterId.VineCreature
        or MonsterId.DruCycleOfLife or MonsterId.ClayGolem or MonsterId.BloodGolem or MonsterId.IronGolem
        or MonsterId.FireGolem or MonsterId.NecroSkeleton or MonsterId.NecroMage or MonsterId.Valkyrie
        or MonsterId.ShadowWarrior or MonsterId.ShadowMaster
        or MonsterId.WarlockGoatman or MonsterId.WarlockTainted or MonsterId.WarlockDefiler
        or MonsterId.WakeOfDestruction or MonsterId.ChargedBoltSentry or MonsterId.LightningSentry or MonsterId.InfernoSentry
        or MonsterId.DeathSentry;

    /// <summary>A friendly NPC: town NPCs and the like.</summary>
    public bool IsFriendlyNpc => FriendlyNpcs.Contains(Class);

    /// <summary>A champion, minion, unique or super unique.</summary>
    public bool IsElite => Type != MonsterType.Normal;

    /// <summary>A monster that raises or summons other monsters (the fallen shamans).</summary>
    public bool IsMonsterRaiser => Class is MonsterId.FallenShaman or MonsterId.CarverShaman or MonsterId.DevilkinShaman
        or MonsterId.DarkShaman or MonsterId.WarpedShaman;

    /// <summary>A monster that cannot be fought as a normal enemy (it cannot be targeted, or is part of another monster).</summary>
    public bool IsUntargetable => Class is MonsterId.BaalTaunt or MonsterId.Act5Combatant or MonsterId.Act5Combatant2 or MonsterId.BarricadeTower
        || IsSubmerged || CannotBeKilled;

    /// <summary>A monster the game never lets die (monstats.txt's empty <c>killable</c>: the siege's Catapult Spotters).</summary>
    public bool CannotBeKilled { get; init; }

    /// <summary>
    /// The river's tentacles (Water Watcher, River Stalker and Stygian Watcher limbs and heads: monstats AI Tentacle,
    /// skill Submerge) hidden under the water: in the sequence mode (14) their submerge skill plays. Observed in
    /// Nightmare's Flayer Jungle: a River Stalker Limb in mode 14 through a whole fight, ten fireballs, its life 100% all
    /// along. Surfaced, they are fought like any other.
    /// And the frog demons (Swamp Dweller, Bog Creature, Slime Prince), the only others with that skill in monstats, theirs a
    /// sequence too (seq_froghidden): a champion Slime Prince lay under the water for 25 s and 13 casts, its life 100% (2026-12-14).
    /// </summary>
    public bool IsSubmerged => Mode == MonsterModeSequence && CanSubmerge;

    /// <summary>One of those that hide under the water (monstats.txt, skill Submerge): the river's tentacles and the frog demons.</summary>
    public bool CanSubmerge => Class is MonsterId.WaterWatcherLimb or MonsterId.RiverStalkerLimb
        or MonsterId.StygianWatcherLimb or MonsterId.WaterWatcherHead or MonsterId.RiverStalkerHead or MonsterId.StygianWatcherHead
        or MonsterId.SwampDweller or MonsterId.BogCreature or MonsterId.SlimePrince;

    private const uint MonsterModeSequence = 14;

    /// <summary>
    /// A living hostile monster: not a mercenary, pet, friendly NPC, conjured wall or untargetable, and with a life stat above 0 (a monster
    /// without a life stat is not an enemy).
    /// </summary>
    public bool IsEnemy => !IsMercenary && !IsUntargetable && !IsFriendlyNpc && !IsPet && !IsConjuredWall && GetStat(StatId.Life) > 0;

    /// <summary>
    /// A piece of a Bone Prison or a Bone Wall: a monster to the game (monstats.txt: standing still, no attack), a wall in the way to
    /// whoever stands by it, broken like any monster.
    /// </summary>
    public bool IsConjuredWall => Class is MonsterId.BonePrison or MonsterId.BonePrison2 or MonsterId.BonePrison3 or MonsterId.BonePrison4 or MonsterId.BoneWall;
}
