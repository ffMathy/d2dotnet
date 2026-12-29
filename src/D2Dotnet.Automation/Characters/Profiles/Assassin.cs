using D2Dotnet.Game;

namespace D2Dotnet.Automation.Characters;

// The Assassin's build (Profiles.cs tells where the tables came from).
public static partial class Profiles
{
    /// <summary>
    /// A trap Assassin, levelled as the guides have it (section 6.2's row, from Maxroll's Assassin leveling guide, read
    /// 2026-12-11): Fire Blast from 2 with Claw Mastery's point (the Den of Evil's), Burst of Speed at 6 and 7 and from 9 to
    /// 11, Fire Blast at 8, Wake of Fire a point a level from 12 to 31, then Fire Blast; at 38 in Nightmare the Den of
    /// Evil's reset into the sentries (Lightning Sentry, Death Sentry, Charged Bolt Sentry), Burst of Speed, Cloak of Shadows
    /// and Mind Blast, then Lightning Sentry and Charged Bolt Sentry maxed, a point in Fade for Hell, Fire Blast and Shock Web maxed. Fire Blast thrown from
    /// afar; from 12 two Wake of Fire traps laid by the target, Fire Blast thrown while they burn; after the respec five
    /// Lightning Sentries at one spot, one or two Death Sentries as soon as monsters lie dead among others (<c>DeathTraps</c>), and the character waits by them. Burst of Speed kept up, Fade in its place once learned; a monster their element does not hurt
    /// gets one of those by a corpse beside it, Lower Resist from the wand on their weapon swap, else the mercenary.
    /// Proven live: Kessra played every quest of Normal with it, Baal killed at level 30 (22 December 2026).
    /// </summary>
    /// <remarks>
    /// (Stage 49 of the architecture's migration. Departures from the guide, and why: the guide's Fire Blast "for bosses" and Wake of
    /// Fire "for crowds" have no form (a profile has one table a phase, with no boss skill of its own), so from 12 the traps
    /// are laid at every fight, a boss's too, and Fire Blast is thrown while they burn; the quests' points Wake of Fire cannot
    /// take yet wait and go to Fire Blast at 31, not at once (CharacterBuild spends in plan order and does not skip a capped
    /// step, as for the Javazon and the Wind Druid); the respec spends 42 points (the guide's 10 in Charged Bolt Sentry counts
    /// Nightmare's Radament: 9, then 10 at 39); the cast range of Fire Blast and of the traps is unproven live; no Leaf staff
    /// at 19 nor the guide's Pike from Halbu for the mercenary (no role buys a runeword's base for a level or a mercenary's
    /// weapon); the life and mana a point of Vitality and Energy gives stay GearEvaluator.NeedsOf's (charstats.txt's 1.75
    /// mana is the Assassin's; changing it moves their gear's scores, as the War Cry Barbarian kept theirs).)
    /// </remarks>
    public static CharacterProfile Trapsin { get; } = new()
    {
        Class = CharacterClass.Assassin,
        Build = "Trap Assassin",
        // Fire Blast thrown from afar, with a clear line (RangedPositioning); their claws only without a castable skill.
        Style = new CombatStyle(CombatKind.Ranged, CastRange: 15, MissileHalfWidth: 0.75, MeleeIsFallback: true),
        // Fire Blast (a bomb that bursts where it hits).
        Skills = new SkillTable([SkillId.FireBlast]),
        Phases =
        [
            // From their first point in Wake of Fire (12): two of its traps laid by the target (their waves of fire roll out at
            // what comes), Fire Blast thrown while they burn (LayTraps).
            new CombatPhase(SkillId.WakeOfFire, new CombatStyle(CombatKind.Trapper, CastRange: 15, MissileHalfWidth: 0.75, MeleeIsFallback: true) { Traps = 2 },
                new SkillTable([SkillId.WakeOfFire, SkillId.FireBlast])),
            // From the respec (Lightning Sentry, 24 in Normal): five Lightning Sentries at one spot (the game's cap), Charged Bolt
            // Sentries when there is no mana for those; the character waits by them while they fight.
            new CombatPhase(SkillId.LightningSentry, new CombatStyle(CombatKind.Trapper, CastRange: 15, MissileHalfWidth: 0.75, MeleeIsFallback: true),
                // (Fire Blast at the monsters immune to lightning once it has eight points: the sentries' points and Shock Web's feed it, 11 % each, so that ten levels do some 190 a cast and
                // twenty-five 1,300; a point or two, less than such a one mends. Scarabs and Sand Warriors shut every lane of Hell's Maggot Lair, nothing of theirs hurt
                // them and their mercenary died before them fourteen times; run4425-4434, 29 December 2026. "Fire Blast for lightning immunes": Maxroll's Lightning Sentry guide.)
                new SkillTable([SkillId.LightningSentry, SkillId.ChargedBoltSentry]) { Reserve = [SkillId.FireBlast], ReserveFrom = 8 }),
        ],
        // Burst of Speed (the character runs and strikes faster) from their first point in it, at 6, and after the respec.
        // Fade once the character has its point, about the start of Hell: 100 is taken off every resistance there, and a level of it gives 20 to all, more with their gear's levels
        // (skills.txt: 10 to 75). (Maxroll's Lightning Sentry guide, read 27 December 2026: a point in each, "Use Fade instead of Burst of Speed if you want to cap Resistances
        // and Physical Damage Reduction"; the two cannot be active together.)
        Buffs =
        [
            new BuffSpec(SkillId.BurstOfSpeed, StateId.Quickness) { InFight = true, Until = SkillId.Fade, ForRuns = true },
            new BuffSpec(SkillId.Fade, StateId.Fade) { InFight = true },
        ],
        // A shadow of themselves to draw the blows, the Shadow Master once the character has its point, else the Shadow Warrior: monsters turn on it, and it has nothing but its own
        // life to lose. ("Shadow Warrior ... works as a distraction", a point each, beside the mercenary: GameRant's Trapsin guide; the Shadow Master a "meat shield" and a decoy
        // out of danger, but it lays traps of its own that count to the five: Maxroll's Lightning Sentry guide; both read 29 December 2026.)
        // (Alone before Venom Lords in Hell's Act 4, the mercenary dead within a minute or two each time: driven home by them in some twenty of 35 trips; run4466-4473, 29 December 2026.)
        Summons = [new SummonSpec(SkillId.ShadowMaster) { Units = [MonsterId.ShadowMaster, MonsterId.ShadowWarrior], OrElse = [SkillId.ShadowWarrior], Shields = true }],
        CrowdStun = new BuffSpec(SkillId.MindBlast, StateId.Stunned),
        CrowdBlind = new BuffSpec(SkillId.CloakOfShadows, StateId.Cloaked),
        PushAside = SkillId.PsychicHammer,
        Plan = new BuildPlan(
            // Energy to 35 with the points of levels 2 and 3 (Fire Blast's mana); Strength as the gear asks (20 is their start),
            // to 25 with those of 11, to 43 from 22 (the guide's 18 over 22 to 25, the other 2 Vitality) and to 48 from 26
            // (a Broad Sword's, for Spirit); the rest Vitality.
            Stats:
            [
                new StatTarget(StatId.Energy, 35), new StatTarget(StatId.Strength, 20),
                new StatTarget(StatId.Strength, 25) { FromLevel = 11 }, new StatTarget(StatId.Strength, 43) { FromLevel = 22 },
                new StatTarget(StatId.Strength, 48) { FromLevel = 26 },
            ],
            RestOfTheStats: StatId.Vitality,
            // Fire Blast from 2 to 5 (4 points), Claw Mastery with the Den of Evil's point, Burst of Speed at 6 and 7, Fire
            // Blast at 8, Burst of Speed from 9 to 11, Wake of Fire a point a level from 12 to 31 (the quests' points, which
            // it cannot take yet, go on to Fire Blast at 31), then Fire Blast.
            Skills:
            [
                new(SkillId.FireBlast, 4), new(SkillId.ClawMastery, 1), new(SkillId.BurstOfSpeed, 2), new(SkillId.FireBlast, 5),
                new(SkillId.BurstOfSpeed, 5), new(SkillId.WakeOfFire, 20), new(SkillId.FireBlast, 20),
            ])
        {
            // At 24 in Normal, Lightning Sentry's level: the Den of Evil's reset. Maxroll's levelling guide keeps the fire traps
            // "until you enter Act 4" and respecs at 38 in Nightmare; but Normal's Chaos Sanctuary already holds a pack immune to
            // all of them in every game: the Grand Vizier of Chaos and their ten Storm Casters are fire enchanted (superuniques.txt's
            // mods 5 and 9), +75 fire resistance on fingermage3's 60 (gamerguides' resistances page), and the Act 2 mercenary
            // alone died among them in 2 s, try after try (Kessra, run3819-3821, 21 December 2026). Their lightning resistance
            // is 60 in Normal, and none of the seal bosses is lightning enchanted. Normal's reset is the one used; the plan
            // after it is the guide's Nightmare one.
            Respec = new RespecTrigger(QuestId.Act1DenOfEvil, Stat: null, Above: 0) { AtLevel = 24, OnlyOn = Difficulty.Normal },
            AfterRespec = new BuildPlan(
                // Energy 35 as before it (their sentries' mana: 20 each, from 24 in Normal, before gear gives any; with none the character had
                // 72 mana, run3822 23:04, 21 December 2026), Strength 48 at the respec (Spirit's Broad Sword, their gear of
                // before), then as the gear asks; the rest Vitality.
                Stats: [new StatTarget(StatId.Energy, 35), new StatTarget(StatId.Strength, 48)],
                RestOfTheStats: StatId.Vitality,
                // From the respec: Lightning Sentry 15 (its most at 38; Fire Blast, Shock Web and Charged Bolt Sentry on the way), Death
                // Sentry 9 (its most), Burst of Speed 3 (Claw Mastery on the way), Cloak of Shadows and Mind Blast 1 (Psychic
                // Hammer on the way), the rest of the 42 into Charged Bolt Sentry (9); then Lightning Sentry and Charged Bolt
                // Sentry maxed, Fade's point for Hell, Shock Web and Death Sentry maxed, and Fire Blast last (for what is immune to lightning).
                // Behind Shock Web a point each in Weapon Block (on the way), Shadow Warrior and Shadow Master, the character's shield.
                // (The order of Maxroll's Lightning Sentry guide and SegmentNext's Lightning Trapsin, both read 29 December 2026: Fire Blast is the fifth to be
                // maxed, and no guide gives up Shock Web's points for it. Before, it came ahead of those two.)
                Skills:
                [
                    new(SkillId.LightningSentry, 15), new(SkillId.DeathSentry, 9), new(SkillId.BurstOfSpeed, 3),
                    new(SkillId.CloakOfShadows, 1), new(SkillId.MindBlast, 1), new(SkillId.ChargedBoltSentry, 10),
                    new(SkillId.LightningSentry, 20), new(SkillId.ChargedBoltSentry, 20), new(SkillId.Fade, 1), new(SkillId.ShockWeb, 20),
                    new(SkillId.WeaponBlock, 1), new(SkillId.ShadowWarrior, 1), new(SkillId.ShadowMaster, 1),
                    // Then Death Sentry, which Lightning Sentry's points feed (skills.txt).
                    new(SkillId.DeathSentry, 20), new(SkillId.FireBlast, 20),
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
        // A monster their element does not hurt (a fire immune to their Fire Blast and Wake of Fire, a lightning immune to their
        // sentries): a Death Sentry by a corpse beside it (its blasts are the corpses', not lightning), Lower Resist from the
        // wand on their weapon swap (from Nightmare and 30), else left to the mercenary.
        Immunity = new ImmunityFallback(Curses: [SkillId.LowerResist], Mercenary: true) { AtCorpse = SkillId.DeathSentry },
        // The Act 2 Might mercenary (offensive), as today's KindFor gave an Assassin.
        Mercenary = new MercenaryPlan(MercenaryKind.Act2Offensive, MercenaryKind.Act2Offensive, MercenaryKind.Act2Offensive, AreaId.LutGholein),
        // Every attack of theirs costs mana: healing in the first two columns, mana in the last two.
        Belt = new BeltLayout(HealingColumns: 2, ManaColumns: 2, RejuvenationColumns: 0),
        UsesMana = true,
        // Their own runewords, from the guides (read 2026-12-16): Maxroll's Assassin leveling guide (Stealth, Leaf, Lore, Spirit,
        // Ancients' Pledge; Rhyme in Hardcore); Stealth and Lore are every caster guide's (Maxroll's, GamerGuides'). Picked
        // before what the scoring alone likes (GearEvaluator.GuidePick).
        GuideRunewords = ["Stealth", "Leaf", "Lore", "Spirit", "Ancients' Pledge", "Rhyme"],
        Hands = new HandRules { SecondWeapons = ["h2h"] },
        // (GearEvaluator.NeedsOf's numbers for an Assassin: 2 life a point of Vitality, 1.5 mana a point of Energy.)
        LifePerVitality = 2,
        ManaPerEnergy = 1.5,
        // No Teleport: no mana kept for one.
        MobilityManaReserve = [],
    };
}
