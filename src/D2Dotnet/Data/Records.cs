namespace D2Dotnet.Data;

/// <summary>A level: a row of levels.txt.</summary>
/// <param name="Id">The <c>Id</c> column.</param>
/// <param name="Name">The internal name (the <c>Name</c> column, such as <c>Act 1 - Town</c>).</param>
/// <param name="NameKey">The string key of the display name (the <c>LevelName</c> column; in D2R also the English name).
/// See <see cref="Localization.GetLevelName"/>.</param>
/// <param name="Act">The <c>Act</c> column.</param>
/// <param name="DrlgType">The <c>DrlgType</c> column: 1 maze, 2 preset, 3 wilderness.</param>
/// <param name="LevelType">The <c>LevelType</c> column (a lvltypes.txt <c>Id</c>).</param>
/// <param name="Waypoint">The <c>Waypoint</c> column: the waypoint index, 255 when the level has none.</param>
public sealed record LevelInfo(AreaId Id, string Name, string NameKey, ActId Act, int DrlgType, int LevelType, int Waypoint)
{
    /// <summary>
    /// The level of the area's monsters in Normal, Nightmare and Hell (the expansion's <c>MonLvl1Ex</c> to
    /// <c>MonLvl3Ex</c>, else the classic <c>MonLvl1</c> to <c>MonLvl3</c>); 0 for a town or an area without monsters.
    /// Experience falls off for monsters far below the character, so this says where a character levels well.
    /// </summary>
    public (int Normal, int Nightmare, int Hell) MonsterLevels { get; init; }

    /// <summary>
    /// The packs with a champion or a unique at their head a game puts in the area, on average, in Normal, Nightmare and
    /// Hell: the middle of <c>MonUMin</c> and <c>MonUMax</c> (with <c>(N)</c> and <c>(H)</c>); super uniques come on top.
    /// </summary>
    public (double Normal, double Nightmare, double Hell) LeaderPacks { get; init; }

    /// <summary>Whether a wall stops Teleport in the level (the <c>Teleport</c> column is 2): Duriel's Lair alone.</summary>
    public bool WallsStopTeleport { get; init; }

    /// <summary>The packs with a leader in the difficulty (see <see cref="LeaderPacks"/>).</summary>
    public double LeaderPacksIn(Difficulty difficulty) => difficulty switch
    {
        Difficulty.Nightmare => LeaderPacks.Nightmare,
        Difficulty.Hell => LeaderPacks.Hell,
        _ => LeaderPacks.Normal,
    };

    /// <summary>The most such packs a game puts in the area, in Normal, Nightmare and Hell (<c>MonUMax</c>).</summary>
    public (int Normal, int Nightmare, int Hell) MostLeaderPacks { get; init; }

    /// <summary>The most packs with a leader in the difficulty (see <see cref="MostLeaderPacks"/>).</summary>
    public int MostLeaderPacksIn(Difficulty difficulty) => difficulty switch
    {
        Difficulty.Nightmare => MostLeaderPacks.Nightmare,
        Difficulty.Hell => MostLeaderPacks.Hell,
        _ => MostLeaderPacks.Normal,
    };

    /// <summary>The level of the area's monsters in the difficulty (see <see cref="MonsterLevels"/>).</summary>
    public int MonsterLevelIn(Difficulty difficulty) => difficulty switch
    {
        Difficulty.Nightmare => MonsterLevels.Nightmare,
        Difficulty.Hell => MonsterLevels.Hell,
        _ => MonsterLevels.Normal,
    };
}

/// <summary>A monster or NPC class: a row of monstats.txt.</summary>
/// <param name="Id">The class id: the game row index (the <c>Expansion</c> divider is not counted).</param>
/// <param name="Code">The <c>Id</c> column (such as <c>skeleton1</c>), which other tables use to name the class.</param>
/// <param name="NameKey">The string key of the display name (the <c>NameStr</c> column). See <see cref="Localization.GetMonsterName"/>.</param>
public sealed record MonsterInfo(MonsterId Id, string Code, string NameKey)
{
    /// <summary>The <c>AI</c> column (such as <c>FallenShaman</c>).</summary>
    public string Ai { get; init; } = "";

    /// <summary>The <c>spawn</c> column: the monster class it brings into the world (a nest's birds, an egg's maggot), or empty.</summary>
    public string Spawn { get; init; } = "";

    /// <summary>
    /// True when the monster makes more monsters: it brings dead ones back (<c>Resurrect</c>, <c>Resurrect2</c>: the
    /// Fallen and Fetish Shamans, Greater Mummies), lets them out (<c>Nest</c>: nests, holes, sarcophagi, Blood Raven),
    /// lays eggs, or has a <see cref="Spawn"/>. A skeleton's <c>SkeletonRaise</c> (getting up) does not count.
    /// </summary>
    public bool IsSummoner { get; init; }

    /// <summary>
    /// Its AI's parameters on Normal, monstats.txt's <c>aip1</c> to <c>aip8</c> in order (0 for an empty one). What each means
    /// is the AI's: an Assassin's sentry (<c>AssassinSentry</c>) looks for a target within its fourth, 25 subtiles for a
    /// Lightning Sentry (16.6 yards, as the wikis give its search radius).
    /// </summary>
    public AiParameters AiParameters { get; init; }

    /// <summary>
    /// How many kinds come out of it, one from the other, by the <c>spawn</c> column: 0 for one that makes none, 1 for one
    /// that raises or lets out others (a shaman, a nest, a sand maggot's egg), 2 for a maker of makers (a sand maggot: its
    /// eggs, the eggs' young), 3 for a queen of those. The higher, the sooner it is to be killed.
    /// </summary>
    public int MakerRank { get; init; }

    /// <summary>
    /// False for a monster the game never lets die (an empty <c>killable</c> column: the Catapult Spotters of the siege,
    /// Baal's taunting image); every arrow at them is lost (Sereth shot a spotter 16 times, its life 100% all along,
    /// Bloody Foothills, 21 December 2026).
    /// </summary>
    public bool Killable { get; init; } = true;

    /// <summary>
    /// How many subtiles wide its body is, which a missile has to come to (monstats2.txt's <c>SizeX</c>): 2 for most, a cross of the subtile it stands on and the four beside it;
    /// 3 for the big ones (a Sand Warrior, a Venom Lord, the act bosses), the corners too; 1 for an egg of a sand maggot, that one subtile.
    /// </summary>
    public int Width { get; init; } = 2;

    /// <summary>True for a boss of its own class (the <c>boss</c> column: Blood Raven, Radament, the Summoner, the act bosses).</summary>
    public bool IsBoss { get; init; }

    /// <summary>True when the monster blows up as it dies, at what stands beside it (the <c>deathDmg</c> column: the undead Fetishes, Flayers and Stygian Dolls, the siege beasts; and the minions an Overseer whips into a frenzy, who run up to do so).</summary>
    public bool ExplodesOnDeath { get; init; }

    /// <summary>
    /// True when the monster's hits drain mana (an <c>El1Type</c>, <c>El2Type</c> or <c>El3Type</c> of <c>mana</c>):
    /// the Ghosts and the rest of the wraiths, the will-o'-wisps.
    /// </summary>
    public bool DrainsMana { get; init; }

    /// <summary>
    /// True when one of its skills lays a curse (skills.txt's <c>auratargetstate</c> a state states.txt's <c>curse</c> marks): the
    /// Oblivion Knights' Decrepify, the Succubus witches' Amplify Damage and Weaken. Killed first: what they leave of their
    /// defences is what all the others hit.
    /// </summary>
    public bool Curses { get; init; }

    /// <summary>
    /// True when one of its skills heals the monsters about it (skills.txt's <c>srvdofunc</c> 96): the Zakarum priests and the
    /// Council members. Killed first: while it lives, the others' wounds close again.
    /// </summary>
    public bool HealsOthers { get; init; }

    /// <summary>
    /// The share of a corpse's full life, in percent, that a blast of it does at the most when one of its skills blows corpses up
    /// (skills.txt's <c>srvdofunc</c> 55, its second parameter): Nihlathak's Corpse Explosion, 20. 0: it blows none up.
    /// </summary>
    public int BlowsUpCorpses { get; init; }

    /// <summary>
    /// True when the monster's hits poison (an <c>El1Type</c>, <c>El2Type</c> or <c>El3Type</c> of <c>pois</c>):
    /// Andariel, the spiders, the zombies.
    /// </summary>
    public bool Poisons { get; init; }

    /// <summary>
    /// The share of its whole life it heals a second: monstats.txt's <c>DamageRegen</c>, in 4096ths a frame, 25 frames a second (a Dark Lord's 5: 3 %;
    /// most monsters' 2: 1.2 %).
    /// </summary>
    public double HealsPerSecond { get; init; }

    /// <summary>True when one of its skills or its shots does cold damage (a Zakarum priest's Blizzard, a Bone Mage's bolt, Mephisto's): not a mere cold blow.</summary>
    public bool CastsCold { get; init; }

    /// <summary>True when its blows stun: a <c>stun</c> element of its own (a Thorned Hulk's, a yeti's, Duriel's) or a skill that stuns (a Mauler's Smite).</summary>
    public bool Stuns { get; init; }

    /// <summary>
    /// The longest poison of its hits, in frames (25 a second), in Normal, Nightmare and Hell: the <c>El1Dur</c> to <c>El3Dur</c>
    /// columns of a <c>pois</c> element, and their <c>(N)</c> and <c>(H)</c>; 0 where it poisons not.
    /// </summary>
    public PoisonFrames PoisonFrames { get; init; }

    /// <summary>The resistances in Normal (the <c>ResDm</c>, <c>ResMa</c>, <c>ResFi</c>, <c>ResLi</c>, <c>ResCo</c> and <c>ResPo</c> columns).</summary>
    public Resistances Resistances { get; init; }

    /// <summary>The resistances in Nightmare (the <c>Res*(N)</c> columns).</summary>
    public Resistances ResistancesNightmare { get; init; }

    /// <summary>The resistances in Hell (the <c>Res*(H)</c> columns).</summary>
    public Resistances ResistancesHell { get; init; }

    /// <summary>The resistances in the difficulty.</summary>
    public Resistances ResistancesIn(Difficulty difficulty) => difficulty switch
    {
        Difficulty.Nightmare => ResistancesNightmare,
        Difficulty.Hell => ResistancesHell,
        _ => Resistances,
    };
}

/// <summary>A monster's resistances, in percent (100 or more: immune).</summary>
public readonly record struct Resistances(int Physical, int Magic, int Fire, int Lightning, int Cold, int Poison)
{
    /// <summary>The resistance a resistance stat stands for (<see cref="StatId.FireResist"/>..., <see cref="StatId.DamageReduced"/> for physical); 0 for any other stat.</summary>
    public int Of(StatId stat) => stat switch
    {
        StatId.DamageReduced => Physical,
        StatId.MagicResist => Magic,
        StatId.FireResist => Fire,
        StatId.LightningResist => Lightning,
        StatId.ColdResist => Cold,
        StatId.PoisonResist => Poison,
        _ => 0,
    };
}

/// <summary>A super unique monster: a row of superuniques.txt.</summary>
/// <param name="Index">The game row index (the <c>Expansion</c> divider is not counted).</param>
/// <param name="Code">The <c>Superunique</c> column (such as <c>Bishibosh</c>), which other tables use to name it.</param>
/// <param name="NameKey">The string key of the display name (the <c>Name</c> column). See <see cref="Localization.GetSuperUniqueName"/>.</param>
/// <param name="MonsterCode">The monster class it is (the <c>Class</c> column, a <see cref="MonsterInfo.Code"/>).</param>
public sealed record SuperUniqueInfo(int Index, string Code, string NameKey, string MonsterCode)
{
    /// <summary>How many guards it brings, at the most (<c>MaxGrp</c>).</summary>
    public int Guards { get; init; }

    /// <summary>
    /// Its unique modifiers (the <c>Mod1</c> to <c>Mod3</c> columns, monumod.txt ids, 0 for none): 8 magic resistant,
    /// 9 fire enchanted, 17 lightning enchanted, 18 cold enchanted, and so on.
    /// </summary>
    public (int First, int Second, int Third) Mods { get; init; }
}

/// <summary>An object class: a row of objects.txt.</summary>
/// <param name="Id">The <c>*ID</c> column (classic <c>Id</c>); the game row index when the table has neither.</param>
/// <param name="NameKey">The string key of the display name (the <c>Name</c> column). See <see cref="Localization.GetObjectName"/>.</param>
/// <param name="SizeX">The <c>SizeX</c> column.</param>
/// <param name="SizeY">The <c>SizeY</c> column.</param>
/// <param name="HasCollision">The <c>HasCollision0</c> column is set.</param>
/// <param name="Selectable">The <c>Selectable0</c> column is set.</param>
/// <param name="OperateFn">The <c>OperateFn</c> column.</param>
public sealed record ObjectInfo(ObjectId Id, string NameKey, int SizeX, int SizeY, bool HasCollision, bool Selectable, int OperateFn)
{
    /// <summary>
    /// Where the object is clicked: its selection box (the <c>Left</c>, <c>Top</c>, <c>Width</c> and <c>Height</c>
    /// columns), in the original game's pixels from where the object stands (a door: 40 by 40 from 20 left and 80 up).
    /// </summary>
    public SelectionBox Selection { get; init; }

    /// <summary>The <c>Xoffset</c> and <c>Yoffset</c> columns: how far the object is drawn from where it stands.</summary>
    public (int X, int Y) DrawOffset { get; init; }

    /// <summary>
    /// True when it stands in the way until it is used and no longer after: <c>HasCollision0</c> and <c>Selectable0</c> set,
    /// <c>HasCollision1</c> not (a barrel, a door that slides away; a chest or a jug still stands there when open).
    /// </summary>
    public bool GivesWayWhenUsed { get; init; }

    /// <summary>
    /// True when it takes a click to open, none while it opens, and one again once it is open: <c>Selectable0</c> and
    /// <c>Selectable2</c> set, <c>Selectable1</c> not (the portal to the Arcane Sanctuary, a door, a waypoint).
    /// </summary>
    public bool UsedOnceOpen { get; init; }
}

/// <summary>A box to click, in the original game's pixels (800 by 600) from a unit's spot; empty when all zero.</summary>
public readonly record struct SelectionBox(int Left, int Top, int Width, int Height)
{
    /// <summary>True when the table gives no box.</summary>
    public bool IsEmpty => Width == 0 && Height == 0;

    /// <summary>The middle of the box, in the original game's pixels from the unit's spot (y up is negative).</summary>
    public (int X, int Y) Centre => (Left + Width / 2, Top + Height / 2);
}

/// <summary>A row of lvlwarp.txt: a kind of level warp (stairs, a cave mouth) and its selection box.</summary>
public sealed record WarpInfo(int Id, string Name, SelectionBox Selection);

/// <summary>The excel table a base item comes from.</summary>
public enum ItemKind
{
    /// <summary>weapons.txt.</summary>
    Weapon,

    /// <summary>armor.txt.</summary>
    Armor,

    /// <summary>misc.txt.</summary>
    Misc,
}

/// <summary>A base item: a row of weapons.txt, armor.txt or misc.txt.</summary>
/// <param name="Id">The item class id: the game row index across the three tables (weapons, then armor, then misc;
/// the <c>Expansion</c> dividers are not counted).</param>
/// <param name="Kind">The table the item comes from.</param>
/// <param name="Name">The <c>name</c> column (the English name).</param>
/// <param name="NameKey">The string key of the display name (the <c>namestr</c> column, empty when the table has none).
/// See <see cref="Localization.GetItemName"/>.</param>
/// <param name="Code">The <c>code</c> column.</param>
/// <param name="NormalCode">The <c>normcode</c> column; empty, like the other tier codes, when the table has no
/// <c>normcode</c> column.</param>
/// <param name="UberCode">The <c>ubercode</c> column (exceptional version).</param>
/// <param name="UltraCode">The <c>ultracode</c> column (elite version).</param>
/// <param name="Type">The <c>type</c> column (an <see cref="ItemTypeInfo.Code"/>).</param>
/// <param name="InventoryWidth">The <c>invwidth</c> column.</param>
/// <param name="InventoryHeight">The <c>invheight</c> column.</param>
/// <param name="MinDefense">The <c>minac</c> column (0 when the table has none).</param>
/// <param name="MaxDefense">The <c>maxac</c> column (0 when the table has none).</param>
public sealed record ItemInfo(
    ItemId Id,
    ItemKind Kind,
    string Name,
    string NameKey,
    string Code,
    string NormalCode,
    string UberCode,
    string UltraCode,
    string Type,
    int InventoryWidth,
    int InventoryHeight,
    int MinDefense,
    int MaxDefense)
{
    /// <summary>The <c>level</c> column: the base's own level, which half of takes off an affix's (see <see cref="AffixTables.AffixLevel"/>).</summary>
    public int Level { get; init; }

    /// <summary>The <c>magic lvl</c> column: what the base adds to its affixes' level (circlets 3 and more, orbs, staves, wands 1); 0 for most.</summary>
    public int MagicLevel { get; init; }

    /// <summary>The <c>levelreq</c> column: the character level the item needs; 0 when the table has no such column.</summary>
    public int RequiredLevel { get; init; }

    /// <summary>The <c>reqstr</c> column: the strength the item needs.</summary>
    public int RequiredStrength { get; init; }

    /// <summary>The <c>reqdex</c> column: the dexterity the item needs.</summary>
    public int RequiredDexterity { get; init; }

    /// <summary>The <c>mindam</c> column: one-handed (or kick, for boots) minimum damage.</summary>
    public int MinDamage { get; init; }

    /// <summary>The <c>maxdam</c> column: one-handed (or kick) maximum damage.</summary>
    public int MaxDamage { get; init; }

    /// <summary>The <c>2handmindam</c> column: two-handed minimum damage.</summary>
    public int TwoHandedMinDamage { get; init; }

    /// <summary>The <c>2handmaxdam</c> column: two-handed maximum damage.</summary>
    public int TwoHandedMaxDamage { get; init; }

    /// <summary>The <c>2handed</c> column is set: the weapon takes both hands.</summary>
    public bool IsTwoHanded { get; init; }

    /// <summary>The <c>quest</c> column is set: a quest item (the Staff of Kings, the Amulet of the Viper, the Horadric Cube...).</summary>
    public bool IsQuest { get; init; }

    /// <summary>The <c>gemsockets</c> column: the most sockets the item can have (fewer at low item levels; 0 for misc items).</summary>
    public int MaxSockets { get; init; }

    /// <summary>The <c>cost</c> column: the item's plain worth in gold, which its price in a shop starts from.</summary>
    public int Cost { get; init; }

    /// <summary>
    /// The <c>maxstack</c> column: the most a stack of it holds (a quiver's arrows, a javelin's throws); 0 for an item
    /// that does not stack. (Stage 47 of the architecture's migration.)
    /// </summary>
    public int MaxStack { get; init; }
}


/// <summary>A healing, mana or rejuvenation potion: what its row of misc.txt gives.</summary>
/// <param name="Item">The potion.</param>
/// <param name="Kind">Healing, mana or rejuvenation.</param>
/// <param name="Amount">The points it gives over <paramref name="Seconds"/> (<c>calc1</c>), before the class's share; 0 for a rejuvenation.</param>
/// <param name="Seconds">How long it works (<c>len</c>, 25 frames a second); 0 for a rejuvenation.</param>
/// <param name="PercentAtOnce">The share of the whole life and mana it gives at once, percent; 0 for one over time.</param>
public sealed record PotionInfo(ItemId Item, Game.PotionType Kind, int Amount, double Seconds, int PercentAtOnce);

/// <summary>A class's share of what a potion gives, percent (charstats.txt).</summary>
/// <param name="Life">The <c>HealthPotionPercent</c> column.</param>
/// <param name="Mana">The <c>ManaPotionPercent</c> column.</param>
public sealed record PotionShares(int Life, int Mana);

/// <summary>An item type: a row of itemtypes.txt.</summary>
/// <param name="Index">The game row index (the <c>Expansion</c> divider is not counted).</param>
/// <param name="Name">The <c>ItemType</c> column.</param>
/// <param name="Code">The <c>Code</c> column; empty for the few unused rows. See <see cref="ItemTypeCode"/>.</param>
/// <param name="Equiv1">The <c>Equiv1</c> column: the parent type's code, or empty.</param>
/// <param name="Equiv2">The <c>Equiv2</c> column: a second parent type's code, or empty.</param>
/// <param name="Throwable">The <c>Throwable</c> column is set.</param>
/// <param name="Beltable">The <c>Beltable</c> column is set.</param>
public sealed record ItemTypeInfo(int Index, string Name, string Code, string Equiv1, string Equiv2, bool Throwable, bool Beltable)
{
    /// <summary>The class that alone can use the type (the <c>Class</c> column: <c>ama</c>, <c>sor</c>, <c>dru</c>...), or empty.</summary>
    public string Class { get; init; } = "";

    /// <summary>
    /// The type of the ammunition a weapon of this type shoots (the <c>Shoots</c> column: <c>bowq</c> for a bow's quiver
    /// of arrows, <c>xboq</c> for a crossbow's bolts), worn in the other hand; empty for a weapon that needs none. (Stage
    /// 47 of the architecture's migration.)
    /// </summary>
    public string Shoots { get; init; } = "";

    /// <summary>
    /// The most sockets an item of the type can have by its item level: up to the first level, up to the second, above it
    /// (the <c>MaxSockets1</c> to <c>MaxSockets3</c> and <c>MaxSocketsLevelThreshold1</c> and <c>2</c> columns; a classic
    /// table's <c>MaxSock1</c>, <c>MaxSock25</c> and <c>MaxSock40</c>). The base's own <see cref="ItemInfo.MaxSockets"/> caps
    /// it too: see <see cref="SocketRules"/>.
    /// </summary>
    public SocketsByLevel MaxSockets { get; init; }
}

/// <summary>The most sockets of an item type by item level (itemtypes.txt).</summary>
/// <param name="Low">The most up to <paramref name="LowUpTo"/>.</param>
/// <param name="LowUpTo">The last item level of the first bracket (25).</param>
/// <param name="Middle">The most up to <paramref name="MiddleUpTo"/>.</param>
/// <param name="MiddleUpTo">The last item level of the second bracket (40).</param>
/// <param name="High">The most above that.</param>
public readonly record struct SocketsByLevel(int Low, int LowUpTo, int Middle, int MiddleUpTo, int High)
{
    /// <summary>The most at <paramref name="itemLevel"/>.</summary>
    public int At(int itemLevel) => itemLevel <= LowUpTo ? Low : itemLevel <= MiddleUpTo ? Middle : High;
}

/// <summary>A skill: a row of skills.txt.</summary>
/// <param name="Id">The <c>*Id</c> column (classic <c>Id</c>).</param>
/// <param name="Name">The <c>skill</c> column (the internal name).</param>
/// <param name="CharacterClass">The <c>charclass</c> column (<c>ama</c>, <c>sor</c>, ...; empty for monster and item skills).</param>
/// <param name="Description">The <c>skilldesc</c> column (a <see cref="SkillDescriptionInfo.Name"/>).</param>
/// <param name="LeftSkill">The <c>leftskill</c> column is set.</param>
/// <param name="RightSkill">The <c>rightskill</c> column is set (it can be put on the right mouse button); D2R only, false in the classic tables.</param>
public sealed record SkillInfo(SkillId Id, string Name, string CharacterClass, string Description, bool LeftSkill, bool RightSkill)
{
    /// <summary>The <c>EType</c> column: its element (<c>fire</c>, <c>ltng</c>, <c>cold</c>, <c>pois</c>, <c>mag</c>; empty for none).</summary>
    public string Element { get; init; } = "";

    /// <summary>The <c>mana</c> column: the cost at level 1, before <see cref="ManaShift"/>; 0 when the table has no such column.</summary>
    public int Mana { get; init; }

    /// <summary>The <c>lvlmana</c> column: what each level past the first adds to <see cref="Mana"/>.</summary>
    public int ManaPerLevel { get; init; }

    /// <summary>The <c>manashift</c> column: the cost is <c>(Mana + ManaPerLevel * (level - 1)) * 2^ManaShift / 256</c>.</summary>
    public int ManaShift { get; init; }

    /// <summary>The <c>minmana</c> column: the least the skill costs.</summary>
    public int MinimumMana { get; init; }

    /// <summary>The <c>reqlevel</c> column: the character level the first point needs; 0 when the table has no such column.</summary>
    public int RequiredLevel { get; init; }

    /// <summary>
    /// The skills a point needs first: the <c>reqskill1</c> to <c>reqskill3</c> columns (skill names), resolved to ids;
    /// names no row has are left out.
    /// </summary>
    public IReadOnlyList<SkillId> RequiredSkills { get; init; } = Array.Empty<SkillId>();

    /// <summary>
    /// The item types the weapon in their hand must be of to cast the skill: the <c>itypea1</c> to <c>itypea3</c> columns
    /// (<c>miss</c> for a bow's arrows, <c>jave</c> for a javelin's, <c>mele</c> for a swing); empty when any weapon, or
    /// none, will do (a spell). (Stage 47 of the architecture's migration: the Amazon's bows and javelins.)
    /// </summary>
    public IReadOnlyList<string> Weapons { get; init; } = Array.Empty<string>();

    /// <summary>The item types the weapon must not be of: the <c>etypea1</c> and <c>etypea2</c> columns; empty for none.</summary>
    public IReadOnlyList<string> ExcludedWeapons { get; init; } = Array.Empty<string>();

    /// <summary>
    /// The mana the skill costs at <paramref name="level"/> (hard points plus bonuses; 1 when below 1), in mana points:
    /// <c>(Mana + ManaPerLevel * (level - 1)) * 2^ManaShift / 256</c>, at least <see cref="MinimumMana"/>.
    /// Ring of Fire (16, 1, 7, 1) costs 8 at level 1 and 8.5 at level 2.
    /// </summary>
    public double ManaCost(int level)
    {
        var levels = Math.Max(level, 1) - 1;
        var cost = (Mana + (double)ManaPerLevel * levels) * Math.Pow(2, ManaShift) / 256;
        return Math.Max(cost, MinimumMana);
    }
}

/// <summary>How a skill is shown in the skill tree: a row of skilldesc.txt.</summary>
/// <param name="Index">The game row index.</param>
/// <param name="Name">The <c>skilldesc</c> column, which skills.txt refers to.</param>
/// <param name="Page">The <c>SkillPage</c> column (skill tree tab, 0 when not in the tree).</param>
/// <param name="Row">The <c>SkillRow</c> column.</param>
/// <param name="Column">The <c>SkillColumn</c> column.</param>
/// <param name="ListRow">The <c>ListRow</c> column.</param>
/// <param name="IconCel">The <c>IconCel</c> column.</param>
public sealed record SkillDescriptionInfo(int Index, string Name, int Page, int Row, int Column, int ListRow, int IconCel);

/// <summary>A property of an item, as the game data lists it (runes.txt, gems.txt...): a properties.txt code, its parameter and range.</summary>
/// <param name="Code">The properties.txt code (<c>res-all</c>, <c>skill</c>, <c>cast2</c>...).</param>
/// <param name="Parameter">The parameter (a skill's id or name, a skill tab...); empty for none.</param>
/// <param name="Min">The lowest value it rolls.</param>
/// <param name="Max">The highest value it rolls.</param>
public sealed record ItemProperty(string Code, string Parameter, int Min, int Max);

/// <summary>A properties.txt row: the stats a property code sets, with each one's function and value column.</summary>
/// <param name="Code">The code.</param>
/// <param name="Effects">Each stat it sets: the function (1 a plain value, 7 enhanced damage, 10 a skill tab, 17 per level, 21 a parameter from <c>val</c>, 22 a skill...), the itemstatcost.txt stat name (empty for functions with none) and the <c>val</c> column.</param>
public sealed record PropertyInfo(string Code, IReadOnlyList<(int Function, string Stat, int Value)> Effects);

/// <summary>A runeword (runes.txt).</summary>
/// <param name="Key">The row's key (<c>Runeword37</c>).</param>
/// <param name="Name">Its name (Leaf, Insight).</param>
/// <param name="Enabled">True when it can be made (the <c>complete</c> column).</param>
/// <param name="Types">The item types it goes in (itemtypes.txt codes; their sub-types too).</param>
/// <param name="ExcludedTypes">The item types it does not go in.</param>
/// <param name="Runes">Its runes, in the order they are socketed.</param>
/// <param name="Properties">Its own properties (the runes' socket bonuses come on top: <see cref="GemInfo"/>).</param>
public sealed record RunewordInfo(string Key, string Name, bool Enabled, IReadOnlyList<string> Types, IReadOnlyList<string> ExcludedTypes,
    IReadOnlyList<ItemId> Runes, IReadOnlyList<ItemProperty> Properties);

/// <summary>What a gem or rune gives in a socket (gems.txt): in a weapon, in a helm or body armour, in a shield.</summary>
public sealed record GemInfo(ItemId Item, IReadOnlyList<ItemProperty> Weapon, IReadOnlyList<ItemProperty> Helm, IReadOnlyList<ItemProperty> Shield);

/// <summary>A set item (setitems.txt) by its index, which the item's data holds.</summary>
/// <param name="Index">Its row (the item's <see cref="Game.Item.FileIndex"/>).</param>
/// <param name="Name">Its name (Sigon's Guard).</param>
/// <param name="Set">Its set's name (Sigon's Complete Steel).</param>
/// <param name="Code">Its base item's code.</param>
public sealed record SetItemInfo(int Index, string Name, string Set, string Code)
{
    /// <summary>The level it asks for (the <c>lvl req</c> column), above its base's.</summary>
    public int RequiredLevel { get; init; }

    /// <summary>Its own properties (prop1 to prop9), which it has worn alone.</summary>
    public IReadOnlyList<ItemProperty> Properties { get; init; } = [];

    /// <summary>
    /// Its bonuses with more of the set worn (aprop1 to aprop5): each with the number of the set's items worn it needs
    /// (aprop1 two, aprop2 three...).
    /// </summary>
    public IReadOnlyList<(int Worn, ItemProperty Property)> Bonuses { get; init; } = [];
}

/// <summary>A set (sets.txt): its bonuses for some of its items worn, and for all of them.</summary>
/// <param name="Name">Its name (the <c>index</c> column, which setitems.txt's <c>set</c> names).</param>
/// <param name="Partial">Its bonuses for a number of its items worn (PCode2a: two...).</param>
/// <param name="Full">Its bonuses with every item of it worn (FCode1 to FCode8).</param>
public sealed record SetInfo(string Name, IReadOnlyList<(int Worn, ItemProperty Property)> Partial, IReadOnlyList<ItemProperty> Full);

/// <summary>A unique item (uniqueitems.txt) by its index, which the item's data holds.</summary>
public sealed record UniqueItemInfo(int Index, string Name, string Code)
{
    /// <summary>The level it asks for (the <c>lvl req</c> column), above its base's.</summary>
    public int RequiredLevel { get; init; }

    /// <summary>What it gives (prop1 to prop12).</summary>
    public IReadOnlyList<ItemProperty> Properties { get; init; } = [];
}

/// <summary>The longest poison of a monster's hits and skills, in frames (25 a second), in Normal, Nightmare and Hell.</summary>
/// <param name="Normal">In Normal.</param>
/// <param name="Nightmare">In Nightmare.</param>
/// <param name="Hell">In Hell.</param>
public readonly record struct PoisonFrames(int Normal, int Nightmare, int Hell)
{
    /// <summary>On <paramref name="difficulty"/>.</summary>
    public int On(Difficulty difficulty) => difficulty switch { Difficulty.Nightmare => Nightmare, Difficulty.Hell => Hell, _ => Normal };
}

/// <summary>
/// A monster's eight AI parameters, monstats.txt's <c>aip1</c> to <c>aip8</c> (0 for an empty one): a value, so two monsters'
/// rows compare by what they hold.
/// </summary>
/// <param name="P1">aip1.</param>
/// <param name="P2">aip2.</param>
/// <param name="P3">aip3.</param>
/// <param name="P4">aip4.</param>
/// <param name="P5">aip5.</param>
/// <param name="P6">aip6.</param>
/// <param name="P7">aip7.</param>
/// <param name="P8">aip8.</param>
public readonly record struct AiParameters(int P1, int P2, int P3, int P4, int P5, int P6, int P7, int P8)
{
    /// <summary>The parameters from the eight columns in order; a missing one is 0.</summary>
    /// <param name="values">aip1 onwards.</param>
    public static AiParameters From(IReadOnlyList<int> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        int At(int i) => i < values.Count ? values[i] : 0;
        return new(At(0), At(1), At(2), At(3), At(4), At(5), At(6), At(7));
    }
}
