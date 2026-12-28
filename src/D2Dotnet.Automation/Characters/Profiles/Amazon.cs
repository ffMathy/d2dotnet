using D2Dotnet.Game;

namespace D2Dotnet.Automation.Characters;

// The Amazon's build (Profiles.cs tells where the tables came from).
public static partial class Profiles
{
    /// <summary>
    /// A Javazon, levelled as the guides have it (section 6.2's row, from Maxroll's Amazon leveling guide, read 2026-12-11):
    /// Fire Arrow from 2 (with a bow when the character finds one), Poison Javelin at 6 to 10 thrown from their javelins, Exploding
    /// Arrow with a bow from 12 to 31; at 38 in Nightmare (where fire immunes stop the arrows) the Den of Evil's reset into
    /// Lightning Fury and Charged Strike with Pierce and the dodges, thrown from javelins with a shield, then Lightning Fury,
    /// Charged Strike, Lightning Bolt and Power Strike maxed. A Wand of Lower Resistance on the weapon swap from Nightmare
    /// and level 30, cast at a monster their element does not hurt; else it is left to the mercenary. Proven live: Sereth played every quest of
    /// Normal with it, Baal killed by level 35 (21 December 2026).
    /// </summary>
    /// <remarks>
    /// (Stage 47 of the architecture's migration. Departures from the guide, and why: the attack table is today's list shape by
    /// phase (the table takes the strongest the character has 4 points in, or as many as the best has, of those their weapon casts), so
    /// before Exploding Arrow their javelins throw Poison Javelin and a bow shoots Fire Arrow; the weapon the character wants is the one
    /// their first attack with points is cast with (GearEvaluator.WeaponsWanted: a bow for Fire Arrow at 2 to 5 and Exploding
    /// Arrow, javelins for Poison Javelin and Lightning Fury, each once it is an attack the character plays: 4 points, or as many as the
    /// one the character has most in), so a found bow replaces the javelins at 2 and javelins come back once Poison Javelin is played,
    /// only when found or bought; Charged Strike is struck at what stands within reach
    /// (SkillTable.Strikes), at a boss a few steps farther off too, and no boss is walked up to from afar for it, as the guide has it; Multiple Shot, Dodge, Avoid and Evade are in the plan as the guide's, not
    /// cast (the dodges are passive); the Dexterity "for 50% block" has no form (no block chance is read), so it is a target
    /// for a shield of about 40% block at 38 and after (15 + 2.5 a level); the mercenary is today's Act 2 Might from Greiz,
    /// without the guide's Pike from Halbu (no role buys them a weapon).)
    /// </remarks>
    public static CharacterProfile Javazon { get; } = new()
    {
        Class = CharacterClass.Amazon,
        Build = "Javazon",
        // From afar, with a clear line, as the Fire Sorceress (RangedPositioning); a swing only without a castable skill.
        Style = new CombatStyle(CombatKind.Ranged, CastRange: 20, MissileHalfWidth: 0.75, MeleeIsFallback: true),
        // Before Exploding Arrow: Poison Javelin from their javelins (its cloud for packs), Fire Arrow from a bow, Magic Arrow
        // (a bow, no mana) before them.
        Skills = new SkillTable([SkillId.PoisonJavelin, SkillId.FireArrow, SkillId.MagicArrow]),
        Phases =
        [
            // From their first point in Exploding Arrow (12): a bow, the arrow that bursts where it hits.
            new CombatPhase(SkillId.ExplodingArrow, new CombatStyle(CombatKind.Ranged, CastRange: 20, MissileHalfWidth: 0.75, MeleeIsFallback: true),
                new SkillTable([SkillId.ExplodingArrow, SkillId.FireArrow, SkillId.MagicArrow])),
            // From the respec (Lightning Fury, 38): javelins, the bolts that split at every monster hit.
            new CombatPhase(SkillId.LightningFury, new CombatStyle(CombatKind.Ranged, CastRange: 20, MissileHalfWidth: 0.75, MeleeIsFallback: true),
                // Lightning Fury for packs, Charged Strike for one alone within reach, which uses up no javelin (skills.txt's decquant): Maxroll's
                // Lightning Fury guide, "finish off any stragglers with Charged Strike" (read 2026-12-26).
                new SkillTable([SkillId.LightningFury]) { Strikes = [SkillId.ChargedStrike] }),
        ],
        Plan = new BuildPlan(
            // Strength as the gear asks (20 is their start); Dexterity to 28 and Strength to 27 with the points of 12 and 13
            // (the guide's 3 and 2 at 12, 5 at 13), Energy to 30 with those of 14 to 16 (the guide's, for the arrows'
            // mana); the rest Vitality.
            Stats:
            [
                new StatTarget(StatId.Strength, 20), new StatTarget(StatId.Dexterity, 28) { FromLevel = 12 },
                new StatTarget(StatId.Strength, 27) { FromLevel = 12 }, new StatTarget(StatId.Energy, 30) { FromLevel = 14 },
            ],
            RestOfTheStats: StatId.Vitality,
            // Fire Arrow from 2 to 5, Magic Arrow with the Den of Evil's point, Poison Javelin from 6 to 10, Multiple Shot at
            // 11, Exploding Arrow from 12 (a point a level to 31; the quests' points, which it cannot take yet, go on to
            // Fire Arrow, as the guide's Radament and Izual), then Fire Arrow.
            Skills:
            [
                new(SkillId.FireArrow, 4), new(SkillId.MagicArrow, 1), new(SkillId.PoisonJavelin, 5), new(SkillId.MultipleShot, 1),
                new(SkillId.ExplodingArrow, 20), new(SkillId.FireArrow, 20),
            ])
        {
            // At 38 in Nightmare (Act 4's fire immunes): the Den of Evil's reset.
            Respec = new RespecTrigger(QuestId.Act1DenOfEvil, Stat: null, Above: 0) { AtLevel = 38, OnlyOn = Difficulty.Nightmare },
            AfterRespec = new BuildPlan(
                // Strength 50 (their shield and javelins) and Dexterity 110 at the respec (about 50% block with a 40% shield),
                // then 125 from 44, 140 from 50 and 165 from 60 (15 + 2.5 a level); Strength then as the gear asks (the
                // Hammerdin's ramps); the rest Vitality.
                Stats:
                [
                    new StatTarget(StatId.Strength, 50), new StatTarget(StatId.Dexterity, 110),
                    new StatTarget(StatId.Dexterity, 125) { FromLevel = 44 }, new StatTarget(StatId.Dexterity, 140) { FromLevel = 50 },
                    new StatTarget(StatId.Dexterity, 165) { FromLevel = 60 },
                ],
                RestOfTheStats: StatId.Vitality,
                // At 38: Lightning Fury 9 (its most at 38; Poison Javelin, Lightning Bolt and Plague Javelin on the way),
                // Pierce 5 (Critical Strike and Penetrate on the way), Dodge, Avoid and Evade 1, the rest into Charged Strike
                // (19 with the guide's points; Jab and Power Strike on the way); then Lightning Fury, Charged Strike,
                // Lightning Bolt and Power Strike maxed.
                Skills:
                [
                    new(SkillId.LightningFury, 9), new(SkillId.Pierce, 5), new(SkillId.Dodge, 1), new(SkillId.Avoid, 1), new(SkillId.Evade, 1),
                    new(SkillId.ChargedStrike, 19),
                    new(SkillId.LightningFury, 20), new(SkillId.ChargedStrike, 20), new(SkillId.LightningBolt, 20), new(SkillId.PowerStrike, 20),
                    // Then Lightning Strike, the last synergy of both (skills.txt).
                    new(SkillId.LightningStrike, 20),
                ])
            {
                // The Strength their gear asks at their stage of the game: the Sorceress's ramps from 50 (a Spirit Monarch's 156
                // at the end).
                StrengthGoal =
                [
                    new StrengthRamp(Difficulty.Nightmare, 50, 90, 38, 65),
                    new StrengthRamp(Difficulty.Hell, 90, 156, 65, 80),
                ],
                GearStrengthCap = 156,
            },
        },
        // A monster their element does not hurt (a fire immune to their arrows, a lightning immune to their javelins): Lower
        // Resist from the wand on their weapon swap (from Nightmare and 30), else left to the mercenary.
        Immunity = new ImmunityFallback(Curses: [SkillId.LowerResist], Mercenary: true),
        // The Act 2 Might mercenary (offensive), as today's KindFor gave an Amazon.
        Mercenary = new MercenaryPlan(MercenaryKind.Act2Offensive, MercenaryKind.Act2Offensive, MercenaryKind.Act2Offensive, AreaId.LutGholein),
        // Every attack of theirs costs mana: healing in the first two columns, mana in the last two.
        Belt = new BeltLayout(HealingColumns: 2, ManaColumns: 2, RejuvenationColumns: 0),
        UsesMana = true,
        // Their own runewords, from the guides (read 2026-12-16): Maxroll's Amazon leveling guide (Stealth, Lore, Rhyme; Peace
        // "for boss fights"; Ancients' Pledge, Hustle, Temper and Ground as options); itemd2r.com's Javazon guide (Spirit on a
        // shield or sword). Picked before what the scoring alone likes (GearEvaluator.GuidePick).
        GuideRunewords = ["Stealth", "Lore", "Rhyme", "Peace", "Ancients' Pledge", "Hustle", "Spirit", "Temper", "Ground"],
        // (GearEvaluator.NeedsOf's numbers for an Amazon: 2 life a point of Vitality, 1.5 mana a point of Energy.)
        LifePerVitality = 2,
        ManaPerEnergy = 1.5,
        // No Teleport: no mana kept for one.
        MobilityManaReserve = [],
    };
}
