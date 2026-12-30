using System.Collections.Immutable;

namespace D2Dotnet.Game;

/// <summary>
/// What a character wants from gear: the skills it uses, whether it casts, and the difficulty (its resistance penalty).
/// </summary>
public sealed record GearNeeds
{
    /// <summary>The character's class (<c>+skills</c> to it count).</summary>
    public required CharacterClass Class { get; init; }

    /// <summary>
    /// The skills it puts points in, with how much a level of each is worth (Meteor 30, Teleport 1): a <c>+3 to Fire
    /// Ball</c> counts only for these.
    /// </summary>
    public IReadOnlyDictionary<SkillId, double> Skills { get; init; } = new Dictionary<SkillId, double>();

    /// <summary>
    /// The skill pages it uses, as the game's skill tab numbers (class index × 3 + page − 1: a Sorceress's fire spells are
    /// 3), with what a <c>+1 to the tab</c> is worth.
    /// </summary>
    public IReadOnlyDictionary<int, double> SkillTabs { get; init; } = new Dictionary<int, double>();

    /// <summary>What a <c>+1 to the element's skills</c> (Fire Skills) is worth: the levels of its spells of that element.</summary>
    public double ElementSkills { get; init; }

    /// <summary>The element of its spells (Fire for a fire Sorceress), for <c>+% fire skill damage</c> and <c>-% enemy fire resistance</c>; null for none.</summary>
    public Element? SpellElement { get; init; }

    /// <summary>What a percent of <see cref="SpellElement"/>'s <c>+% fire skill damage</c> is worth.</summary>
    public double ElementDamagePercent { get; init; } = 1.5;

    /// <summary>What a percent of <see cref="SpellElement"/>'s <c>-% enemy fire resistance</c> is worth.</summary>
    public double ElementPiercePercent { get; init; } = 2;

    /// <summary>
    /// What weapon damage is worth to one whose attacks swing the weapon: their life (a percent of damage is a percent of life, as
    /// a monster dead that much sooner hurts them that much less), the worth of the weapon the logarithm of its damage times it,
    /// so twice the damage is worth their life × ln 2. Zero: two points a point of the weapon's average damage, as for a weigher
    /// with no attacks to go by.
    /// </summary>
    public double WeaponDamageLife { get; init; }

    /// <summary>
    /// The damage their attack does without the weapon's (a Fire Arrow's fire), in the weapon's points: the more of it, the less another weapon
    /// adds. Zero: the weapon's is all there is (Zeal, Sacrifice).
    /// </summary>
    public double AttackDamage { get; init; }

    /// <summary>
    /// The life one Crushing Blow of theirs takes from a monster they meet: a quarter of what it has left, an eighth from afar, half of its whole left on the average
    /// (a boss loses an eighth of far more). Counted with the weapon's damage by the chance of it. Zero: nothing is known of the monsters.
    /// </summary>
    public double CrushedLife { get; init; }

    /// <summary>
    /// Whether their attack can be made with a weapon (arrows only from a bow): the damage of one it cannot is no living of theirs. Null: with any.
    /// </summary>
    public Func<Item, bool>? AttacksWith { get; init; }

    /// <summary>
    /// The runewords the guides for the build pick (runes.txt names, as "Ancients' Pledge"): worth more than their stats
    /// to the gear's weigher. None: the mercenary's, and a build no guide was read for.
    /// </summary>
    public IReadOnlyCollection<string> GuideRunewords { get; init; } = [];

    /// <summary>True for a caster: cast rate and mana count, weapon damage and attack rating hardly.</summary>
    public bool Caster { get; init; }

    /// <summary>The difficulty: its resistance penalty (Nightmare −40, Hell −100) counts against the gear's resistances.</summary>
    public Difficulty Difficulty { get; init; } = Difficulty.Normal;

    /// <summary>Life per point of vitality (a Sorceress 2), and mana per point of energy (a Sorceress 2).</summary>
    public double LifePerVitality { get; init; } = 2;

    /// <inheritdoc cref="LifePerVitality"/>
    public double ManaPerEnergy { get; init; } = 2;

    /// <summary>What a point of each resistance is worth below the cap: the same for all by default, more for the one the monsters ahead hurt with.</summary>
    public ResistWorth Resist { get; init; } = ResistWorth.Usual;

    /// <summary>What the outfit's defence is worth, by the blows it makes miss (nothing while not known who strikes).</summary>
    public DefenseWorth Defense { get; init; } = DefenseWorth.None;

    /// <summary>Resistances the character has without gear (from skills or quests), added to the gear's.</summary>
    public int BaseResist { get; init; }

    /// <summary>
    /// What a percent of life stolen per hit is worth, in life points; null: the usual (2 for a fighter, 0.2 for a caster).
    /// More for one who drinks no potion and lives by their hits (the mercenary).
    /// </summary>
    public double? LifeStealWorth { get; init; }
}

/// <summary>What a point of each resistance below its cap is worth, in points of life; none below 0.</summary>
/// <param name="Fire">Of fire resistance.</param>
/// <param name="Cold">Of cold resistance.</param>
/// <param name="Lightning">Of lightning resistance.</param>
/// <param name="Poison">Of poison resistance.</param>
public readonly record struct ResistWorth(double Fire, double Cold, double Lightning, double Poison)
{
    /// <summary>Not knowing what is ahead: fire, cold and lightning alike, poison half of them.</summary>
    public static ResistWorth Usual { get; } = new(GearValue.ResistPoint, GearValue.ResistPoint, GearValue.ResistPoint, GearValue.ResistPoint / 2);

    /// <summary>All four together.</summary>
    public double Sum => Fire + Cold + Lightning + Poison;
}

/// <summary>
/// How good gear is for a character, as a number to compare: a whole set of worn items is valued together, so
/// resistances count up to the cap (75%, after the difficulty's penalty) and no further, and an item is better than
/// another when the set with it is worth more (<see cref="Gain"/>). Skills count only when the character uses them.
/// </summary>
/// <remarks>
/// A point of the score is about a point of life. The weights: a level of a used skill is what the needs say (its percents
/// of damage, each a percent of their life); a percent of faster cast rate 1.5 for a caster; resistance below the cap what the needs say
/// (<see cref="GearNeeds.Resist"/>; 1.2 a point where nothing is known of the monsters, poison 0.6) and 0.05 above it; defence what the needs say (<see cref="GearNeeds.Defense"/>).
/// </remarks>
public static class GearValue
{
    /// <summary>The resistance cap without items that raise it.</summary>
    public const int ResistCap = 75;

    /// <summary>Resistance a point below the cap (fire, cold, lightning), in life points.</summary>
    public const double ResistPoint = 1.2;

    /// <summary>The resistance penalty of a difficulty: Normal 0, Nightmare 40, Hell 100.</summary>
    public static int ResistPenalty(Difficulty difficulty) => difficulty switch
    {
        Difficulty.Nightmare => 40,
        Difficulty.Hell => 100,
        _ => 0,
    };

    /// <summary>The most any resistance can be raised to.</summary>
    public const int HighestResistCap = 95;

    /// <summary>
    /// The resistance the character screen shows: the stat <paramref name="total"/> less the difficulty's penalty, at most
    /// the cap of 75 and what items add to it (<paramref name="capRaised"/>), 95 at most.
    /// </summary>
    public static int ShownResist(int total, int capRaised, Difficulty difficulty) =>
        Math.Min(total - ResistPenalty(difficulty), Math.Min(ResistCap + capRaised, HighestResistCap));

    /// <summary>The value of a set of worn items together (resistances capped over the whole set).</summary>
    public static double Of(IEnumerable<Item> worn, GearNeeds needs) => Of(worn, needs, i => WithoutTotals(i, needs));

    /// <summary>
    /// The value of a set of worn items together, each item's own part given by <paramref name="own"/>: for a caller that weighs
    /// many sets of mostly the same items and keeps what <see cref="WithoutTotals"/> said of them.
    /// </summary>
    public static double Of(IEnumerable<Item> worn, GearNeeds needs, Func<Item, double> own)
    {
        var items = worn.ToList();
        var value = items.Sum(own);
        return value + Whole(items.Aggregate(default(GearTotals), (all, i) => all + GearTotals.Of(i)), needs);
    }

    /// <summary>
    /// What the totals of an outfit are worth: the resistances up to the cap, after the difficulty's penalty, and the rates by
    /// the last step each reaches (<see cref="Breakpoints"/>): the percent that takes a frame off is worth all before it, one
    /// more is worth nothing; the defence by the blows it makes miss.
    /// </summary>
    public static double Whole(GearTotals totals, GearNeeds needs)
    {
        ArgumentNullException.ThrowIfNull(needs);
        return Resistances(totals, needs) + needs.Defense.Of(totals.Defense) + AttackSpeed(totals.Attack, needs) + Rates(new GearTotals(0, 0, 0, 0, Breakpoints.Reached(RateKind.Cast, needs.Class, totals.Cast),
            Breakpoints.Reached(RateKind.HitRecovery, needs.Class, totals.HitRecovery), Breakpoints.Reached(RateKind.Block, needs.Class, totals.Block), 0), needs, stepped: true);
    }

    /// <summary>As <see cref="Whole"/> with every percent of a rate counted, step or none: never less than it.</summary>
    public static double Smooth(GearTotals totals, GearNeeds needs)
    {
        ArgumentNullException.ThrowIfNull(needs);
        return Resistances(totals, needs) + needs.Defense.Of(totals.Defense) + AttackSpeed(totals.Attack, needs) + Rates(totals, needs);
    }

    /// <summary>The most the totals (none below 0) can add to <see cref="Smooth"/>'s worth of any others: each resistance below its cap.</summary>
    public static double AtMost(GearTotals totals, GearNeeds needs)
    {
        ArgumentNullException.ThrowIfNull(needs);
        var worth = needs.Resist;
        return totals.Fire * worth.Fire + totals.Cold * worth.Cold + totals.Lightning * worth.Lightning + totals.Poison * worth.Poison + Rates(totals, needs)
            + (needs.Caster ? 0 : totals.Attack * AttackSpeedPoint) + totals.Defense * needs.Defense.Steepest;
    }

    private static double Resistances(GearTotals totals, GearNeeds needs)
    {
        var start = needs.BaseResist - ResistPenalty(needs.Difficulty);
        var worth = needs.Resist;
        return Resist(totals.Fire, start, worth.Fire) + Resist(totals.Cold, start, worth.Cold) + Resist(totals.Lightning, start, worth.Lightning)
               + Resist(totals.Poison, start, worth.Poison);
    }

    // A fighter's swings by the game's own curve: 120 × speed / (120 + speed) percent faster. (Its steps hang on the weapon's
    // speed and the swing's length for each class and weapon, which the tables read here do not hold: counted without them.)
    private static double AttackSpeed(int percent, GearNeeds needs) =>
        needs.Caster ? 0 : percent <= 0 ? percent * AttackSpeedPoint : percent * 120.0 / (percent + 120) * AttackSpeedPoint;

    private const double AttackSpeedPoint = 0.8;

    // (Stepped: the totals are the steps reached, and a caster's cast rate is worth the casts a second it gains; else every
    // percent at the most a percent of it is worth on a step, so Smooth is never below Whole and AtMost bounds it.)
    private static double Rates(GearTotals totals, GearNeeds needs, bool stepped = false) =>
        (needs.Caster ? stepped ? CastSpeed(needs.Class, totals.Cast) : totals.Cast * CastSlope(needs.Class) : totals.Cast * 0.2)
        + totals.HitRecovery * (needs.Caster ? 0.6 : 0.4) + totals.Block * 0.2;

    // What a percent more casts a second is worth to a caster.
    // A breakpoint is worth the casts it adds, frame by frame (Breakpoints, the same frames as MainPlayer.CastingFrames):
    // a Sorceress's 20% (13 frames to 11) adds 18% more casts, their 63% (to 9) 44%. 2.1 a percent keeps them
    // 63%, the guides' aim ("Aim for the 63 or 105% FCR Breakpoint": maxroll.gg's Meteor Sorceress; "Prioritize reaching the
    // Breakpoints at 37% and 63%": its levelling guide), at what it was worth before (1.5 a percent of the rate), and makes
    // the first steps, which a lone runeword or a pair of gloves gives, worth more than their percent: one lost for 45
    // resistance points (a Peace for their Stealth, live run of 16 December, 17:35, "the outfit +11") costs more than before.
    private const double CastSpeedPercent = 2.1;

    private static double CastSpeed(CharacterClass characterClass, int percent) =>
        CastSpeedPercent * 100 * ((double)Breakpoints.Frames(RateKind.Cast, characterClass, 0) / Breakpoints.Frames(RateKind.Cast, characterClass, percent) - 1);

    // The most a percent of cast rate is worth on any step of the class's: Smooth's and AtMost's rate.
    private static double CastSlope(CharacterClass characterClass) => CastSlopes[Math.Clamp((int)characterClass, 0, CastSlopes.Length - 1)];

    private static readonly ImmutableArray<double> CastSlopes =
    [
        .. Enumerable.Range(0, Enum.GetValues<CharacterClass>().Max(c => (int)c) + 1)
            .Select(c => Breakpoints.Steps(RateKind.Cast, (CharacterClass)c).Select(step => CastSpeed((CharacterClass)c, step) / step).DefaultIfEmpty(0).Max()),
    ];

    /// <summary>
    /// What wearing <paramref name="item"/> instead of <paramref name="replaced"/> (none: into an empty slot) adds to the
    /// set <paramref name="worn"/>; negative when the set gets worse. Items in <paramref name="alsoRemoved"/> come off too
    /// (a shield, for a two-handed weapon).
    /// </summary>
    public static double Gain(Item item, IReadOnlyCollection<Item> worn, GearNeeds needs, Item? replaced = null,
        IEnumerable<Item>? alsoRemoved = null)
    {
        var off = new HashSet<UnitId>((alsoRemoved ?? []).Select(i => i.Id));
        if (replaced is not null)
            off.Add(replaced.Id);
        var after = worn.Where(i => !off.Contains(i.Id)).Append(item);
        return Of(after, needs) - Of(worn, needs);
    }

    /// <summary>The value of one item alone (resistances counted as though nothing else were worn).</summary>
    public static double Alone(Item item, GearNeeds needs) => Of([item], needs);

    // Resistance over the set: full value up to the cap, little beyond it.
    private static double Resist(int given, int start, double perPoint)
    {
        var total = start + given;
        var below = Math.Clamp(total, -100, ResistCap) - Math.Clamp(start, -100, ResistCap);
        var above = Math.Max(0, total - ResistCap) - Math.Max(0, start - ResistCap);
        return below * perPoint + above * 0.05;
    }

    /// <summary>The value of all an item gives but what counts over the whole set (<see cref="GearTotals"/>: resistances, rates, defence).</summary>
    public static double WithoutTotals(Item item, GearNeeds needs)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(needs);
        double Stat(StatId id) => item.GetStat(id) ?? 0;
        var caster = needs.Caster;
        var score = 0.0;

        // Skills, as worth as the levels of the used skills they add.
        var usedSkills = needs.Skills.Values.Sum();
        score += Stat(StatId.AllSkills) * usedSkills;
        score += item.Stats.Where(s => s.Id == StatId.AddClassSkills && s.Layer == (ushort)needs.Class).Sum(s => s.Value) * usedSkills;
        score += item.Stats.Where(s => s.Id == StatId.AddSkillTab).Sum(s => s.Value * needs.SkillTabs.GetValueOrDefault(s.Layer));
        score += item.Stats.Where(s => s.Id == StatId.SingleSkill).Sum(s => s.Value * needs.Skills.GetValueOrDefault((SkillId)s.Layer));
        if (needs.SpellElement is { } element)
        {
            // "+1 to Fire Skills" (item_elemskill) is a level of every fire skill used.
            if (element == Element.Fire)
                score += item.Stats.Where(s => s.Id == StatId.FireSkills).Sum(s => s.Value) * needs.ElementSkills;
            (StatId Mastery, StatId Pierce)? boosts = element switch
            {
                Element.Fire => (StatId.FireSkillDamage, StatId.EnemyFireResist),
                Element.Cold => (StatId.ColdSkillDamage, StatId.EnemyColdResist),
                Element.Lightning => (StatId.LightningSkillDamage, StatId.EnemyLightningResist),
                Element.Poison => (StatId.PoisonSkillDamage, StatId.EnemyPoisonResist),
                _ => null,
            };
            if (boosts is var (mastery, pierce))
                score += Stat(mastery) * needs.ElementDamagePercent + Math.Abs(Stat(pierce)) * needs.ElementPiercePercent;
        }

        // Life and mana: points (items keep them whole; the character's own stat is in 1/256 points).
        double Points(StatId id) => Math.Abs(Stat(id)) >= 2048 ? Stat(id) / 256 : Stat(id);
        score += Points(StatId.MaxLife) + Points(StatId.MaxMana) * (caster ? 0.8 : 0.3);
        score += Stat(StatId.Vitality) * needs.LifePerVitality + Stat(StatId.Energy) * needs.ManaPerEnergy * (caster ? 0.8 : 0.3);
        // Strength and dexterity only meet requirements for a caster.
        score += (Stat(StatId.Strength) + Stat(StatId.Dexterity)) * (caster ? 0.4 : 1.5);
        score += Stat(StatId.LifePerLevel) / 8.0 * 30 + Stat(StatId.ManaPerLevel) / 8.0 * 30 * (caster ? 0.8 : 0.3);
        score += Stat(StatId.MaxLifePercent) * 3 + Stat(StatId.MaxManaPercent) * (caster ? 2 : 0.5);
        score += Stat(StatId.ManaRecoveryBonus) * (caster ? 0.3 : 0.1);
        score += Stat(StatId.FasterRunWalk) * 0.5;
        score += Stat(StatId.ChanceToBlock) * (caster ? 0.5 : 0.8);
        score += Stat(StatId.ManaAfterKill) * (caster ? 1.5 : 0.5) + Stat(StatId.LifeAfterEachKill);
        score += Stat(StatId.MagicFind) * 0.3 + Stat(StatId.GoldFind) * 0.05;
        score += Stat(StatId.LifeSteal) * (needs.LifeStealWorth ?? (caster ? 0.2 : 2)) + Stat(StatId.ManaSteal) * (caster ? 0.2 : 2);
        score += Stat(StatId.NormalDamageReduction) * 1.5 + Stat(StatId.MagicDamageReduction) * 1.5 + Stat(StatId.DamageReduced) * 3;
        score += Stat(StatId.CannotBeFrozen) > 0 ? 25 : 0;

        // Weapon damage: a fighter's living; a caster's hardly.
        if (item.Info is { } info)
            score += WeaponDamage(item, needs, oneHand: !info.IsTwoHanded) + Stat(StatId.AttackRating) * (caster ? 0 : 0.05);

        return score;
    }
    /// <summary>The worth of a weapon's damage swung with one hand or with both (a Claymore in a Barbarian's one hand hits for less).</summary>
    public static double WeaponDamage(Item item, GearNeeds needs, bool oneHand)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(needs);
        if (item.Info is not { } info)
            return 0;
        // (The damage it does, not its kind's: the game folds what enhances it into the item's own damage. By the kind's alone a Bill at 51 to 161 counted as any Bill at 14 to 53.)
        double Of(StatId id, int plain) => plain > 0 ? Math.Max(item.GetStat(id) ?? 0, plain) : plain;
        var damage = oneHand ? (Of(StatId.MinDamage, info.MinDamage) + Of(StatId.MaxDamage, info.MaxDamage)) / 2
            : (Of(StatId.TwoHandedMinDamage, info.TwoHandedMinDamage) + Of(StatId.TwoHandedMaxDamage, info.TwoHandedMaxDamage)) / 2;
        damage *= 1 + (item.GetStat(StatId.EnhancedDamage) ?? 0) / 100.0;
        // (Each blow lands it by its chance. An Obedience's 40 % counted for nothing, and the guard who had one was to give it up for an Honor in a War Pike,
        // of plain damage: run4546 21:07:07, 30 December 2026. https://maxroll.gg/d2/resources/attack-modifiers.)
        if (damage > 0 || needs.WeaponDamageLife <= 0)
            damage += (item.GetStat(StatId.CrushingBlow) ?? 0) / 100.0 * needs.CrushedLife;
        // (Two points a point of damage made 50 points of resistances worth more than a Barbarian's Flail, and they swung a
        // dagger, The Diggler, at 4 to 13 damage; monsters of the Arcane Sanctuary and the Tombs lost nothing in 12 swings,
        // run3683 and run3684, 20 December 2026.)
        // (Before the caster's: a build that lives on mana later may swing its weapon now, a Paladin with Sacrifice before their hammers.)
        return needs.WeaponDamageLife > 0 && needs.AttacksWith?.Invoke(item) == false ? damage * 0.1
            : needs.WeaponDamageLife > 0 ? needs.WeaponDamageLife * Math.Log(Math.Max(1, (needs.AttackDamage + damage) / Math.Max(1, needs.AttackDamage)))
            : needs.Caster ? damage * 0.1
            : damage * 2;
    }
}
