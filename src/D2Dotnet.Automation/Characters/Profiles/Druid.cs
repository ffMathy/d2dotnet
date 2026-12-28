using D2Dotnet.Game;

namespace D2Dotnet.Automation.Characters;

// The Druid's build (Profiles.cs tells where the tables came from).
public static partial class Profiles
{
    /// <summary>
    /// A Wind Druid, levelled as the guides have it (section 6.2's row, from Maxroll's Druid leveling guide, read
    /// 2026-12-11): Firestorm from 2, Molten Boulder at 6 and 7, Firestorm to 11, Fissure a point a level from 12 to 26
    /// (the quests' points to Firestorm), then Firestorm, Fissure and Firestorm again and Volcano at 38, cast from afar; at
    /// 38 in Nightmare the Den of Evil's reset into Tornado, Hurricane and Cyclone Armor, then those and Twister maxed.
    /// Cyclone Armor kept up, Hurricane cast round them as a fight begins; what their element does not hurt (a fire immune
    /// before the respec, a physical one after it) left to the mercenary. Proven live: Thornwyn played every quest of
    /// Normal with it, Baal killed by level 32 (23 December 2026).
    /// </summary>
    /// <remarks>
    /// (Stage 48 of the architecture's migration. Departures from the guide, and why: the attack table is today's list shape by
    /// phase (the table takes the strongest the character has 4 points in, or as many as the best has; in a pack the first that hits
    /// an area), so Firestorm leads with Molten Boulder after it, then from their first point in Fissure, Fissure; Molten
    /// Boulder's fire is all that is counted of it (skills.txt's EType), so it is no answer to a fire immune, which is left
    /// to the mercenary as the guide's "skip"; Volcano's one point at 38 is in the plan, not cast (the reset comes at
    /// once); the cast range of each phase is a third
    /// of a Fire Ball's flight for Firestorm (its waves' 40 frames at 8, against the Fire Ball's 50 at 20), more for
    /// Fissure (cast at a spot, its cracks round it) and Tornado (75 frames at 8), unproven live; Hurricane is cast as a
    /// fight begins (<see cref="CharacterProfile.FightBuffs"/>), not kept up on the way: it lasts seconds and costs much
    /// mana; the reset's 42 points (37 levels, both Dens of Evil, Radament's and Izual's) go Tornado 15 and Hurricane 9
    /// (their most at 38), the companions (5), and the rest into Cyclone Armor (11), where the guide leaves "5
    /// unspent"; the wolves are points on the way to the Grizzly, cast only until the character has it (their mana is Tornado's); the mercenary is today's Act 2 Might
    /// from Greiz, without the guide's Pike from Halbu (no role buys them a weapon).)
    /// </remarks>
    public static CharacterProfile WindDruid { get; } = new()
    {
        Class = CharacterClass.Druid,
        Build = "Wind Druid",
        // Firestorm's waves run a short way along the ground: from close, with a clear line (RangedPositioning); the staff
        // only without a castable skill.
        Style = new CombatStyle(CombatKind.Ranged, CastRange: 8, MissileHalfWidth: 0.75, MeleeIsFallback: true),
        // Firestorm (three waves of fire along the ground), Molten Boulder (it rolls through a pack, a trail of fire behind).
        // Arctic Blast for what fire does not hurt (the Grand Vizier of Chaos and the Storm Casters, run3871): skills.txt's 32 to
        // 64 at level 1, in 32nds a frame, about 37 cold damage a second to everything in its stream, for some 9 mana.
        Skills = new SkillTable([SkillId.Firestorm, SkillId.MoltenBoulder]) { Reserve = [SkillId.ArcticBlast] },
        Phases =
        [
            // From their first point in Fissure (12): the ground split under the target, eruptions all round it; Firestorm
            // and Molten Boulder behind it (the cheapest for a weak monster). It comes down where it is aimed, so it reaches as
            // far as the build casts: 15, as far as Firestorm's waves run (missiles.txt: 40 frames at 8). At the 12 guessed
            // before, no boss could be kept 11 away and still be shot at, so the character stepped back from none: 103 s at
            // arm's length of Izual, 1757 life lost (run3869 19:34:04-19:35:46, 22 December 2026).
            new CombatPhase(SkillId.Fissure, new CombatStyle(CombatKind.Ranged, CastRange: 15, MissileHalfWidth: 0.75, MeleeIsFallback: true),
                new SkillTable([SkillId.Fissure, SkillId.Firestorm, SkillId.MoltenBoulder]) { Reserve = [SkillId.ArcticBlast] }),
            // From the respec (Tornado, 38): the whirlwinds that go on through every monster. They wander as they fly (75 frames at 8, 28 far),
            // so they are cast from close by, as the guides say (Icy Veins' Wind Druid: "get close"; point-blank on elites): from 11 to 14 away
            // 9 casts took 3% of a life in all and a standing Spear Cat lived through 12 of them, from 8 away 7 casts took 108%
            // (run4079 10:02:49-10:03:02, 25 December 2026: driven out of the Halls of the Dead so). At bosses, a cast took 2.6 % of a life from 6,
            // 1.7 % from 7, 1.2 % from 8 and nothing from 9 or 10 (the Council, Mephisto; run4080-4086, the same day).
            new CombatPhase(SkillId.Tornado, new CombatStyle(CombatKind.Ranged, CastRange: 7, MissileHalfWidth: 0.75, MeleeIsFallback: true),
                // (Arctic Blast for what is immune to physical damage: from within its reach the Hurricane, 9 far, does most of it, some 700 cold every 20 frames at level 22 with
                // Tornado and Twister behind it, by skills.txt. Four Ghosts of the tower, half resistant to cold, were run from as "immune" with the storm up, the mercenary
                // left to them dead in 7 s, and the character driven to town; run4322 06:59:34-06:59:48, 28 December 2026.)
                new SkillTable([SkillId.Tornado]) { Reserve = [SkillId.ArcticBlast] }),
        ],
        // Cyclone Armor (it soaks fire, cold and lightning damage) from their first point in it, after the respec.
        Buffs = [new BuffSpec(SkillId.CycloneArmor, StateId.CycloneArmor) { Soaks = (StatId.BoneArmor, StatId.BoneArmorMax) }],
        // Hurricane (a storm of cold round them, for seconds) as a fight begins.
        FightBuffs = [new BuffSpec(SkillId.Hurricane, StateId.Hurricane)],
        // The Oak Sage (30% more life at one point, for the mercenary too) and the Grizzly, which holds what runs at them: Maxroll's
        // Tornado Hurricane Druid starts with a point in each and casts them again whenever they die. (Undead Stygian Dolls cross a
        // room within a second, before a second Tornado, and take 130 to 187 of 472 life each as they blow up beside the character:
        // dead twice in the Durance of Hate, run4080 10:42:15 and 10:48:36, 25 December 2026.)
        Summons =
        [
            new SummonSpec(SkillId.OakSage) { Units = [MonsterId.OakSage], InFight = true },
            new SummonSpec(SkillId.SummonGrizzly) { Units = [MonsterId.DruBear], Shields = true },
            // The wolves beside the Grizzly, more bodies between the character and a pack: each is a kind of its own in pettype.txt, none shares a group with another, and skills.txt lets
            // three dire wolves and five spirit wolves stand, one a level. (All together since patch 2.4: wowhead's Summoner Druid, DiabloBytes' Summon Druid. Only the bear stood in the
            // River of Flame, and eleven to twenty-four struck the character: 100 to 19 % of life in 3 s; run4384 22:12:20-22:12:24, run4385 22:19:22, 28 December 2026.)
            new SummonSpec(SkillId.SummonDireWolf, Count: 3) { Units = [MonsterId.DruFenris], Shields = true },
            new SummonSpec(SkillId.SummonSpiritWolf, Count: 5) { Units = [MonsterId.DruSpiritWolf], Shields = true },
        ],
        Plan = new BuildPlan(
            // Strength as the gear asks (15 is their start); to 25 with the points of 12 and 13, to 43 from 22 (the guide's 18
            // over 22 to 25, the other 2 Vitality) and 47 from 26 (its 4); the rest Vitality.
            Stats:
            [
                new StatTarget(StatId.Strength, 15), new StatTarget(StatId.Strength, 25) { FromLevel = 12 },
                new StatTarget(StatId.Strength, 43) { FromLevel = 22 }, new StatTarget(StatId.Strength, 47) { FromLevel = 26 },
            ],
            RestOfTheStats: StatId.Vitality,
            // Firestorm from 2 (the Den of Evil's point too) to 5, Molten Boulder at 6 and 7, Firestorm to 9 at 11, one point in
            // Arctic Blast at 12 (beside the guide: the one answer to a fire immune), Fissure a point a level from 13 to 15 at 26
            // (the quests' points it cannot take to Firestorm, 11), Firestorm 14 (to 29), Fissure to 19 (33), Firestorm after it (19
            // at 37), Volcano last.
            Skills:
            [
                new(SkillId.Firestorm, 5), new(SkillId.MoltenBoulder, 2), new(SkillId.Firestorm, 9), new(SkillId.ArcticBlast, 1),
                new(SkillId.Fissure, 15),
                new(SkillId.Firestorm, 14), new(SkillId.Fissure, 19), new(SkillId.Firestorm, 20), new(SkillId.Volcano, 1),
            ])
        {
            // At 38 in Nightmare (the guide's "about 38, before Mephisto"): the Den of Evil's reset.
            Respec = new RespecTrigger(QuestId.Act1DenOfEvil, Stat: null, Above: 0) { AtLevel = 38, OnlyOn = Difficulty.Nightmare },
            AfterRespec = new BuildPlan(
                // Strength 47 at the respec (their gear of before), then as the gear asks; the rest Vitality.
                Stats: [new StatTarget(StatId.Strength, 47)],
                RestOfTheStats: StatId.Vitality,
                // At 38: Tornado 15 and Hurricane 9 (their most at 38; Arctic Blast, Cyclone Armor and Twister on the way), one point
                // each in the Oak Sage and the Grizzly with what it asks first, the rest of the 42 into Cyclone Armor (11); then
                // Tornado, Hurricane, Cyclone Armor and Twister maxed.
                Skills:
                [
                    new(SkillId.Tornado, 15), new(SkillId.Hurricane, 9),
                    new(SkillId.OakSage, 1), new(SkillId.Raven, 1), new(SkillId.SummonSpiritWolf, 1), new(SkillId.SummonDireWolf, 1), new(SkillId.SummonGrizzly, 1),
                    new(SkillId.CycloneArmor, 11),
                    new(SkillId.Tornado, 20), new(SkillId.Hurricane, 20), new(SkillId.CycloneArmor, 20), new(SkillId.Twister, 20),
                    // Then the Oak Sage, for the life it gives the character and the mercenary (diablobytes.com's and d2emu.com's Wind Druid, read 28 December 2026: from level 77 on
                    // every point lay unspent).
                    new(SkillId.OakSage, 20),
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
        // A monster none of their skills hurts (immune to fire or physical damage, and to cold): left to the mercenary (the guide's "skip").
        Immunity = new ImmunityFallback(Mercenary: true),
        // The Act 2 Might mercenary (offensive), as today's KindFor gave a Druid.
        Mercenary = new MercenaryPlan(MercenaryKind.Act2Offensive, MercenaryKind.Act2Offensive, MercenaryKind.Act2Offensive, AreaId.LutGholein),
        // Every attack of theirs costs mana: healing in the first two columns, mana in the last two.
        Belt = new BeltLayout(HealingColumns: 2, ManaColumns: 2, RejuvenationColumns: 0),
        UsesMana = true,
        // Their own runewords, from the guides (read 2026-12-16): Maxroll's Druid leveling guide (Leaf, Lore, Stealth, Spirit,
        // Ancients' Pledge; Ground and Temper against lightning or fire). Picked before what the scoring alone likes
        // (GearEvaluator.GuidePick).
        GuideRunewords = ["Leaf", "Lore", "Stealth", "Spirit", "Ancients' Pledge", "Ground", "Temper"],
        // (GearEvaluator.NeedsOf's numbers for a Druid: 3 life a point of Vitality, 2 mana a point of Energy.)
        LifePerVitality = 3,
        ManaPerEnergy = 2,
        // No Teleport: no mana kept for one.
        MobilityManaReserve = [],
        // Molten Boulder's trail of fire on the ground, which does not hurt them: not stepped out of.
        OwnGroundFire = ["moltenboulderfirepath"],
    };
}
