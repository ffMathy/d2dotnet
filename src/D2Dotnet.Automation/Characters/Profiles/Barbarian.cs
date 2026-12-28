using D2Dotnet.Game;

namespace D2Dotnet.Automation.Characters;

// The Barbarian's build (Profiles.cs tells where the tables came from).
public static partial class Profiles
{
    /// <summary>
    /// A War Cry Barbarian, levelled as the guides have it (section 6.2's row, from Maxroll's Barbarian leveling guide, read
    /// 2026-12-11) with one weapon and a shield: Bash, Leap at 6, the shouts (Howl, Taunt, Battle Cry, Shout, Battle Orders
    /// from 24, Battle Command and War Cry at 30), in melee; at 31 in Normal the Den of Evil's reset into War Cry and its
    /// synergies (Battle Cry, Battle Orders, Battle Command), then War Cry maxed. Battle Command, Battle Orders and Shout
    /// kept up; Leap the way out of a danger; an Act 1 Fire Rogue, whose fire hurts what their physical blows do not.
    /// Proven live: Brakka played every quest of
    /// Normal with it, Baal killed by level 35 (20 December 2026).
    /// </summary>
    /// <remarks>
    /// (Stage 46 of the architecture's migration. Departures from the guide, and why: the guide levels with two weapons (Double
    /// Swing at 6, Frenzy at 24, Double Throw) and Mace Mastery for its scepters; the gear here is one weapon and a shield
    /// of any kind (GearEvaluator has no off-hand weapon, nor a weapon's kind), so those points go into Bash, the guide's
    /// attack before Double Swing, and the table is War Cry then Bash; the respec is the Den of Evil's reset at Akara at 31
    /// in Normal, not the Cow Level's (no role runs the Cow Level), and its 34 points leave out the guide's single points in
    /// Whirlwind, Concentrate (with Stun), Leap Attack and Mace Mastery, which nothing casts, for Battle Cry (13, a synergy
    /// of War Cry's) and a second point of Battle Command; the Dexterity for 50% block from 40 has no form yet (no block
    /// chance is read), so the guide's Dexterity at the respec and over 32 to 40 are targets; the mercenary is an Act 1
    /// Rogue of Fire Arrow from Kashya on every difficulty (the guide's, from level 20; there is no level rule for a hire).)
    /// </remarks>
    public static CharacterProfile WarCryBarb { get; } = new()
    {
        Class = CharacterClass.Barbarian,
        Build = "War Cry Barbarian",
        // In melee, at a reach of 3: Bash swung at the target, War Cry (round them, stunning) once it has its points.
        Style = new CombatStyle(CombatKind.Melee, CastRange: 3, MissileHalfWidth: 0) { AttackRange = 3 },
        // War Cry once it has 4 points (from the respec, when Bash keeps none), Bash before (the table takes the strongest
        // with 4 points, or as many as the best has).
        Skills = new SkillTable([SkillId.WarCry, SkillId.Bash]),
        // With War Cry they fight as close, but by the cry alone: past Normal a swing without the mana for one is nothing to stand among monsters
        // with. (Brakka's mana gone to the Ghoul Lords of Tal Rasha's Tomb: 27 Bashes took nothing off a sarcophagus and two and a half minutes went
        // before the character was driven out; run4148 05:47:17-05:50:18, 26 December 2026.)
        Phases =
        [
            new CombatPhase(SkillId.WarCry, new CombatStyle(CombatKind.Melee, CastRange: 3, MissileHalfWidth: 0, MeleeIsFallback: true) { AttackRange = 3 },
                new SkillTable([SkillId.WarCry, SkillId.Bash])),
        ],
        // The shouts kept up: Battle Command first (a skill more for Battle Orders), Battle Orders (life, mana and stamina,
        // theirs and their mercenary's), Shout (defense); each from their first point in it.
        Buffs =
        [
            new BuffSpec(SkillId.BattleCommand, StateId.BattleCommand), new BuffSpec(SkillId.BattleOrders, StateId.BattleOrders) { InFight = true },
            new BuffSpec(SkillId.Shout, StateId.Shout),
        ],
        Plan = new BuildPlan(
            // Strength as the gear asks (30 is their start); Dexterity to 35 with the points of 8 to 10, Strength to 41 with
            // those of 11 to 13 (the guide's; it puts 4 of 13's into Vitality, here into the next level's), the rest
            // Vitality.
            Stats:
            [
                new StatTarget(StatId.Strength, 30), new StatTarget(StatId.Dexterity, 35) { FromLevel = 8 },
                new StatTarget(StatId.Strength, 41) { FromLevel = 11 },
            ],
            RestOfTheStats: StatId.Vitality,
            // Bash from 2 (the Den of Evil's point too), the point of 5 saved for Leap at 6, Bash on to 12 (the guide's
            // Double Swing and Bash), Howl and Shout (with Radament's point: the guide's Shout at 21, here as soon as Howl
            // is in, a melee build's defense), Taunt, Battle Cry at 18, Increased Stamina, Battle Orders at 24 and Increased
            // Speed; every point a skill of the plan cannot take yet goes into Bash (to 20, the guide's Bash, Mace Mastery,
            // Double Throw and Frenzy), then Battle Orders to 5; War Cry at 30 (the point saved for it once Battle Orders
            // has its 5), Battle Command, then War Cry. (Without the guide's saves before Battle Cry and Battle Orders: three
            // points each stood unspent for levels, which Bash takes.)
            Skills:
            [
                new(SkillId.Bash, 4), new(SkillId.Leap, 1) { SavePoints = true }, new(SkillId.Bash, 12),
                new(SkillId.Howl, 1), new(SkillId.Shout, 1), new(SkillId.Taunt, 1), new(SkillId.BattleCry, 1),
                new(SkillId.IncreasedStamina, 1), new(SkillId.BattleOrders, 1), new(SkillId.IncreasedSpeed, 1),
                new(SkillId.Bash, 20), new(SkillId.BattleOrders, 5), new(SkillId.WarCry, 1) { SavePoints = true },
                new(SkillId.BattleCommand, 1), new(SkillId.WarCry, 20),
            ])
        {
            // At 31 in Normal (the guide's, after the Cow Level): the Den of Evil's reset.
            Respec = new RespecTrigger(QuestId.Act1DenOfEvil, Stat: null, Above: 0) { AtLevel = 31, OnlyOn = Difficulty.Normal },
            AfterRespec = new BuildPlan(
                // Strength 43 and Dexterity 60 at the respec (the guide's 13 and 40 points over their start), Dexterity to
                // 65 from 34 and to 70 from 38 (the guide's 10 over 32 to 40), then as the gear asks; the rest Vitality.
                Stats:
                [
                    new StatTarget(StatId.Strength, 43), new StatTarget(StatId.Dexterity, 60),
                    new StatTarget(StatId.Dexterity, 65) { FromLevel = 34 }, new StatTarget(StatId.Dexterity, 70) { FromLevel = 38 },
                ],
                RestOfTheStats: StatId.Vitality,
                // At 31: War Cry 2, Battle Orders 8 and Battle Command 2 (their most at 31; Howl, Taunt, Battle Cry and
                // Shout on the way), Leap, Increased Speed and Natural Resistance 1 (Increased Stamina and Iron Skin on the
                // way), Bash 1, the rest of the 34 into Battle Cry (13); then War Cry maxed, Battle Cry, Taunt and Howl
                // (its synergies) after.
                Skills:
                [
                    new(SkillId.WarCry, 2), new(SkillId.BattleOrders, 8), new(SkillId.BattleCommand, 2), new(SkillId.Leap, 1),
                    new(SkillId.IncreasedSpeed, 1), new(SkillId.NaturalResistance, 1), new(SkillId.Bash, 1), new(SkillId.BattleCry, 13),
                    new(SkillId.WarCry, 20), new(SkillId.BattleCry, 20), new(SkillId.Taunt, 20), new(SkillId.Howl, 20),
                    // Then Battle Orders, the War Cry's synergies all full: life for them and the mercenary.
                    new(SkillId.BattleOrders, 20),
                ])
            {
                // The Strength their gear asks at their stage of the game: the Sorceress's ramps from 43 (a Spirit Monarch's
                // 156 at the end, as for the Hammerdin).
                StrengthGoal =
                [
                    new StrengthRamp(Difficulty.Normal, 43, 50, 31, 40),
                    new StrengthRamp(Difficulty.Nightmare, 50, 90, 40, 65),
                    new StrengthRamp(Difficulty.Hell, 90, 156, 65, 80),
                ],
                GearStrengthCap = 156,
            },
        },
        // Battle Cry on a boss: skills.txt takes 25 % and 1 a level more off the damage of all who hear it (42 % at Brakka's 18 points), for 12 s and 2.4 s
        // a level, at 5 mana; rankedboost.com's table says the same, and diablobytes.com's War Cry Barb that it matters on act bosses (read 26 December
        // 2026). Never shouted before: the Ancients took 230 to 335 life a second and every healing potion, run4151 08:11:17-38.
        BossCurse = new BuffSpec(SkillId.BattleCry, StateId.BattleCry),
        // A physical immune (War Cry and Bash are physical) left to the mercenary, whose arrows burn.
        Immunity = new ImmunityFallback(Mercenary: true),
        // The Act 1 Fire Rogue (Maxroll's Barbarian guide), from Kashya, on every difficulty.
        Mercenary = new MercenaryPlan(MercenaryKind.Act1Fire, MercenaryKind.Act1Fire, MercenaryKind.Act1Fire, AreaId.RogueEncampment),
        // Two columns of healing, two of mana: War Cry costs mana (skills.txt: 40 and 3 a level, shift 6, so 10 and more a cast)
        // and their pool is small. (A War Cry Barbarian of level 32 with one mana column and UsesMana false swung at Catapult
        // Spotters with Bash at 3 to 11 mana, 10 and 11 swings for nothing, run3711 18:01 and 18:08, 20 December 2026; the
        // guides: War Cry's spam costs much mana, met with potions, Battle Orders, an Insight mercenary and mana
        // regeneration: diablobytes.com's War Cry Barb, icy-veins.com's War Cry Barbarian, maxroll.gg's War Cry Barbarian.
        // The Hammerdin's case after their respec, the same.)
        Belt = new BeltLayout(HealingColumns: 2, ManaColumns: 2, RejuvenationColumns: 0),
        UsesMana = true,
        // Their own runewords, from the guides (read 2026-12-16): Maxroll's Barbarian leveling guide (Nadir, Malice, Stealth,
        // Spirit, Lore, Black, Rhyme). Picked before what the scoring alone likes (GearEvaluator.GuidePick).
        GuideRunewords = ["Nadir", "Malice", "Stealth", "Spirit", "Lore", "Black", "Rhyme"],
        // (Two weapons of melee, a two-handed sword in either hand.)
        Hands = new HandRules { SecondWeapons = ["mele"], TwoHandersInOneHand = ["swor"] },
        // (GearEvaluator.NeedsOf's numbers for a Barbarian: 3 life a point of Vitality, 1.5 mana a point of Energy.)
        LifePerVitality = 3,
        ManaPerEnergy = 1.5,
        // No Teleport: no mana kept for one.
        MobilityManaReserve = [],
    };
}
