using System.Collections.Concurrent;
using System.Collections.Frozen;
using System.Collections.Immutable;
using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Items;

// Stage 39 of the architecture's migration: the SampleBot's ItemRules (ItemRules.cs), what an item is worth to them and to the
// mercenary, moved verbatim with its comments: SlotOf, CanWear, IsForClass, NeedsOf, Score, Gain, ValueOf, SetBonus,
// GainOf, SetGroup, IsWorthPickingUp, the mercenary's slot, wear, score and upgrade, IsUpgrade and Replaces. What else
// ItemRules held went to its own place: the Strength a clear upgrade asks for (StrengthWanted, set inside IsUpgrade) is
// GearStrengthGoal's; the keep rules (IsSupply, TomeOf, IsLooseScroll, IsKept, IsTreasure, IsRune, IsBroken) KeepPolicy's;
// the sale (IsToSell, IsCharm, IsGoodCharm, SellingBelowGold) SellPolicy's. The build whose skills weigh the gear was the
// SampleBot's CharacterBuild.ByClass: it is passed in (buildSkills), or the profile's Build since stage 40; the attack
// skills are SkillTableAttack.AttackSkillsOf, as before (ClassCombat forwarded there). Runeword bases are told by
// IsRunewordBase, set by the bot to the RunewordPlanner, as before. Stage 40: given an ICharacterProfileProvider, the
// build's skills are the profile's plan (Profiles.FireSorceress.Plan, the same steps as CharacterBuild's) and the attack
// skills its table. Stage 42: the class checks of NeedsOf read their class's profile (UsesMana for the caster, its
// LifePerVitality and ManaPerEnergy), and their spell element is their build's main attacks' (SkillTraits), with the skill
// pages they are on for a "+1 to the element's skills".

/// <summary>
/// What the bot thinks of items: which slot an item is for, whether the character can wear it, how good it is for the
/// class, and what to pick up and keep.
/// </summary>
public sealed partial class GearEvaluator : IItemEvaluator
{
    /// <summary>The gold (carried and stashed) from which gold on the ground is left lying, unless it lies at their feet (<see cref="GoldAtHand"/>).</summary>
    public const int GoldEnough = 100_000;

    /// <summary>Gold this near is always taken, as long as their purse holds it: no detour (a chest's, opened for what it holds).</summary>
    public const int GoldAtHand = 10;

    // itemtypes.txt codes, the most specific first where one is a kind of another. (Any shield, "shld": "shie" is the plain
    // ones only, and a Paladin's Targe and a Necromancer's Preserved Head were for no place of the body.)
    private static readonly ImmutableArray<(string Type, GearSlot Slot)> SlotTypes =
    [
        ("helm", GearSlot.Head), ("circ", GearSlot.Head), ("tors", GearSlot.Torso), ("shld", GearSlot.Shield), ("grim", GearSlot.Shield), ("glov", GearSlot.Gloves),
        ("boot", GearSlot.Feet), ("belt", GearSlot.Belt), ("amul", GearSlot.Neck), ("ring", GearSlot.Ring), ("weap", GearSlot.Weapon),
    ];

    // itemtypes.txt class codes.
    private static readonly FrozenDictionary<CharacterClass, string> ClassCodes = new Dictionary<CharacterClass, string>()
    {
        [CharacterClass.Amazon] = "ama", [CharacterClass.Sorceress] = "sor", [CharacterClass.Necromancer] = "nec",
        [CharacterClass.Paladin] = "pal", [CharacterClass.Barbarian] = "bar", [CharacterClass.Druid] = "dru",
        [CharacterClass.Assassin] = "ass", [CharacterClass.Warlock] = "war",
    }.ToFrozenDictionary();

    // The weapons each hireling uses (itemtypes.txt codes): the Act 1 rogue bows, the Act 2 guard polearms and spears,
    // the Act 3 iron wolf swords (and a shield), the Act 5 barbarian swords. All wear helms and body armour.
    private static readonly FrozenDictionary<MonsterId, string[]> MercenaryWeapons = new Dictionary<MonsterId, string[]>()
    {
        [MonsterId.Rogue2] = ["bow"],
        [MonsterId.Guard] = ["pole", "spea"],
        [MonsterId.IronWolf] = ["swor"],
        [MonsterId.Act5Hireling1Hand] = ["swor"],
        [MonsterId.Act5Hireling2Hand] = ["swor"],
    }.ToFrozenDictionary();

    private readonly GameDatabase _data;
    private readonly Func<CharacterClass, IReadOnlyList<(SkillId Skill, int Level)>?> _buildSkills;
    private readonly Func<CharacterClass, IReadOnlyList<SkillId>> _attackSkills;
    private readonly ICharacterProfileProvider _profiles;
    private readonly Dictionary<(CharacterClass, Difficulty), GearNeeds> _needs = [];

    /// <summary>The gear rules over the game's tables.</summary>
    /// <param name="data">The item types, set items, skills.</param>
    /// <param name="buildSkills">The (skill, level) steps of the class's build, or null for a class with none.</param>
    /// <param name="strength">The Strength their gear asks for (a new one when null).</param>
    /// <param name="attackSkills">The attack skills of the class, strongest first (the built-in profiles' when null).</param>
    /// <param name="profiles">The profile of each class: the caster flag, life and mana a point (the built-in ones when null).</param>
    public GearEvaluator(GameDatabase data, Func<CharacterClass, IReadOnlyList<(SkillId Skill, int Level)>?> buildSkills,
        GearStrengthGoal? strength = null, Func<CharacterClass, IReadOnlyList<SkillId>>? attackSkills = null,
        ICharacterProfileProvider? profiles = null)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(buildSkills);
        (_data, _buildSkills) = (data, buildSkills);
        Strength = strength ?? new GearStrengthGoal();
        _attackSkills = attackSkills ?? SkillTableAttack.AttackSkillsOf;
        _profiles = profiles ?? CharacterProfileProvider.Default;
    }

    /// <summary>The gear rules over the game's tables, the build and attack skills of each class from its profile.</summary>
    /// <param name="data">The item types, set items, skills.</param>
    /// <param name="profiles">The profile of each class: its plan's skill steps and its attack table.</param>
    /// <param name="strength">The Strength their gear asks for (a new one when null).</param>
    public static GearEvaluator FromProfiles(GameDatabase data, ICharacterProfileProvider profiles, GearStrengthGoal? strength = null)
    {
        ArgumentNullException.ThrowIfNull(profiles);
        // (Stage 44 of the architecture's migration: a build that changes on the way is weighed by where it goes: the plan after its
        // respec and the attacks of its last phase, the Hammerdin's hammers; the Fire Sorceress has neither, as before.)
        // (A reset of a later difficulty is not weighed for before that difficulty: BuildPlan.ForGear.)
        GearEvaluator? gear = null;
        return gear = new GearEvaluator(data, c => profiles.For(c).Plan is { } plan ? [.. plan.ForGear(gear?.Stage ?? Difficulty.Normal).Skills.Select(s => (s.Skill, s.Level))] : null,
            strength, c => profiles.For(c).AttacksForGear(gear?.Stage ?? Difficulty.Normal), profiles);
    }

    /// <summary>The Strength their gear asks for: what a clear upgrade kept out by Strength alone asked.</summary>
    public GearStrengthGoal Strength { get; }

    /// <summary>The Strength a clear upgrade kept out by Strength alone asked for (the most so far, this run).</summary>
    public int StrengthWanted => Strength.StrengthWanted;

    /// <summary>The slot an item is worn in; <see cref="GearSlot.None"/> for potions, scrolls, gems, charms...</summary>
    public GearSlot SlotOf(Item item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return item.TypeCode is { } type ? _slots.GetOrAdd(type, SlotOf) : GearSlot.None;
    }

    private readonly ConcurrentDictionary<string, GearSlot> _slots = new(StringComparer.Ordinal);

    private GearSlot SlotOf(string type)
    {
        foreach (var (code, slot) in SlotTypes)
        {
            if (_data.IsItemType(type, code))
                return slot;
        }

        return GearSlot.None;
    }

    /// <summary>
    /// True when the character meets the item's level (its base's, its own for a unique or set one, and what its magic adds),
    /// strength and dexterity, by their own points alone: whatever else the character wears. With what the gear beside it gives:
    /// <see cref="IsUpgrade"/>, <see cref="OutfitPlanner"/>.
    /// </summary>
    public bool CanWear(MainPlayer player, Item item)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(item);
        return item.Info is { } info
               && IsForClass(item, player.Class)
               && player.Level >= RequiredLevel(item, info, player.Class)
               && (player.BaseStats.GetValue(StatId.Strength) ?? 0) >= RequiredStrength(item)
               && (player.BaseStats.GetValue(StatId.Dexterity) ?? 0) >= RequiredDexterity(item);
    }

    // (A unique asks for far more than its base: one picked up above their level passed for wearable, and was clicked on and put
    // back at every visit.)
    // (Of a character of the class, null of the mercenary: a wand "of Lower Resistance" asks 30 of a Necromancer and 36 of anyone else. A
    // Sorceress of level 34 bought one for 49,198 gold and could not wear it, run4017 18:48:52, 24 December 2026.)
    internal int? RequiredLevel(Item item, CharacterClass? of) => item.Info is { } info ? RequiredLevel(item, info, of) : null;

    private int RequiredLevel(Item item, ItemInfo info, CharacterClass? of) => Math.Max(info.RequiredLevel, item.Quality switch
    {
        ItemQuality.Unique when item.IsIdentified => _data.UniqueItems.Find(item.FileIndex)?.RequiredLevel ?? 0,
        ItemQuality.Set when item.IsIdentified => _data.SetItems.Find(item.FileIndex)?.RequiredLevel ?? 0,
        // (A magic, rare or crafted one by its affixes, as far as they are known: what is not is refused by the game, see RefusedGear.)
        ItemQuality.Magic or ItemQuality.Rare or ItemQuality.Crafted when item.IsIdentified => AffixesAsk(item, of),
        // (A runeword by its runes, the highest of them: a Stealth armour was put on a Barbarian of level 2 and refused, the
        // runes' level 17 not counted, run3651 18:42:33, 19 December 2026.)
        _ when item.IsRuneword => RunewordAsk(item),
        _ => 0,
    }) + (item.GetStat(StatId.LevelRequire) ?? 0);

    /// <summary>True when the class may use the item: it has no class of its own (a Wolf Head is for druids only).</summary>
    public bool IsForClass(Item item, CharacterClass characterClass)
    {
        ArgumentNullException.ThrowIfNull(item);
        return item.TypeCode is not { } type || _data.ClassOf(type) is var only && (only.Length == 0 || ClassCodes.GetValueOrDefault(characterClass) == only);
    }

    /// <summary>
    /// True for a base a runeword of the runes owned would make into a clear upgrade (set by the bot: see
    /// <see cref="RunewordPlanner"/>): picked up and kept, never sold.
    /// </summary>
    public Func<Item, bool>? IsRunewordBase { get; set; }

    /// <summary>True for the plain item Charsi's imbue waits for (see <see cref="ImbueBases"/>): picked up.</summary>
    public Func<Item, bool>? IsImbueBase { get; set; }

    /// <summary>A normal or superior item, no runeword, that is a base for a runeword worth making (kept, never sold).</summary>
    public bool IsBase(Item item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return item.Quality is ItemQuality.Normal or ItemQuality.Superior && !item.IsRuneword && IsRunewordBase?.Invoke(item) == true;
    }

    /// <summary>What each resistance is worth to them where the character is going (see <see cref="ResistNeeds"/>); null: the same for all.</summary>
    public Func<MainPlayer, ResistWorth>? ResistWorthOf { get; set; }

    /// <summary>Whether <see cref="ResistWorthOf"/> has its answer for where the character is (<see cref="ResistNeeds.IsKnownFor"/>); null: always.</summary>
    public Func<MainPlayer, bool>? ResistWorthKnown { get; set; }

    /// <summary>The charms among what the character owns that a clearly better outfit stands on by their Strength or Dexterity (<see cref="OutfitPlanner"/>'s answer); null: none is asked for.</summary>
    public Func<MainPlayer, IReadOnlyList<Item>, IReadOnlyList<Item>>? CharmsHoldingUp { get; set; }

    /// <summary>The difficulty played (its resistance penalty makes resistances worth more).</summary>
    public Difficulty Difficulty
    {
        get;
        set
        {
            field = value;
            if (value > Hardest)
                Hardest = value;
        }
    } = Difficulty.Normal;

    // The hardest one played since the bot started: all gear is weighed for it, an easier one being only visited. (Gold for Hell is hunted in Nightmare, whose penalty of 40 for 100
    // leaves resistances over their cap that Hell asks for: the crafted amulet with 10 to all and 30 to lightning was changed there for one of 81 life, and sold; run4306 04:12:29,
    // 28 December 2026. Boots were changed back and forth at every hunt.)
    internal Difficulty Hardest { get; private set; }

    /// <summary>
    /// The hardest difficulty whose reset of points the character has used, or none: their gear is weighed for the build of after it on
    /// every difficulty, an errand to an easier one too.
    /// </summary>
    // (Ysmira, reset to Blizzard in Nightmare, went to Normal for sockets a minute after Diablo: there their gear counted for fire again,
    // run4069 07:23:10, 25 December 2026.)
    public Difficulty? ResetOn
    {
        get => _resetOn;
        set
        {
            if (_resetOn == value)
                return;
            _resetOn = value;
            _needs.Clear();
            _theirs = null;
        }
    }

    private Difficulty? _resetOn;

    // The difficulty whose build their gear is for.
    private Difficulty Stage => _resetOn is { } reset && reset > Hardest ? reset : Hardest;

    /// <summary>
    /// What the class wants from gear once its build is done: the skills of its build, a level of each by the damage it adds
    /// (<see cref="SkillWorth"/>), its spell element and skill pages, whether it casts. What a character weighs their own gear
    /// by is <see cref="NeedsOf(MainPlayer)"/>.
    /// </summary>
    public GearNeeds NeedsOf(CharacterClass characterClass)
    {
        var plan = (_buildSkills(characterClass) ?? []).GroupBy(s => s.Skill).ToDictionary(g => g.Key, g => g.Max(s => s.Level));
        return NeedsOf(characterClass, _attackSkills(characterClass).Where(plan.ContainsKey), plan, SkillWorth.UsualLife);
    }

    /// <summary>
    /// What the character wants from gear now: as their class's build, but by the points the character has spent, the attacks the character has of it (the
    /// strongest the character plays with while the character has none of its main ones) and their own life.
    /// </summary>
    public GearNeeds NeedsOf(MainPlayer player)
    {
        ArgumentNullException.ThrowIfNull(player);
        var points = player.Skills.Where(s => s.Value.Learned > 0).ToDictionary(s => s.Key, s => (int)s.Value.Level);
        var attacks = _attackSkills(player.Class).Where(points.ContainsKey).Concat(_profiles.For(player).AsPlayed(player).Skills.Attacks.Where(points.ContainsKey)).ToList();
        // (Nothing of it yet: the build's end. Their life without gear, which wearing other gear does not change: with it, two
        // sets of unlike life could each look better while the other is worn.)
        var ownLife = player.BaseStats.GetValue(StatId.MaxLife) is { } life and > 0 ? life : SkillWorth.UsualLife;
        return SwungNow(player, points, ownLife, attacks.Exists(Damage.Deals)
            ? NeedsOf(player.Class, attacks, points, ownLife)
            : NeedsOf(player.Class)) with { BaseResist = KeptUpResist(player, points) };
    }

    // What the buffs they keep up give to every resistance: gear need not give it again.
    // (Kessra, 176 to fire with Fade on, so at the cap in Hell: a wand with 114 mana given for one with 19 to fire, twice in one night, and a trapper's mana is what
    // each trip to town is for; run4495 05:38:44, 30 December 2026.)
    private int KeptUpResist(MainPlayer player, Dictionary<SkillId, int> points) =>
        _profiles.For(player).Buffs.Where(b => points.ContainsKey(b.Skill) && !b.IsReplacedFor(player) && player.Level >= b.From)
            .Select(b => _data.SkillGifts.Of(b.Skill, points[b.Skill], s => points.GetValueOrDefault(s)))
            .Select(gifts => Resists.Min(r => gifts.Where(s => s.Id == r).Sum(s => s.Value)))
            .DefaultIfEmpty(0).Max();

    private static readonly System.Collections.Immutable.ImmutableArray<StatId> Resists = [StatId.FireResist, StatId.ColdResist, StatId.LightningResist, StatId.PoisonResist];

    // The same needs, the weapon weighed by what the attack the character plays now takes from it (skills.txt's SrcDam), whatever the build lives
    // on later. (Aldren, a Hammerdin of level 4 with Sacrifice, whose profile lives on mana: a weapon's damage was worth a caster's tenth of a
    // point, and they swung their first Short Sword, 2 to 7, at nine Skeleton Archers with 800 gold in their purse, run3941 19:07-19:09,
    // 23 December 2026.)
    private GearNeeds SwungNow(MainPlayer player, Dictionary<SkillId, int> points, double life, GearNeeds needs)
    {
        var profile = _profiles.For(player).AsPlayed(player);
        // (No attack skill yet: one who fights at arm's length swings the weapon as it is.)
        var played = profile.Skills.Played(s => points.GetValueOrDefault(s));
        var share = played.Count > 0 ? _data.SkillTraits.Find(played[0])?.WeaponShare ?? 0 : profile.Style.Kind == CombatKind.Melee ? 1 : 0;
        // (An archer's staff counted for its blows, and no sword and shield were better than it.)
        IReadOnlyList<string> types = played.Count > 0 ? WeaponSkills.WeaponsFor(_data, played[0]) : [];
        return share <= 0 ? needs
            : needs with { AttacksWith = types.Count == 0 ? null : i => i.TypeCode is { } type && types.Any(t => _data.IsItemType(type, t)), WeaponDamageLife = life, AttackDamage = played.Count > 0 ? Damage.At(played[0], points[played[0]], s => points.GetValueOrDefault(s)) / share : 0 };
    }

    /// <summary>
    /// How much better the character would be with <paramref name="weapon"/> than with the weapon in their hand, in their life: its score over the
    /// worn one's, and over the shield's too when it takes both hands. Null when their attack takes nothing from a weapon, or the character
    /// cannot wear it.
    /// </summary>
    /// <param name="player">Them.</param>
    /// <param name="weapon">The weapon (a smith's).</param>
    /// <param name="equipped">What they wear.</param>
    public double? WeaponGain(MainPlayer player, Item weapon, IReadOnlyList<Item> equipped)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(weapon);
        ArgumentNullException.ThrowIfNull(equipped);
        var needs = NeedsOf(player);
        if (needs.WeaponDamageLife <= 0 || SlotOf(weapon) != GearSlot.Weapon || !CanWear(player, weapon, equipped) || Score(weapon, needs) is not { } score)
            return null;
        var replaced = equipped.Where(e => SlotOf(e) == GearSlot.Weapon || (weapon.Info?.IsTwoHanded == true && SlotOf(e) == GearSlot.Shield));
        return (score - replaced.Sum(e => Score(e, needs) ?? 0)) / needs.WeaponDamageLife;
    }

    // The needs of the class's build with these attacks, points and life. (The old weighing counted a +3 to any one skill, Ice
    // Bolt too, and resistances past the cap as much as below it: three lightning rings looked better than a fire one.)
    private GearNeeds NeedsOf(CharacterClass characterClass, IEnumerable<SkillId> attacks, Dictionary<SkillId, int> points, double life)
    {
        // (Stage 42 of the architecture's migration: their profile's UsesMana; was a Sorceress, a Necromancer or a Warlock.)
        var profile = _profiles.For(characterClass);
        var ranks = Ranks(characterClass, profile);
        var main = attacks.Where(a => ranks.GetValueOrDefault(a) == MainAttack).ToList();
        var worth = new SkillWorth(Damage, _data.SkillTraits, main.Count > 0 ? main : attacks.Where(Damage.Deals).Take(1), ranks.Keys, s => points.GetValueOrDefault(s), life);
        // A main attack's level, a mastery's: the damage it adds. What the tables do not put in damage (an aura, a buff, an
        // attack not learned yet): by its rank beside a main attack's.
        var skills = ranks.ToDictionary(r => r.Key, r => worth.Of(r.Key) ?? (r.Value <= 1 || !worth.Known ? r.Value : worth.OfAttack * r.Value / MainAttack));

        // The skill pages of the build's maxed skills (skilldesc.txt SkillPage), as the game numbers them.
        // (By threes, not eights, once: an Assassin's "+N to Traps" was worth nothing, and a Necromancer's wand with +3 to a page of its own was bought for 19,750 gold as
        // an Assassin's, 114 mana the less; run4494 04:44:22, 30 December 2026.)
        var tabs = new Dictionary<int, double>();
        foreach (var (skill, weight) in skills.Where(s => ranks[s.Key] >= Maxed || worth.Of(s.Key) is not null))
        {
            if (TabOf(characterClass, skill) is { } tab)
                tabs[tab] = tabs.GetValueOrDefault(tab) + weight;
        }

        var (element, elementTabs) = SpellElementOf(characterClass, ranks);
        return new GearNeeds
        {
            Class = characterClass,
            Caster = profile.UsesMana,
            Skills = skills,
            SkillTabs = tabs,
            // (Stage 42: their build's element, Fire for the Fire Sorceress; was Fire for any Sorceress.)
            SpellElement = element,
            // (Their fire page: +3 to Fire Skills on Leaf counted for Teleport and Charged Bolt too.) (Stage 42: the pages of
            // their main attacks of the element, the Fire Sorceress's fire page; was a Sorceress's first page.)
            ElementSkills = elementTabs.Sum(tabs.GetValueOrDefault),
            ElementDamagePercent = element is { } more && worth.Known ? worth.MorePercent(more) : 1.5,
            ElementPiercePercent = element is { } less && worth.Known ? worth.LessResistance(less) : 2,
            // (One who swings the weapon: its damage is weighed as a level of an attack is, by their life.)
            WeaponDamageLife = !profile.UsesMana && worth.Known ? life : 0,
            Difficulty = Hardest,
            Defense = Defenses.For(characterClass, Hardest),
            // (What a caster's wand would crush, the caster never hits with.)
            CrushedLife = profile.UsesMana ? 0 : Defenses.CrushedLife(Hardest, profile.Style.FightsFromAfar),
            // (Stage 42: their profile's; were the class tables, which Profiles.Generic keeps.)
            LifePerVitality = profile.LifePerVitality,
            ManaPerEnergy = profile.ManaPerEnergy,
            GuideRunewords = profile.GuideRunewords,
        };
    }

    // The ranks of a build's skills: its main attacks (maxed, cast all the time), what it maxes beside them (a mastery, an
    // aura), its other attacks, and a one-point utility.
    private const int MainAttack = 12;
    private const int Maxed = 6;
    private const int OtherAttack = 3;

    private Dictionary<SkillId, int> Ranks(CharacterClass characterClass, CharacterProfile profile)
    {
        var ranks = new Dictionary<SkillId, int>();
        if (_buildSkills(characterClass) is not { } build)
            return ranks;
        var attacks = _attackSkills(characterClass);
        var synergies = FeedsOnly(build, attacks, profile);
        foreach (var (skill, level) in build)
        {
            // (A skill maxed for what it adds to the attacks counts as little as a utility: see FeedsOnly.)
            var rank = synergies.Contains(skill) ? 1 : attacks.Contains(skill) && level >= 20 ? MainAttack : level >= 20 ? Maxed : attacks.Contains(skill) ? OtherAttack : 1;
            ranks[skill] = Math.Max(ranks.GetValueOrDefault(skill), rank);
        }

        return ranks;
    }

    private int? TabOf(CharacterClass characterClass, SkillId skill) =>
        _data.Skills.Find(skill) is { } info && _data.SkillDescriptions.Find(info.Description) is { Page: > 0 } description
            ? SkillLevels.TabLayer(characterClass, description.Page)
            : null;

    // The skills of the build maxed only for their synergy to its main attacks: the game counts the points spent in them
    // (skills.txt: skill('Fire Bolt'.blvl)), so a level of them from an item adds nothing to what the character casts. A maxed skill
    // that feeds a main attack and is not cast itself (no attack, no buff, no aura), or an attack maxed after a stronger
    // one that it feeds (Fire Bolt after Meteor, Teeth after Bone Spear). (Leaf's Fire Bolt was weighed as their Fire Ball is:
    // 72 of its 240, and Spirit looked 48 too little better.)
    private HashSet<SkillId> FeedsOnly(IReadOnlyList<(SkillId Skill, int Level)> build, IReadOnlyList<SkillId> attacks, CharacterProfile profile)
    {
        var strength = attacks.Select((skill, index) => (skill, index)).DistinctBy(s => s.skill).ToDictionary(s => s.skill, s => s.index);
        var cast = profile.Buffs.Concat(profile.FightBuffs).Select(b => b.Skill).Concat(profile.Auras).ToHashSet();
        if (profile.CorpseFollowUp is { } corpse)
            cast.Add(corpse);
        var main = new List<SkillId>();
        var feeds = new HashSet<SkillId>();
        var maxed = build.Where(s => s.Level >= 20).Select(s => s.Skill).Distinct().ToList();
        foreach (var skill in maxed.Where(strength.ContainsKey))
            (main.Exists(m => strength[m] < strength[skill] && Feeds(skill, m)) ? (ICollection<SkillId>)feeds : main).Add(skill);
        feeds.UnionWith(maxed.Where(s => !strength.ContainsKey(s) && !cast.Contains(s) && main.Exists(m => Feeds(s, m))));
        return feeds;

        bool Feeds(SkillId skill, SkillId attack) => _data.SkillTraits.Find(attack)?.Synergies.Contains(skill) == true;
    }

    // Their spell element (stage 42 of the architecture's migration): the element (SkillTraits, skills.txt's EType) of the main
    // attacks of their build, the maxed ones the character casts all the time, the one most of them share (the
    // first of the build's order on a tie); none without a build, or when they have no element. With it, the skill tabs
    // those attacks are on (class × 3 + page − 1), whose levels a "+1 to the element's skills" raises.
    private (Element? Element, IReadOnlyList<int> Tabs) SpellElementOf(CharacterClass characterClass, Dictionary<SkillId, int> ranks)
    {
        var main = ranks.Where(s => s.Value >= MainAttack)
            .Select(s => (Skill: s.Key, Element: _data.SkillTraits.Find(s.Key)?.Element))
            .Where(s => s.Element is not null)
            .ToList();
        if (main.Count == 0)
            return (null, []);
        var element = main.GroupBy(s => s.Element!.Value).OrderByDescending(g => g.Count()).First().Key;
        var tabs = main.Where(s => s.Element == element)
            .Select(s => TabOf(characterClass, s.Skill))
            .OfType<int>()
            .Distinct()
            .ToList();
        return (element, tabs);
    }

    private GearNeeds Needs(CharacterClass characterClass) =>
        _needs.TryGetValue((characterClass, Hardest), out var needs) ? needs : _needs[(characterClass, Hardest)] = NeedsOf(characterClass);

    // Their own needs, worked out anew when the character has spent a point, gained life or changed difficulty. (Asked for every item
    // weighed: the player read last is told by their lists first.)
    internal GearNeeds Needs(MainPlayer player)
    {
        var resist = ResistWorthOf?.Invoke(player) ?? ResistWorth.Usual;
        var defense = DefenseFor(player);
        if (_theirs is { } character && character.Difficulty == Hardest && character.Needs.Resist == resist && character.Needs.Defense == defense && ReferenceEquals(character.Skills, player.Skills) && ReferenceEquals(character.Stats, player.BaseStats) && character.Needs.Class == player.Class)
            return character.Needs;
        var key = $"{player.BaseStats.GetValue(StatId.MaxLife)} {string.Join(' ', player.Skills.Where(s => s.Value.Learned > 0).OrderBy(s => s.Key).Select(s => $"{(int)s.Key}:{s.Value.Level}"))}";
        var needs = _theirs is { } before && before.Difficulty == Hardest && before.Key == key && before.Needs.Class == player.Class && before.Needs.Resist == resist && before.Needs.Defense == defense
            ? before.Needs : NeedsOf(player) with { Resist = resist, Defense = defense };
        _theirs = new Character(player.Skills, player.BaseStats, Hardest, key, needs);
        return needs;
    }

    private sealed record Character(IReadOnlyDictionary<SkillId, SkillPoints> Skills, StatList Stats, Difficulty Difficulty, string Key, GearNeeds Needs);

    private Character? _theirs;

    private SkillDamage Damage => _damage ??= new SkillDamage(_data);

    private SkillDamage? _damage;

    /// <summary>
    /// How good the item is for the class on its own (null while it is not identified, when its magic is unknown):
    /// <see cref="GearValue"/>, with a belt's potion rows and a runeword on top. Comparing with what is worn goes
    /// through <see cref="Gain"/>, which counts resistances over the whole set.
    /// </summary>
    public double? Score(Item item, CharacterClass characterClass)
    {
        ArgumentNullException.ThrowIfNull(item);
        return Score(item, Needs(characterClass));
    }

    // (Stage 46 of the architecture's migration: Score by the needs given, so the mercenary's weighing keeps a fighter's with no
    // build, as the Barbarian's needs were before they had one.)
    private double? Score(Item item, GearNeeds needs)
    {
        if (IsUnknown(item))
            return null;
        // Broken (no durability left: the stat is gone): worth nothing worn, so anything for the slot replaces it.
        if (KeepPolicy.IsBroken(item))
            return 0;
        return GearValue.Alone(item, needs) + Extra(item, needs);
    }

    /// <summary>What a belt's row of four potions is worth, in points of life.</summary>
    public const int BeltRow = 35;

    /// <summary>
    /// What a runeword the guides for their build pick (<see cref="Characters.CharacterProfile.GuideRunewords"/>) weighs more
    /// than its stats: about two runewords' worth (<see cref="RunewordPlanner.WorthMaking"/> is 8), so a guide's pick goes
    /// first and the scoring decides among the rest. (Peace, which no guide gives a Sorceress, beat their Stealth by 11 on
    /// its resistances at 17:35 on 16 December, their cast rate lost.)
    /// </summary>
    public const double GuidePick = 40;

    // What a runeword weighs more than its stats, at most: some of what it does is no stat.
    private const double RunewordMore = 20;

    // What GearValue does not see: a belt's rows of potions, and a runeword (not all its stats are read), more for a
    // guide's pick for the build whose needs these are.
    internal double Extra(Item item, GearNeeds needs)
    {
        var extra = 0.0;
        // (Leaf, made, was not taken for an upgrade while its stats went unread; they are read now: a little only, and never more than
        // those stats are worth to them. Steel, all of it for one who swings, beat a Necromancer's wand and its 16 mana by this alone,
        // run3911 11:15:43, 23 December 2026.)
        // (Not for the mercenary, whose needs name no skills: what a runeword does for them is its auras', counted by AurasWorth. By these 25 points alone a Stealth of 58
        // defence, 86, took the place of an Iceblink of 256, 69, on a guard of Hell, dead again four times in half an hour; run4326 08:12:01, 28 December 2026.)
        if (item.IsRuneword && needs.Skills.Count > 0)
            extra += IsGuidePick(item, needs) ? RunewordMore + GuidePick : Math.Clamp(GearValue.Alone(item, needs), 0, RunewordMore);
        // A belt's rows hold potions (a Sash 2, a Belt 3, a Plated Belt 4): four more at a key's press, each a good part of
        // their life or mana, against an affix's 60 life once. (At 10 a row a Light Belt of 83 life kept off every belt of four
        // rows at level 60, 8 potions at hand and 17 in the pack.)
        if (SlotOf(item) == GearSlot.Belt)
            extra += new Belt { Equipped = item.Class }.Rows * BeltRow;
        // (The mercenary's needs name no skills.)
        if (needs.Skills.Count > 0 && TakesTheirShape(item))
            extra -= ShapeTaken;
        return extra;
    }

    /// <summary>True for a runeword the guides for the build of <paramref name="needs"/> pick.</summary>
    public bool IsGuidePick(Item item, GearNeeds needs)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(needs);
        if (!item.IsRuneword || needs.GuideRunewords.Count == 0)
            return false;
        // (Which runeword an item is, worked out once for each read of it: the outfit search asks thousands of times.)
        var names = _runewordNames.GetValue(item.Stats, _ => _data.ItemNames.Runeword(item) is { } word ? [Plain(word.Name), Plain(_data.ItemNames.RunewordName(word))] : []);
        return needs.GuideRunewords.Any(g => names.Contains(Plain(g)));

        // ("Ancients' Pledge" in runes.txt, "Ancient's Pledge" in the game's own words: told apart by letters only.)
        static string Plain(string name) => new([.. name.Where(char.IsLetter).Select(char.ToLowerInvariant)]);
    }

    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<StatList, string[]> _runewordNames = new();

    /// <summary>
    /// What wearing the item adds to what is worn (negative: worse): the set's value with it, in place of what it
    /// replaces (the worse ring; a two-handed weapon takes the shield off too), minus the set's value now. Null while
    /// the item is not identified.
    /// </summary>
    public double? Gain(Item item, MainPlayer player, IReadOnlyList<Item> equipped)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (IsUnknown(item))
            return null;
        // (Whether it is an upgrade, and then by how much, is asked one after the other, for thousands of bases.)
        var needs = Needs(player);
        if (_gain is { } last && ReferenceEquals(last.Item, item) && ReferenceEquals(last.Character, player) && ReferenceEquals(last.Worn, equipped) && ReferenceEquals(last.Needs, needs))
            return last.Gain;
        var gain = GainOf([item], player, equipped);
        _gain = new Weighed(item, player, equipped, needs, gain);
        return gain;
    }

    /// <summary>
    /// The value of a worn set: <see cref="GearValue"/> over the items and the bonuses of the set items worn together
    /// (an item's own bonuses for the number of its set worn, the set's, and its full bonus), plus belts' rows and
    /// runewords. (Sigon's Guard, Wrap and Gage together give more than each alone.)
    /// </summary>
    public double ValueOf(IReadOnlyCollection<Item> worn, CharacterClass characterClass)
    {
        ArgumentNullException.ThrowIfNull(worn);
        return ValueOf(worn, Needs(characterClass));
    }

    private double ValueOf(IReadOnlyCollection<Item> worn, GearNeeds needs, Dictionary<Item, double>? known = null)
    {
        var items = worn.Where(e => !KeepPolicy.IsBroken(e)).ToList();
        var value = items.Sum(i => Extra(i, needs));
        if (SetBonus(items) is { } bonus)
            items.Add(bonus);
        return GearValue.Of(items, needs, i => known is not null && known.TryGetValue(i, out var own) ? own : GearValue.WithoutTotals(i, needs)) + value;
    }

    /// <summary>The bonuses of the set items among the items, as one made-up item (null for none).</summary>
    public Item? SetBonus(IEnumerable<Item> items)
    {
        var properties = _data.SetBonuses(items.Where(i => i.Quality == ItemQuality.Set && i.IsIdentified).Select(i => i.FileIndex));
        return properties.Count == 0 ? null : new Item { Id = new UnitId(0xFFFF_FFFE), IsIdentified = true, Stats = new StatList(_data.StatsOf(properties)) };
    }

    /// <summary>
    /// What wearing the items together adds to what is worn (each in place of what is in its slot; a two-handed weapon
    /// takes the shield off; a shield cannot go with a two-handed weapon: null). Set bonuses count.
    /// </summary>
    public double? GainOf(IReadOnlyList<Item> incoming, MainPlayer player, IReadOnlyList<Item> equipped)
    {
        ArgumentNullException.ThrowIfNull(incoming);
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(equipped);
        // (Stage 47: what the weapon swap holds, a Wand of Lower Resistance, is not what the character fights with.)
        equipped = InHand(equipped);
        var after = equipped.ToList();
        foreach (var item in incoming)
        {
            var slot = SlotOf(item);
            if (slot == GearSlot.None)
                return null;
            if (slot == GearSlot.Weapon && TakesBoth(player, item))
                after.RemoveAll(e => SlotOf(e) == GearSlot.Shield);
            if (slot == GearSlot.Shield && after.Any(e => SlotOf(e) == GearSlot.Weapon && TakesBoth(player, e)))
                return null;
            if (Replaces(item, player, after) is { } replaced)
                after.Remove(replaced);
            after.Add(item);
        }

        // (Stage 47: a weapon their attack cannot be cast with is no upgrade over one it can, whatever it is worth: a bow for
        // their arrows, javelins for their javelins; and one it can be cast with is worth that much more over one it cannot.)
        var fit = 0.0;
        if (incoming.Any(i => SlotOf(i) == GearSlot.Weapon) && WeaponsWanted(player) is { Count: > 0 } wanted)
        {
            var fitsNow = FitsWanted(equipped, wanted);
            var fitsAfter = FitsWanted(after, wanted);
            if (fitsNow && !fitsAfter)
                return null;
            if (!fitsNow && fitsAfter)
                fit = WeaponFitWorth;
        }

        var needs = Needs(player);
        var now = WeighedNow(equipped, needs);
        return ValueOf(after, needs, now.Own) - now.Value + fit;
    }

    // What the character wears now, weighed once for all that is weighed against it (items never change, so the same ones weigh the same).
    private WornNow WeighedNow(IReadOnlyList<Item> equipped, GearNeeds needs)
    {
        if (_now is not { } now || !ReferenceEquals(now.Needs, needs) || now.Worn.Length != equipped.Count || now.Worn.Where((item, i) => !ReferenceEquals(item, equipped[i])).Any())
        {
            var own = new Dictionary<Item, double>(ReferenceEqualityComparer.Instance);
            foreach (var item in equipped)
                own[item] = GearValue.WithoutTotals(item, needs);
            _now = now = new WornNow([.. equipped], needs, ValueOf(equipped, needs, own), own);
        }

        return now;
    }

    internal bool TakesBoth(MainPlayer player, Item weapon) => _profiles.For(player).Hands.TakesBoth(_data, player, weapon);

    private sealed record WornNow(Item[] Worn, GearNeeds Needs, double Value, Dictionary<Item, double> Own);

    private WornNow? _now;

    /// <summary>
    /// The one-handed weapon and the shield among <paramref name="owned"/> clearly better together than the two-handed weapon
    /// the character holds, though neither may be alone (a shield cannot go with a staff at all, and a plain sword is no match for one).
    /// Empty when there is no such pair, or the weapon alone is as good a step (the shield follows it into the free hand).
    /// </summary>
    /// <param name="player">Them.</param>
    /// <param name="equipped">What the character wears.</param>
    /// <param name="owned">What the character has to wear instead: carried or stashed.</param>
    /// <param name="margin">What the pair must add to the set.</param>
    public IReadOnlyList<Item> PairOfHands(MainPlayer player, IReadOnlyList<Item> equipped, IEnumerable<Item> owned, double margin = 8)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(equipped);
        ArgumentNullException.ThrowIfNull(owned);
        if (!HoldsTwoHanded(equipped))
            return [];
        // (Khalim's Will is a weapon too, and not theirs to keep in hand.)
        var wearable = owned.Where(i => i.IsIdentified && !i.IsQuestItem && !KeepPolicy.IsBroken(i) && CanWear(player, i, equipped)).ToList();
        var shields = wearable.Where(i => SlotOf(i) == GearSlot.Shield).ToList();
        IReadOnlyList<Item> best = [];
        var bestGain = margin;
        foreach (var weapon in shields.Count == 0 ? [] : wearable.Where(i => SlotOf(i) == GearSlot.Weapon && i.Info?.IsTwoHanded != true))
        {
            if (IsUpgrade(weapon, player, equipped, margin))
                continue;
            foreach (var shield in shields)
                if (GainOf([weapon, shield], player, equipped) is { } gain && gain > bestGain)
                    (best, bestGain) = ([weapon, shield], gain);
        }

        return best;
    }

    /// <summary>True when the weapon in their hand takes both.</summary>
    public bool HoldsTwoHanded(IReadOnlyList<Item> equipped) => InHand(equipped).Any(e => SlotOf(e) == GearSlot.Weapon && e.Info?.IsTwoHanded == true);

    /// <summary>
    /// What a weapon their attack is cast with is worth over one it is not (stage 47: a bow when their arrows have the points,
    /// though the javelins the character starts with weigh more): more than any outfit, as without it they have no attack.
    /// </summary>
    // (It was 40, a good item's worth: a level 38 Amazon's sword outfit was +362, and every skill of theirs asked a javelin; run4154, 26 December 2026.)
    public const double WeaponFitWorth = 1000;

    /// <summary>
    /// The item types the weapon must be of for the attack the character plays now (stage 47): those of the first attack of their
    /// profile as played (its phase) that the character has points in; empty when that attack needs no weapon type (a spell), or the character
    /// has none yet.
    /// </summary>
    public IReadOnlyList<string> WeaponsWanted(MainPlayer player)
    {
        ArgumentNullException.ThrowIfNull(player);
        // (Asked for each of thousands of weapons weighed for the same them.)
        if (_wanted is { } known && ReferenceEquals(known.Character, player))
            return known.Types;
        var skill = _profiles.For(player).AsPlayed(player).Skills.Played(s => player.Skills.TryGetValue(s, out var points) ? points.Learned : 0).Cast<SkillId?>().FirstOrDefault();
        var types = skill is { } first ? WeaponSkills.WeaponsFor(_data, first) : [];
        _wanted = new(player, types);
        return types;
    }

    /// <summary>
    /// True when their attack asks no weapon type, or the character wears a weapon of one it asks, or owns one (in the bag or a stash) they can wear.
    /// </summary>
    // (One in the stash counts: the outfit wears it once it can shoot, WeaponSkills.Shootable.)
    internal bool HasWantedWeapon(MainPlayer player, IReadOnlyList<Item> items) => WeaponsWanted(player) is var wanted
        && (wanted.Count == 0 || items.Any(i => (i.Location == ItemLocation.Equipped || i.IsOwned) && FitsWanted([i], wanted) && (i.Location == ItemLocation.Equipped || CanWear(player, i))));

    /// <summary>The share of throws left in the thrown weapon worn (<see cref="WeaponSkills.ThrowsLeft"/>).</summary>
    internal double ThrowsLeft(IEnumerable<Item> equipped) => WeaponSkills.ThrowsLeft(_data, equipped);

    /// <summary>True when the item is no weapon, their attack asks no weapon type, or it is of a type it asks (<see cref="WeaponsWanted"/>).</summary>
    internal bool CastsTheirAttack(MainPlayer player, Item item) =>
        SlotOf(item) != GearSlot.Weapon || WeaponsWanted(player) is { Count: 0 } || FitsWanted([item], WeaponsWanted(player));

    // True when the weapon among the items is of one of the types wanted.
    private bool FitsWanted(IEnumerable<Item> items, IReadOnlyList<string> wanted) =>
        items.Where(i => SlotOf(i) == GearSlot.Weapon).Any(w => w.TypeCode is { } type && wanted.Any(t => _data.IsItemType(type, t)));

    // The items worn in the hands the character fights with and the rest of their gear, without the weapon swap's (stage 47).
    private static IReadOnlyList<Item> InHand(IReadOnlyList<Item> equipped) =>
        equipped.Any(WeaponSkills.IsOnSwap) ? equipped.Where(e => !WeaponSkills.IsOnSwap(e)).ToList() : equipped;

    /// <summary>
    /// Set items that are worth wearing together though not one by one (their bonuses together): the best group of
    /// the set items the character owns and can wear (carried or stashed), for each set with two or more of its items at hand,
    /// whose gain together beats each one's alone by <paramref name="margin"/>. Empty for none.
    /// </summary>
    public IReadOnlyList<Item> SetGroup(MainPlayer player, IReadOnlyList<Item> equipped, IEnumerable<Item> owned, double margin = 8)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(equipped);
        ArgumentNullException.ThrowIfNull(owned);
        var candidates = owned.Where(i => i.Quality == ItemQuality.Set && i.IsIdentified && !equipped.Any(e => e.Id == i.Id)
                                          && SlotOf(i) != GearSlot.None && CanWear(player, i, equipped) && _data.SetItems.Find(i.FileIndex) is not null).ToList();
        IReadOnlyList<Item> best = [];
        var bestGain = 0.0;
        foreach (var set in candidates.GroupBy(i => _data.SetItems.Find(i.FileIndex)!.Set))
        {
            var worn = equipped.Count(e => e.Quality == ItemQuality.Set && _data.SetItems.Find(e.FileIndex)?.Set == set.Key);
            var pieces = set.DistinctBy(i => i.FileIndex).Take(8).ToList();
            if (pieces.Count + worn < 2)
                continue;
            // Every group of the pieces (a set has at most six): one per slot, two rings at most.
            for (var mask = 1; mask < 1 << pieces.Count; mask++)
            {
                var group = pieces.Where((_, i) => (mask & (1 << i)) != 0).ToList();
                if (group.GroupBy(SlotOf).Any(g => g.Count() > (g.Key == GearSlot.Ring ? 2 : 1)))
                    continue;
                if (GainOf(group, player, equipped) is not { } gain)
                    continue;
                var alone = group.Max(i => GainOf([i], player, equipped) ?? double.MinValue);
                if (gain > bestGain && gain > alone + margin && gain > margin)
                    (best, bestGain) = (group, gain);
            }
        }

        return best;
    }

    /// <summary>
    /// True when the item on the ground is worth picking up: supplies; magic, rare, set and unique items while gold is
    /// below <see cref="SellPolicy.SellingBelowGold"/> (to sell, or to wear); and a plain item only when it would be worn.
    /// </summary>
    public bool IsWorthPickingUp(Item item, MainPlayer player, IReadOnlyList<Item> equipped, int totalGold,
        Monster? mercenary = null, IReadOnlyList<Item>? mercenaryWears = null)
    {
        ArgumentNullException.ThrowIfNull(item);
        // Gold only while the character has less than 100,000 in all (each pile picked up is a detour; past that it buys nothing the character
        // lacks).
        if (item.Class == ItemId.Gold)
            // (The purse holds 10,000 a level: full, the game leaves it lying.)
            return (player.GetStat(StatId.Gold) ?? 0) < 10_000 * Math.Max(1, player.GetStat(StatId.Level) ?? 1)
                && (totalGold < GoldEnough || player.Position.DistanceTo(item.Position) <= GoldAtHand);
        // (Keys always: locked chests hold the better loot.)
        // (Every gem, as the keep rules keep every gem: the Hellforge gives two flawless and a perfect one.)
        if (KeepPolicy.IsSupply(item) || CubeRecipes.IsGem(item.Class) || item.IsQuestItem || KeepPolicy.IsTreasure(item) || KeepPolicy.IsRune(item) || item.Class == ItemId.Key)
            return true;
        // A base for a runeword their runes make (a 2-socket body armour for Stealth while the character has Tal and Eth).
        if (IsBase(item))
            return true;
        // (Or for Charsi's imbue, while it waits.)
        if (IsImbueBase?.Invoke(item) == true)
            return true;
        // What the mercenary would wear instead of its own (a better polearm, helm or armour for an Act 2 guard), when it
        // is no use to the player.
        var forMercenary = mercenary is not null && IsMercenaryUpgrade(item, mercenary, mercenaryWears ?? []);
        // Unidentified, its magic unknown (no score, so never an upgrade): one the character could wear is taken to be identified
        // (with 100,000 gold the character took no magic item at all, and their empty gloves, belt and boots stayed empty).
        if (!item.IsIdentified && SlotOf(item) != GearSlot.None && CanWear(player, item))
            return true;
        if (item.Quality is ItemQuality.Magic or ItemQuality.Rare or ItemQuality.Set or ItemQuality.Unique or ItemQuality.Crafted)
            return totalGold < SellPolicy.SellingBelowGold || IsUpgrade(item, player, equipped) || forMercenary
                   || (mercenary is not null && !item.IsIdentified && MercenarySlotOf(item, mercenary.Class) != GearSlot.None);
        return IsUpgrade(item, player, equipped) || forMercenary;
    }

    // ---- The mercenary ----

    /// <summary>The mercenary's slot for the item (head, torso, weapon, the iron wolf's shield), or none when it cannot use it.</summary>
    public GearSlot MercenarySlotOf(Item item, MonsterId mercenary)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.TypeCode is not { } type || _data.ClassOf(type).Length > 0)
            return GearSlot.None; // class items (a Wolf Head, a wand...) are the players'
        if (_data.IsItemType(type, "helm") || _data.IsItemType(type, "circ"))
            return GearSlot.Head;
        if (_data.IsItemType(type, "tors"))
            return GearSlot.Torso;
        if (MercenaryWeapons.TryGetValue(mercenary, out var weapons) && weapons.Any(w => _data.IsItemType(type, w)))
            return GearSlot.Weapon;
        return mercenary == MonsterId.IronWolf && _data.IsItemType(type, "shie") ? GearSlot.Shield : GearSlot.None;
    }

    /// <summary>
    /// True when the mercenary meets the item's level, strength and dexterity (its own stats; a stat the game does not
    /// show for it counts as met, the game then says no).
    /// </summary>
    public static bool MercenaryCanWear(Monster mercenary, Item item)
    {
        ArgumentNullException.ThrowIfNull(mercenary);
        ArgumentNullException.ThrowIfNull(item);
        return item.Info is { } info
               && (mercenary.GetStat(StatId.Level) ?? int.MaxValue) >= info.RequiredLevel
               && (mercenary.GetStat(StatId.Strength) ?? int.MaxValue) >= RequiredStrength(item)
               && (mercenary.GetStat(StatId.Dexterity) ?? int.MaxValue) >= RequiredDexterity(item);
    }

    /// <summary>
    /// <see cref="MercenaryCanWear"/>, and at the level the item asks with all it has: its affixes', its own as a unique or set one, its
    /// runes'.
    /// </summary>
    // (A Rogue of level 2 was kept a magic armour whose life asked for more, taken out of the stash and put back at each visit as "better
    // than what the mercenary wears", never given to them: the base alone was asked here, all of it when they were dressed;
    // run3946 19:51:30, 23 December 2026.)
    internal bool MercenaryMayWear(Monster mercenary, Item item) =>
        MercenaryCanWear(mercenary, item) && (mercenary.GetStat(StatId.Level) ?? int.MaxValue) >= (RequiredLevel(item, null) ?? 0);

    /// <summary>How good the item is for a mercenary: a fighter's weighing (damage, defence, life, resistances, leech).</summary>
    /// <remarks>
    /// (Stage 46 of the architecture's migration: a Barbarian's with no build, the needs that weighing borrowed before the Barbarian
    /// had a build of their own (their War Cry Barbarian's skills are not the mercenary's), from <see cref="Profiles.Generic"/>.)
    /// </remarks>
    public double? MercenaryScore(Item item) =>
        Score(item ?? throw new ArgumentNullException(nameof(item)), MercenaryNeeds()) is { } score
            // An aura they carry (Insight's Meditation: mana back for them, fast): a lot, by its level; and what it casts on them when struck.
            ? score + MercenaryExtra(item, MercenaryNeeds())
            : null;

    // As MercenaryScore, for this mercenary: their kind and level are what defence is worth by.
    internal double? MercenaryScore(Item item, Monster mercenary)
    {
        var needs = MercenaryNeeds(mercenary);
        // (What they wear is scored again for every item weighed against it: with their needs worked out anew each time, 150 runewords made up in the wishes took 110 ms. The
        // score of an item stays while their needs do.)
        if (_mercenaryScores.TryGetValue(item, out var known) && ReferenceEquals(known.Needs, needs))
            return known.Score;
        var score = MercenaryScore(item);
        _mercenaryScores.AddOrUpdate(item, new MercenaryScored(needs, score));
        return score;
    }

    private sealed record MercenaryScored(GearNeeds Needs, double? Score);

    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<Item, MercenaryScored> _mercenaryScores = new();

    // An aura that helps kill or gives mana back is worth much; one that only helps against what is hardly met, little. (Brakka's Rogue kept an Edge,
    // Thorns at 15 counted as Insight's Meditation, and an Insight was never planned with its runes in the stash: the character out of mana at
    // Blood Raven, 147 blows of a wand in 163 s, run4145 04:40-04:43, 26 December 2026. What each is worn for:
    // cn.wowhead.com/guides/diablo-2-mercenary-item-builds-runewords, slashingcreeps.com's Act 1 mercenary guide.)
    internal static double AurasWorth(Item item) =>
        item.Stats.Where(s => s.Id == StatId.Aura).Sum(s => s.Value * (LittleAuras.Contains((SkillId)s.Layer) ? 2.0 : 15.0));

    private static readonly FrozenSet<SkillId> LittleAuras =
        new HashSet<SkillId>([SkillId.Thorns, SkillId.Vigor, SkillId.Defiance, SkillId.Cleansing, SkillId.Prayer, SkillId.ResistFire, SkillId.ResistCold, SkillId.ResistLightning]).ToFrozenSet();

    /// <summary>
    /// True when the mercenary can use and wear the item (identified) and it scores better than what it wears in that
    /// slot (anything beats an empty one).
    /// </summary>
    public bool IsMercenaryUpgrade(Item item, Monster mercenary, IReadOnlyList<Item> mercenaryWears)
    {
        ArgumentNullException.ThrowIfNull(mercenary);
        ArgumentNullException.ThrowIfNull(mercenaryWears);
        var slot = MercenarySlotOf(item, mercenary.Class);
        if (slot == GearSlot.None || !MercenaryMayWear(mercenary, item) || MercenaryScore(item, mercenary) is not { } score)
            return false;
        var worn = mercenaryWears.Where(w => MercenarySlotOf(w, mercenary.Class) == slot).Select(w => MercenaryScore(w, mercenary) ?? 0).ToList();
        return worn.Count == 0 || score > worn.Max() + 1;
    }

    /// <summary>True when none of the items is a weapon the mercenary has in hand.</summary>
    internal bool IsUnarmed(Monster mercenary, IEnumerable<Item> items) =>
        !items.Any(i => i.Location == ItemLocation.Mercenary && MercenarySlotOf(i, mercenary.Class) == GearSlot.Weapon);

    /// <summary>The weapons among the items the mercenary can use, the best first.</summary>
    internal IReadOnlyList<Item> WeaponsFor(Monster mercenary, IEnumerable<Item> items) =>
        [.. items.Where(i => MercenarySlotOf(i, mercenary.Class) == GearSlot.Weapon && IsMercenaryUpgrade(i, mercenary, []))
            .OrderByDescending(i => MercenaryScore(i, mercenary) ?? 0)];

    /// <summary>
    /// True for a broken item worth repairing: not ethereal (the smith repairs none), and once repaired a clear upgrade over
    /// what is worn (8, as a runeword worth making).
    /// </summary>
    // (Broken gear scores nothing, so that anything replaces it; nothing then brought it back. 2026-12-14: Lore, Stealth and
    // a third runeword lay broken in their pack for days, Lightning resistance 29 for want of Lore's 30, and a base for
    // another Lore was looked for in every town's shops.)
    public bool IsWorthRepairing(Item item, MainPlayer player, IReadOnlyList<Item> equipped)
    {
        ArgumentNullException.ThrowIfNull(item);
        return KeepPolicy.IsBroken(item) && !item.IsEthereal && IsUpgrade(Repaired(item), player, equipped, margin: RunewordPlanner.WorthMaking);
    }

    /// <summary>The item as the smith gives it back: its durability full.</summary>
    public static Item Repaired(Item item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return item with
        {
            IsBroken = false,
            Stats = new StatList([.. item.Stats.Where(s => s.Id != StatId.Durability), new Stat(StatId.Durability, item.GetStat(StatId.MaxDurability) ?? 0)]),
        };
    }

    /// <summary>
    /// The worn item an upgrade replaces: the one in its slot (of two rings, the one whose loss costs the set least), or
    /// null for an empty slot.
    /// </summary>
    public Item? Replaces(Item upgrade, MainPlayer player, IReadOnlyList<Item> equipped)
    {
        ArgumentNullException.ThrowIfNull(upgrade);
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(equipped);
        equipped = InHand(equipped);
        var slot = SlotOf(upgrade);
        var worn = equipped.Where(e => SlotOf(e) == slot).ToList();
        if (worn.Count == 0 || (slot == GearSlot.Ring && worn.Count < 2))
            return null;
        if (worn.Count == 1)
            return worn[0];
        var needs = Needs(player);
        var rest = equipped.Where(e => !KeepPolicy.IsBroken(e)).ToList();
        return worn.MaxBy(e => KeepPolicy.IsBroken(e) ? double.MaxValue : GearValue.Gain(upgrade, rest, needs, e));
    }
}
