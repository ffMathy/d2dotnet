using D2Dotnet.Game;

namespace D2Dotnet.Automation.Characters;

// The Paladin's build (Profiles.cs tells where the tables came from).
public static partial class Profiles
{
    /// <summary>
    /// A Hammerdin, levelled as the guides have it (section 6.2's row, from Maxroll's Paladin leveling guide, read
    /// 2026-12-10): Might, Sacrifice, then Holy Fire and Zeal with Charge, swinging in melee; at 19 in Normal the Den of
    /// Evil's reset into Blessed Hammer with Concentration, Blessed Aim and Vigor, cast standing where the hammers spiral;
    /// Holy Shield from 24. Proven live: Aldren played every quest of
    /// Normal with it, Baal killed by level 31 (24 December 2026).
    /// </summary>
    /// <remarks>
    /// (Stage 44 of the architecture's migration. Departures from section 6.1's sketch, and why: the attack table is today's shape,
    /// a list strongest first (the hammers have no points before the respec, Zeal and Sacrifice none after it, so the list
    /// picks the right one), with the hammers' standing in a <see cref="CombatPhase"/> from their first point in Blessed
    /// Hammer; the auras are a list held on the right button, Zeal and the hammers
    /// cast from the left one (<see cref="CharacterProfile.OnLeft"/>), so the aura is up while they are; the character lives
    /// on mana after the respec (a hammer costs 5 or more), so <see cref="CharacterProfile.UsesMana"/> is true and the belt
    /// keeps two mana columns, not the sketch's false and 3/1; the plan's skill numbers at the respec are what level 19
    /// allows (a skill can have at most their level less its own, plus one), the rest into Blessed Aim, so the reset's points
    /// are spent at once; Charge is in the plan (Holy
    /// Shield needs it) but is not a way of moving yet, the character walks.)
    /// </remarks>
    public static CharacterProfile Hammerdin { get; } = new()
    {
        Class = CharacterClass.Paladin,
        Build = "Hammerdin",
        // Before the respec: in melee, swinging with Zeal (Sacrifice before it), at a reach of 3.
        Style = new CombatStyle(CombatKind.Melee, CastRange: 3, MissileHalfWidth: 0) { AttackRange = 3 },
        // (Zeal is their attack from its one point at 12, as the guide has it, not only once it has as many as Sacrifice's three.)
        Skills = new SkillTable([SkillId.Zeal, SkillId.Sacrifice]) { FromOnePoint = [SkillId.Zeal] },
        // After it (their first point in Blessed Hammer): standing where the hammers spiral round them onto the target
        // (HammerPositioning), the hammers first; the ranged tactics are off for a stationary build.
        Phases =
        [
            new CombatPhase(SkillId.BlessedHammer,
                new CombatStyle(CombatKind.Stationary, CastRange: 3, MissileHalfWidth: 0, MeleeIsFallback: true) { AttackRange = 3 },
                new SkillTable([SkillId.BlessedHammer, SkillId.Zeal, SkillId.Sacrifice])),
        ],
        // The aura held between attacks, the best the character has points in: Concentration after the respec, Holy Fire from 6,
        // Might before it.
        Auras = [SkillId.Concentration, SkillId.HolyFire, SkillId.Might],
        // On the way, from the respec's points in it: 7 to 50 % faster (skills.txt's velocitypercent).
        TravelAura = SkillId.Vigor,
        // After a fight, from its one point at 30: "weave Redemption in and out after killing a group of monsters if life or mana is needed"
        // (Maxroll's Blessed Hammer Paladin; PureDiablo's Hammerdin: one point, "a must"; both read 2 January 2027).
        RestAura = SkillId.Redemption,
        // Holy Shield from 24 (its level): defense, and a share of the hits blocked.
        Buffs = [new BuffSpec(SkillId.HolyShield, StateId.HolyShield, From: 24) { InFight = true }],
        Plan = new BuildPlan(
            // Strength as the gear asks (25 is their start), Energy to 25 with the points of levels 12 and 13 (Zeal's and
            // Charge's mana), the rest Vitality.
            Stats: [new StatTarget(StatId.Strength, 25), new StatTarget(StatId.Energy, 25) { FromLevel = 12 }],
            RestOfTheStats: StatId.Vitality,
            // Might at 2, Sacrifice from 3 (their attack until Zeal), Holy Fire from 6 to 9 (a skill takes one point a
            // level past its own), the points of 10 and 11 saved for Zeal and Charge at 12, then Holy Fire.
            Skills:
            [
                new(SkillId.Might, 1), new(SkillId.Sacrifice, 3), new(SkillId.HolyFire, 4),
                new(SkillId.Zeal, 1) { SavePoints = true }, new(SkillId.Charge, 1) { SavePoints = true },
                new(SkillId.HolyFire, 20),
            ])
        {
            // At 19 in Normal (before Mephisto, whom the leveling skills are too weak for): the Den of Evil's reset.
            Respec = new RespecTrigger(QuestId.Act1DenOfEvil, Stat: null, Above: 0) { AtLevel = 19, OnlyOn = Difficulty.Normal },
            AfterRespec = new BuildPlan(
                // 18 points of Strength at the respec (43), then as the gear asks; the rest Vitality.
                Stats: [new StatTarget(StatId.Strength, 43)],
                RestOfTheStats: StatId.Vitality,
                // At 19: Blessed Hammer and Concentration 2 (their most at 19), Charge 1 and Vigor 2 (the skills they
                // need come on the way), the rest into Blessed Aim (8 at most at 19, the hammers' synergy); Holy Shield at
                // 24 and Redemption at 30; then the hammers maxed, Vigor, Concentration and Blessed Aim after.
                Skills:
                [
                    new(SkillId.BlessedHammer, 2), new(SkillId.Concentration, 2), new(SkillId.Charge, 1), new(SkillId.Vigor, 2),
                    new(SkillId.BlessedAim, 8), new(SkillId.HolyShield, 1), new(SkillId.Redemption, 1),
                    new(SkillId.BlessedHammer, 20), new(SkillId.Vigor, 20), new(SkillId.Concentration, 20), new(SkillId.BlessedAim, 20),
                    // Then Resist Lightning (Maxroll's Blessed Hammer Paladin, read 28 December 2026).
                    new(SkillId.ResistLightning, 20),
                ])
            {
                // The Strength their gear asks at their stage of the game, to the 90 a Sacred Targe (86) is worn with: Maxroll's shield for
                // them, for its low needs (Blessed Hammer Paladin, read 2 January 2027). Gear worth more may still ask for more.
                StrengthGoal =
                [
                    new StrengthRamp(Difficulty.Normal, 43, 50, 19, 40),
                    new StrengthRamp(Difficulty.Nightmare, 50, 90, 40, 65),
                    new StrengthRamp(Difficulty.Hell, 90, 90, 65, 80),
                ],
                GearStrengthCap = 156,
                // "Maintain 75% Chance to Block with Holy Shield active" (the same guide). From Hell on: its starter's points go to Vitality.
                FullBlockFrom = Difficulty.Hell,
            },
        },
        // Magic immunes (the hammers' damage is magic) left to the mercenary.
        Immunity = new ImmunityFallback(Mercenary: true),
        // Act 2's guard with Defiance in Normal and Holy Freeze after: the character stands in the pack, and the cold slows its blows (Maxroll's
        // starter and standard builds; PureDiablo's Hammerdin has Defiance first too; read 2 January 2027). Their hammers are magic: Might gave them nothing.
        Mercenary = new MercenaryPlan(MercenaryKind.Act2Defensive, MercenaryKind.Act2Defensive, MercenaryKind.Act2Defensive, AreaId.LutGholein),
        Belt = new BeltLayout(HealingColumns: 2, ManaColumns: 2, RejuvenationColumns: 0),
        UsesMana = true,
        // Their own runewords, from the guides (read 2026-12-16): Maxroll's Paladin leveling guide (Steel, Stealth, Lore, Spirit
        // on a shield or a sword; Ground or Temper); GamerGuides' beginner Paladin (Steel, Leaf, Stealth). Picked before what
        // the scoring alone likes (GearEvaluator.GuidePick).
        GuideRunewords = ["Steel", "Leaf", "Stealth", "Lore", "Spirit", "Ground", "Temper"],
        // (GearEvaluator.NeedsOf's numbers for a Paladin: 3 life a point of Vitality, 1.5 mana a point of Energy.)
        LifePerVitality = 3,
        ManaPerEnergy = 1.5,
        // No Teleport: no mana kept for one.
        MobilityManaReserve = [],
    };
}
