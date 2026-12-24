using D2Dotnet.Game;

namespace D2Dotnet.Automation.Characters;

// The Warlock's build (Profiles.cs tells where the tables came from).
public static partial class Profiles
{
    /// <summary>
    /// An Abyss Warlock, levelled as the guides have it (section 6.2's row, from Maxroll's Abyss Warlock leveling guide, as
    /// research.json has it, its skills checked against the installed game's skills.txt): Miasma Bolt from 2 to 11 (the Den
    /// of Evil's point too), Miasma Chains from 12 to 15, Sigil: Lethargy with Radament's point, Levitate, Echoing Strike and
    /// Blade Warp at 16, 17 and 18, Miasma Chains again from 19 (Izual's two too), Enhanced Entropy at 24, Miasma Chains to
    /// 20, Abyss from 30; at 40 in Nightmare the Den of Evil's reset into Miasma Chains 20, Abyss 10, a point in each demon
    /// and sigil, then Abyss and Miasma Bolt maxed. Miasma Bolt thrown from afar, Miasma Chains from its first point, Abyss
    /// from its; Blade Warp their blink from 18 (<see cref="Movement.BladeWarpMobility"/>); after the respec their best demon kept
    /// up beside them (the Defiler, else the Tainted, else the Goatman); a magic immune left to the mercenary.
    /// Proven live: Velmora played every quest of
    /// Normal with it, Baal killed by level 31 (19 December 2026).
    /// </summary>
    /// <remarks>
    /// (Stage 50 of the architecture's migration. Departures from the guide, and why: the guide's Miasma Bolt "for bosses" has no
    /// form (one table a phase, no boss skill), so the strongest the character has the points for is cast at every monster, a boss's
    /// too, Abyss once it has 4 points (the table's rule), Miasma Chains before; Abyss has a cooldown (skills.txt's 30
    /// frames), so it is cast once, not in a burst, and Miasma Chains or Miasma Bolt meanwhile (SkillTableAttack's
    /// cooldowns); the respec is asked at 40 in Nightmare, not "after all Nightmare quests" (the trigger has no quest of its
    /// own; 40 is where the guide's Nightmare ends); the demons share one place (skills.txt's pettype "demon", petmax 1 with
    /// Demonic Mastery's one point), so one is kept up, the best the character has points in (SummonSpec.OrElse), not three; the
    /// guide's Consume of the Defiler before a boss, the sigils (Lethargy for control, Death under a pack at Baal) and Bind
    /// Demon are in the plan but not cast (no role consumes a summon, casts a sigil or binds a monster yet); Echoing Strike
    /// and Levitate are points on the way to Blade Warp, not cast; Blade Warp crosses no hidden wall here (unproven), so the
    /// moat and the hidden walls are Teleport's; the cast ranges are a Fire Ball's 20 (Miasma Bolt flies 50 frames at 20 as
    /// a Fire Ball does; the chains seek monsters round the target; Abyss is cast at a spot), unproven live; no Staff of
    /// Teleportation from Ormus at 20 to 23 (no role buys a weapon for a skill); the Strength after the respec is the guide's
    /// 48 and their gear's, with no ramp to a Monarch's (them off-hand is a grimoire, not a shield); the life and mana a point of
    /// Vitality and Energy gives stay GearEvaluator.NeedsOf's (the guides' 3 life and 2 mana would move their gear's scores,
    /// as the Assassin kept theirs).)
    /// </remarks>
    public static CharacterProfile AbyssWarlock { get; } = new()
    {
        Class = CharacterClass.Warlock,
        Build = "Abyss Warlock",
        // Miasma Bolt thrown from afar, with a clear line (RangedPositioning); their dagger only without a castable skill.
        Style = new CombatStyle(CombatKind.Ranged, CastRange: 20, MissileHalfWidth: 0.75, MeleeIsFallback: true),
        // Miasma Bolt (a bolt of magic that leaves a cloud where it hits).
        Skills = new SkillTable([SkillId.MiasmaBolt]),
        Phases =
        [
            // From their first point in Miasma Chains (12): bolts that leap from monster to monster, Miasma Bolt behind them
            // (the cheapest for a weak monster).
            new CombatPhase(SkillId.MiasmaChains, new CombatStyle(CombatKind.Ranged, CastRange: 20, MissileHalfWidth: 0.75, MeleeIsFallback: true),
                new SkillTable([SkillId.MiasmaChains, SkillId.MiasmaBolt])),
            // From their first point in Abyss (30): a rift at the target that pulls the pack in and bursts, once it has its
            // points; Miasma Chains and Miasma Bolt while it cools down.
            new CombatPhase(SkillId.Abyss, new CombatStyle(CombatKind.Ranged, CastRange: 20, MissileHalfWidth: 0.75, MeleeIsFallback: true),
                new SkillTable([SkillId.Abyss, SkillId.MiasmaChains, SkillId.MiasmaBolt])),
        ],
        // Their best demon (the Defiler, else the Tainted, else the Goatman: they share one place) kept beside them, from the
        // respec's points.
        Summons =
        [
            new SummonSpec(SkillId.SummonDefiler)
            {
                OrElse = [SkillId.SummonTainted, SkillId.SummonGoatman],
                Units = [MonsterId.WarlockDefiler, MonsterId.WarlockTainted, MonsterId.WarlockGoatman],
            },
        ],
        Plan = new BuildPlan(
            // Dexterity to 25 with the points of 6, Strength to 25 with those of 7 and 8 and to 48 from 19 (19 to 21, Lam
            // Esen's five, 3 of 22's); the rest Vitality (2 to 5, 9 to 18, from 22).
            Stats:
            [
                new StatTarget(StatId.Strength, 15), new StatTarget(StatId.Dexterity, 25) { FromLevel = 6 },
                new StatTarget(StatId.Strength, 25) { FromLevel = 7 }, new StatTarget(StatId.Strength, 48) { FromLevel = 19 },
            ],
            RestOfTheStats: StatId.Vitality,
            // Miasma Bolt from 2 to 11 (the Den of Evil's point with it), Miasma Chains from 12 to 15, Sigil: Lethargy with
            // Radament's point, Levitate at 16, Echoing Strike at 17, Blade Warp at 18, Miasma Chains to 11 (19 to 23 and
            // Izual's two), Enhanced Entropy at 24, Miasma Chains to 17 (25 to 29 and Nightmare's Den of Evil), Abyss at 30,
            // Miasma Chains to 20, then Abyss (Nightmare's Radament and Izual too).
            Skills:
            [
                new(SkillId.MiasmaBolt, 11), new(SkillId.MiasmaChains, 4), new(SkillId.SigilLethargy, 1), new(SkillId.Levitate, 1),
                new(SkillId.EchoingStrike, 1), new(SkillId.BladeWarp, 1), new(SkillId.MiasmaChains, 11), new(SkillId.EnhancedEntropy, 1),
                new(SkillId.MiasmaChains, 17), new(SkillId.Abyss, 1), new(SkillId.MiasmaChains, 20), new(SkillId.Abyss, 20),
            ])
        {
            // At 40 in Nightmare (the guide's "after all Nightmare quests, not earlier"): the Den of Evil's reset.
            Respec = new RespecTrigger(QuestId.Act1DenOfEvil, Stat: null, Above: 0) { AtLevel = 40, OnlyOn = Difficulty.Nightmare },
            AfterRespec = new BuildPlan(
                // Strength 48 and Dexterity 35 (the guide's, without gear), then as the gear asks; the rest Vitality.
                Stats: [new StatTarget(StatId.Strength, 48), new StatTarget(StatId.Dexterity, 35)],
                RestOfTheStats: StatId.Vitality,
                // At 40: Miasma Bolt 3, Miasma Chains 20, Enhanced Entropy 2, Abyss 10 (its most at 40 is 11), Levitate, Echoing
                // Strike and Blade Warp 1, a point in each demon (Summon Goatman, Demonic Mastery, Summon Tainted, Summon
                // Defiler, Blood Oath, Consume) and each sigil (Lethargy, Rancor, Death): the 47 points. Then Abyss (41 to 48,
                // Hell's Den of Evil and Radament), Miasma Bolt (49 to 62, Hell's Izual), Sigil: Death to 8 (63 to 69),
                // Enhanced Entropy to 8 (70 to 75), then both maxed.
                Skills:
                [
                    new(SkillId.MiasmaBolt, 3), new(SkillId.MiasmaChains, 20), new(SkillId.EnhancedEntropy, 2), new(SkillId.Abyss, 10),
                    new(SkillId.Levitate, 1), new(SkillId.EchoingStrike, 1), new(SkillId.BladeWarp, 1),
                    new(SkillId.SummonGoatman, 1), new(SkillId.DemonicMastery, 1), new(SkillId.SummonTainted, 1), new(SkillId.SummonDefiler, 1),
                    new(SkillId.BloodOath, 1), new(SkillId.Consume, 1),
                    new(SkillId.SigilLethargy, 1), new(SkillId.SigilRancor, 1), new(SkillId.SigilDeath, 1),
                    new(SkillId.Abyss, 20), new(SkillId.MiasmaBolt, 20), new(SkillId.SigilDeath, 8), new(SkillId.EnhancedEntropy, 8),
                    new(SkillId.SigilDeath, 20), new(SkillId.EnhancedEntropy, 20),
                ]),
        },
        // A magic immune (every attack of theirs is magic): left to the mercenary (the guide's "skip magic immunes").
        Immunity = new ImmunityFallback(Mercenary: true),
        // The Act 2 Might mercenary (offensive), as today's KindFor gave a Warlock and the guide's.
        Mercenary = new MercenaryPlan(MercenaryKind.Act2Offensive, MercenaryKind.Act2Offensive, MercenaryKind.Act2Offensive, AreaId.LutGholein),
        // A caster: healing in the first two columns, mana in the last two.
        Belt = new BeltLayout(HealingColumns: 2, ManaColumns: 2, RejuvenationColumns: 0),
        UsesMana = true,
        // Their own runewords, from the guides (read 2026-12-16; no Maxroll Warlock levelling guide yet): MMOGAH's Abyss Warlock
        // levelling guide (Stealth early), Icy Veins' and MTMMO's Warlock levelling pages (Leaf, Spirit). Picked before what the
        // scoring alone likes (GearEvaluator.GuidePick).
        GuideRunewords = ["Leaf", "Stealth", "Spirit"],
        // (Since patch 3.2 a grimoire only beside a two-handed weapon, no shield.)
        Hands = new HandRules { TwoHandersInOneHand = ["weap"], TwoHandersBy = SkillId.Levitate, BesideTwoHanders = ["grim"] },
        // (GearEvaluator.NeedsOf's numbers for a Warlock: 2 life a point of Vitality, 1.5 mana a point of Energy.)
        LifePerVitality = 2,
        ManaPerEnergy = 1.5,
        // A Blade Warp leaves the mana for one Miasma Chains and one Miasma Bolt (those the character has), as a Teleport leaves the
        // Sorceress's.
        MobilityManaReserve = [SkillId.MiasmaChains, SkillId.MiasmaBolt],
    };
}
