using System.Collections.Frozen;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Characters;

// The Sorceress's build (Profiles.cs tells where the tables came from).
public static partial class Profiles
{
    // (Stage 41 of the architecture's migration: HazardService's OwnFire, the same names, matched ignoring case as before.
    // First: the profiles below are built from it, and statics are set in the order they are written.)
    private static readonly IReadOnlyList<string> SorceressGroundFire = ["firewall", "firewallmaker", "blaze", "meteorfire"];

    /// <summary>
    /// A Fire Ball Sorceress with Teleport, as the guides have it (read 2026-12-10: Icy Veins' Fireball Sorceress, its
    /// stats table "Strength: enough for gear, Dexterity: enough for gear, Vitality: everything else, Energy: none";
    /// Maxroll's Meteor Sorceress, "enough Stat Points into Strength to equip your gear", the rest into Vitality).
    /// </summary>
    public static CharacterProfile FireSorceress { get; } = new()
    {
        Class = CharacterClass.Sorceress,
        Build = "Fire Sorceress",
        // (RangedPositioning's CastRange and MissileHalfWidth; the staff only without a castable skill.)
        Style = new CombatStyle(CombatKind.Ranged, CastRange: 20, MissileHalfWidth: 0.75, MeleeIsFallback: true),
        // The attack skills, strongest first.
        Skills = new SkillTable(
        [
            SkillId.FrozenOrb, SkillId.Blizzard, SkillId.Meteor, SkillId.ChainLightning, SkillId.GlacialSpike,
            SkillId.FireBall, SkillId.Lightning, SkillId.IceBlast, SkillId.ChargedBolt, SkillId.IceBolt, SkillId.FireBolt,
        ]),
        // Strength follows the gear (see Build.PointSpender.StrengthFor); no Energy (mana from gear, Warmth,
        // potions). Skills: one point each in Warmth, Frozen Armor, Teleport (Telekinesis before it) and Static Field (a
        // quarter of a boss's life a cast); then Fire Ball and Meteor to 20, each the other's synergy, then Fire Mastery,
        // and Fire Bolt last: with the two at 20 a level of Fire Mastery adds about 5% to both, one of Fire Bolt 3% to
        // Fire Ball and 2% to Meteor (maxroll's Meteor Sorceress has Fire Mastery before Fire Bolt too, read
        // 2026-12-14; Fire Bolt stood before it here until then). The skills each needs first
        // (Inferno, Blaze, Fire Wall for Meteor; Charged Bolt for Static Field) get their point on the way.
        Plan = new BuildPlan(
            // Life first: every point of the levels to 10 into Vitality, 15 into Strength from 11 and 22 more from 17 (Maxroll's
            // Sorceress leveling guide, maxroll.gg/d2/guides/sorceress-leveling, read 2026-12-24); before that only what an
            // outfit waiting asks. (With 35 of Strength first, Ysmira was level 6 with 47 life and nothing worn that asked
            // for it, and was driven out of the search for Cain six times in 17 minutes, run3980, 24 December 2026.)
            Stats: [new StatTarget(StatId.Strength, 25) { FromLevel = 11 }, new StatTarget(StatId.Strength, 47) { FromLevel = 17 }],
            RestOfTheStats: StatId.Vitality,
            Skills:
            [
                new(SkillId.FireBolt, 4), new(SkillId.Warmth, 1), new(SkillId.FrozenArmor, 1), new(SkillId.FireBolt, 7),
                new(SkillId.FireBall, 1), new(SkillId.FireBall, 8),
                new(SkillId.Teleport, 1), new(SkillId.StaticField, 1), new(SkillId.Meteor, 1), new(SkillId.FireMastery, 1),
                new(SkillId.FireBall, 20), new(SkillId.Meteor, 20),
                // (Static Field stays at its one point: a cast takes a quarter of a boss's life whatever its level, and more
                // points only widen its radius. Maxroll's Fire Ball Meteor Sorceress (maxroll.gg/d2/guides/meteor-sorceress,
                // read 2026-12-15) puts 1 point in it in every variant, to bring bosses to half life; only Maxroll's
                // Sorceress leveling guide has 5, for its Lightning stage before a respec.)
                new(SkillId.FireMastery, 20), new(SkillId.FireBolt, 20),
            ])
        {
            // The Strength a Sorceress's gear asks at their stage of the game. The guides' end is 156, a Spirit Monarch's
            // (Icy Veins' Sorceress pages: "enough for gear", the Monarch the most of it); before that what the shields
            // and armour of the difficulty ask: Normal's light ones (a Large Shield 34, Light Plate 41), Nightmare's
            // exceptional ones (a Grim Shield 58, a Mage Plate 55, a Spirit in a Kite Shield's 47 or a Crown Shield's 89
            // at most), and Hell's elite, from the Monarch's level (54) on. Rising with their level inside each, so a few
            // points go there every level.
            StrengthGoal =
            [
                // (Normal's from their own 10: the plan's steps above lead there, this only on past them.)
                new StrengthRamp(Difficulty.Normal, 10, 50, 10, 40),
                new StrengthRamp(Difficulty.Nightmare, 50, 90, 40, 65),
                new StrengthRamp(Difficulty.Hell, 90, 156, 65, 80),
            ],
            GearStrengthCap = 156,
            // Points the build no longer spends: Energy past a Sorceress's 35 (the guides put none there; 80 went in
            // before): the Den of Evil's reset, once per difficulty.
            Respec = new RespecTrigger(QuestId.Act1DenOfEvil, StatId.Energy, 45),
        },
        // The guides (icy-veins fireball sorceress, gameslikefinder's mercenary guide, maxroll; read 2026-11-30): the Act
        // 2 mercenary for nearly every build; Holy Freeze (Defensive, Nightmare) the safe choice for a caster who stays
        // back.
        Mercenary = new MercenaryPlan(MercenaryKind.Act2Defensive, MercenaryKind.Act2Defensive, MercenaryKind.Act2Defensive, AreaId.LutGholein),
        // Healing in the first two columns, mana in the last two (a caster lives on it).
        Belt = new BeltLayout(HealingColumns: 2, ManaColumns: 2, RejuvenationColumns: 0),
        UsesMana = true,
        // Their own runewords, from the guides (read 2026-12-16): Maxroll's Sorceress leveling guide (Stealth, Lore, Spirit,
        // Ancients' Pledge; Ground and Temper against lightning or fire); GamerGuides' beginner Sorceress (Leaf, Lore, Stealth,
        // Spirit). Not Peace: its +2 are the Amazon's, and it costs their Stealth's cast rate (the character wore it from 17:35 on
        // 16 December). Picked before what the scoring alone likes (GearEvaluator.GuidePick).
        GuideRunewords = ["Stealth", "Lore", "Spirit", "Ancients' Pledge", "Leaf", "Ground", "Temper"],
        // (GearEvaluator.NeedsOf's numbers for a Sorceress: 2 life a point of Vitality, 2 mana a point of Energy.)
        LifePerVitality = 2,
        ManaPerEnergy = 2,
        // A fire immune (the Grand Vizier of Chaos from Nightmare on, whom Diablo waits for): a Lower Resist from a wand on
        // the weapon swap first (SwapCurses: bought in Nightmare from level 30), then the mercenary's. Maxroll's Meteor
        // Sorceress guide (read 2026-12-16): "purchase a Lower Resist Charge Wand from Nightmare Drognan ... great for breaking
        // some Immune and highly Resistant monsters"; gamerguides' "How to deal with monster immunities" the same, at a fifth
        // of its strength on an immune one (CurseMarks.Cursed): it breaks those just over 100, such as Hell's fire immunes
        // with 100 to 110, not the Countess (fire 108 with their fire enchantment, cold 130: monstats' corruptrogue3).
        Immunity = new ImmunityFallback(Curses: [SkillId.LowerResist], Mercenary: true),
        LifeShare = SkillId.StaticField,
        // A Teleport leaves the mana for one Fire Ball and one Meteor (those the character has): hops spent their mana, and the character met
        // Diablo at 2%.
        MobilityManaReserve = [SkillId.FireBall, SkillId.Meteor],
        // Their own fire on the ground, which does not hurt them (a sorceress's Fire Wall, Blaze, Meteor's flames).
        OwnGroundFire = SorceressGroundFire,
        // (Stage 43's behaviour: commit.) Frozen Armor kept up: their plan puts a point in it early (the third step), and
        // the guides keep it on every Sorceress (Maxroll's Sorceress leveling and Blizzard guides: Frozen Armor 1); a
        // melee monster that hits them is frozen, and their defense is raised. Put on when the character arrives in an area, before a
        // boss, and when it wears off on the way.
        Buffs = [new BuffSpec(SkillId.FrozenArmor, StateId.FrozenArmor)],
    };

    /// <summary>
    /// The Sorceress the guides recommend: the Fire Sorceress until Nightmare's Den of Evil, whose reset makes them a Blizzard
    /// Sorceress with Glacial Spike, and Meteor added from level 57 on for what is immune to cold.
    /// </summary>
    /// <remarks>
    /// The user, 25 December 2026: "Do whatever is mentioned in recommended guides for the sorceress online." Maxroll's Sorceress
    /// leveling guide (maxroll.gg/d2/guides/sorceress-leveling, read that day) resets to cold after Normal's Act 5; RankedBoost's
    /// Meteorb has the same steps, and gamerguides' Meteorb both elements by then. Fire alone met little in Nightmare's Chaos
    /// Sanctuary but resistance: monstats' first Doom Knights resist fire 100 and cold 20, the Venom Lords and the Infector of
    /// Souls 80 and 0, the Grand Vizier 75 and 0.
    /// </remarks>
    public static CharacterProfile BlizzardSorceress { get; } = FireSorceress with
    {
        Build = "Fire Sorceress, Blizzard and Meteor after Nightmare's Den of Evil",
        Plan = FireSorceress.Plan! with
        {
            Respec = new RespecTrigger(QuestId.Act1DenOfEvil, null, 0) { OnlyOn = Difficulty.Nightmare },
            GearUntilRespec = true,
            // The guide's points at its level 50 are Static Field 5, Ice Blast 7, Blizzard and Glacial Spike 20 and Cold Mastery 3: the
            // 62 of level 55 with the quests'. Blizzard first, so that one reset with fewer points has their main spell. From 51
            // Fire Mastery and what a Meteor needs, from 57 Meteor. Past the guide's 75, Blizzard's other synergies.
            AfterRespec = FireSorceress.Plan! with
            {
                Respec = null,
                Skills =
                [
                    new(SkillId.FrozenArmor, 1), new(SkillId.Teleport, 1), new(SkillId.Blizzard, 20), new(SkillId.ColdMastery, 1),
                    new(SkillId.StaticField, 5), new(SkillId.IceBlast, 7), new(SkillId.GlacialSpike, 20), new(SkillId.ColdMastery, 3),
                    new(SkillId.Warmth, 1), new(SkillId.FireMastery, 1), new(SkillId.Meteor, 20),
                    new(SkillId.IceBlast, 20), new(SkillId.IceBolt, 20), new(SkillId.ColdMastery, 20),
                ],
            },
        },
        Phases =
        [
            // (Fire Ball between two Meteors at what is immune to cold: its one point does what Meteor's points and the gear's levels make of it. No Fire
            // Bolt: it hits one.)
            new CombatPhase(SkillId.Blizzard, FireSorceress.Style,
                new SkillTable([SkillId.Blizzard, SkillId.Meteor, SkillId.GlacialSpike, SkillId.IceBlast, SkillId.FireBall, SkillId.IceBolt])
                {
                    // (Measured by what each does to the one aimed at: a Blizzard's shards as SkillOnTarget counts them.)
                    HitsPerCast = new Dictionary<SkillId, double> { [SkillId.Blizzard] = 3 }.ToFrozenDictionary(),
                })
            {
                MobilityManaReserve = [SkillId.Blizzard, SkillId.GlacialSpike],
            },
        ],
    };

    /// <summary>
    /// The Fire Sorceress until Hell's Den of Evil, whose reset makes them an Orb and Fire Ball Sorceress: two elements, so
    /// that nothing on Hell's way to Baal is immune to them. Never played unless it is registered (the SampleBot's
    /// <c>--hell-respec</c>): a reset cannot be undone. Once used, it stays registered, for the points still to come.
    /// </summary>
    /// <remarks>
    /// Why not before: Nightmare's reset is one a difficulty and used, and fire alone does two to three times as much to
    /// Nightmare's bosses. Why in Hell: one kind of Travincal's council, the Infector of Souls, Talic, Baal's first wave and
    /// Lister the Tormentor are immune to fire; none of them to cold.
    /// </remarks>
    public static CharacterProfile OrbFireSorceress { get; } = FireSorceress with
    {
        Build = "Fire Sorceress, Orb and Fire Ball after Hell's Den of Evil",
        // (Proven by nothing but the tables' numbers yet.)
        Preview = true,
        Plan = FireSorceress.Plan! with
        {
            Respec = new RespecTrigger(QuestId.Act1DenOfEvil, null, 0) { OnlyOn = Difficulty.Hell },
            GearUntilRespec = true,
            // The points of level 70 or so, 78 with the quests': both spells at 20, Cold Mastery to 10 (what is not immune
            // to cold loses 60 resistance), the rest in Fire Ball's synergy. Frozen Orb's way (Ice Bolt, Ice Blast, Glacial
            // Spike, Blizzard) gets its points as it goes. Then Cold Mastery, and Orb's synergy.
            AfterRespec = FireSorceress.Plan! with
            {
                Respec = null,
                Skills =
                [
                    new(SkillId.Warmth, 1), new(SkillId.FrozenArmor, 1), new(SkillId.Teleport, 1), new(SkillId.StaticField, 1),
                    new(SkillId.FrozenOrb, 20), new(SkillId.ColdMastery, 1), new(SkillId.FireBall, 20), new(SkillId.FireMastery, 1),
                    new(SkillId.ColdMastery, 10), new(SkillId.FireBolt, 20), new(SkillId.ColdMastery, 17), new(SkillId.IceBolt, 20),
                    new(SkillId.FireMastery, 20),
                ],
            },
        },
        Phases =
        [
            // (Ice Bolt last: the cold the character has while the Orb cools down at one immune to fire; with the table of three the character stood
            // 0.6 to 1.2 s between Orbs at Travincal's fire immune Zealots, 17 December 2026.)
            new CombatPhase(SkillId.FrozenOrb, FireSorceress.Style, new SkillTable([SkillId.FrozenOrb, SkillId.FireBall, SkillId.FireBolt, SkillId.IceBolt])
            {
                // (An Orb throws a bolt a frame all round it: five on one target is what the DPS tables count; to be read
                // from the life it takes live.)
                HitsPerCast = new Dictionary<SkillId, double> { [SkillId.FrozenOrb] = 5 }.ToFrozenDictionary(),
            }) { MobilityManaReserve = [SkillId.FrozenOrb, SkillId.FireBall] },
        ],
    };
}
