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

    /// <summary>True for a caster: cast rate and mana count, weapon damage and attack rating hardly.</summary>
    public bool Caster { get; init; }

    /// <summary>The difficulty: its resistance penalty (Nightmare −40, Hell −100) counts against the gear's resistances.</summary>
    public Difficulty Difficulty { get; init; } = Difficulty.Normal;

    /// <summary>Life per point of vitality (a Sorceress 2), and mana per point of energy (a Sorceress 2).</summary>
    public double LifePerVitality { get; init; } = 2;

    /// <inheritdoc cref="LifePerVitality"/>
    public double ManaPerEnergy { get; init; } = 2;

    /// <summary>Resistances the character has without gear (from skills or quests), added to the gear's.</summary>
    public int BaseResist { get; init; }
}

/// <summary>
/// How good gear is for a character, as a number to compare: a whole set of worn items is valued together, so
/// resistances count up to the cap (75%, after the difficulty's penalty) and no further, and an item is better than
/// another when the set with it is worth more (<see cref="Gain"/>). Skills count only when the character uses them.
/// </summary>
/// <remarks>
/// A point of the score is about a point of life. The weights: a level of a used skill is what the needs say (its percents
/// of damage, each a percent of her life); a percent of faster cast rate 1.5 for a caster; resistance 1.2 a point below the cap (fire,
/// cold, lightning; poison 0.6) and 0.05 above it.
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
    public static double Of(IEnumerable<Item> worn, GearNeeds needs) => Of(worn, needs, i => WithoutResistances(i, needs));

    /// <summary>
    /// The value of a set of worn items together, each item's own part given by <paramref name="own"/>: for a caller that weighs
    /// many sets of mostly the same items and keeps what <see cref="WithoutResistances"/> said of them.
    /// </summary>
    public static double Of(IEnumerable<Item> worn, GearNeeds needs, Func<Item, double> own)
    {
        var items = worn.ToList();
        var value = items.Sum(own);
        var penalty = ResistPenalty(needs.Difficulty);
        value += Resist(items, StatId.FireResist, needs.BaseResist - penalty, ResistPoint);
        value += Resist(items, StatId.ColdResist, needs.BaseResist - penalty, ResistPoint);
        value += Resist(items, StatId.LightningResist, needs.BaseResist - penalty, ResistPoint);
        value += Resist(items, StatId.PoisonResist, needs.BaseResist - penalty, ResistPoint / 2);
        return value;
    }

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
    private static double Resist(List<Item> items, StatId stat, int start, double perPoint)
    {
        var total = start + items.Sum(i => i.GetStat(stat) ?? 0);
        var below = Math.Clamp(total, -100, ResistCap) - Math.Clamp(start, -100, ResistCap);
        var above = Math.Max(0, total - ResistCap) - Math.Max(0, start - ResistCap);
        return below * perPoint + above * 0.05;
    }

    /// <summary>The value of all an item gives but its resistances, which count over the whole set.</summary>
    public static double WithoutResistances(Item item, GearNeeds needs)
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

        score += Stat(StatId.FasterCastRate) * (caster ? 1.5 : 0.2);
        // Life and mana: points (items keep them whole; the character's own stat is in 1/256 points).
        double Points(StatId id) => Math.Abs(Stat(id)) >= 2048 ? Stat(id) / 256 : Stat(id);
        score += Points(StatId.MaxLife) + Points(StatId.MaxMana) * (caster ? 0.8 : 0.3);
        score += Stat(StatId.Vitality) * needs.LifePerVitality + Stat(StatId.Energy) * needs.ManaPerEnergy * (caster ? 0.8 : 0.3);
        // Strength and dexterity only meet requirements for a caster.
        score += (Stat(StatId.Strength) + Stat(StatId.Dexterity)) * (caster ? 0.4 : 1.5);
        score += Stat(StatId.LifePerLevel) / 8.0 * 30 + Stat(StatId.ManaPerLevel) / 8.0 * 30 * (caster ? 0.8 : 0.3);
        score += Stat(StatId.MaxLifePercent) * 3 + Stat(StatId.MaxManaPercent) * (caster ? 2 : 0.5);
        score += Stat(StatId.ManaRecoveryBonus) * (caster ? 0.3 : 0.1);
        score += Stat(StatId.FasterRunWalk) * 0.5 + Stat(StatId.FasterHitRecovery) * (caster ? 0.6 : 0.4);
        score += Stat(StatId.FasterBlockRate) * 0.2 + Stat(StatId.ChanceToBlock) * (caster ? 0.5 : 0.8);
        score += Stat(StatId.ManaAfterKill) * (caster ? 1.5 : 0.5) + Stat(StatId.LifeAfterEachKill);
        score += Stat(StatId.MagicFind) * 0.3 + Stat(StatId.GoldFind) * 0.05;
        score += (Stat(StatId.LifeSteal) + Stat(StatId.ManaSteal)) * (caster ? 0.2 : 2);
        score += Stat(StatId.NormalDamageReduction) * 1.5 + Stat(StatId.MagicDamageReduction) * 1.5 + Stat(StatId.DamageReduced) * 3;
        score += Stat(StatId.CannotBeFrozen) > 0 ? 25 : 0;

        // Defense: the item's own (its stat holds base and bonus), a caster's worth little.
        score += Stat(StatId.Defense) * (caster ? 0.08 : 0.25);

        // Weapon damage: a fighter's living; a caster's hardly.
        if (item.Info is { } info)
        {
            var damage = info.IsTwoHanded ? (info.TwoHandedMinDamage + info.TwoHandedMaxDamage) / 2.0 : (info.MinDamage + info.MaxDamage) / 2.0;
            damage *= 1 + Stat(StatId.EnhancedDamage) / 100;
            score += damage * (caster ? 0.1 : 2);
            score += Stat(StatId.AttackRating) * (caster ? 0 : 0.05);
        }

        return score;
    }
}
