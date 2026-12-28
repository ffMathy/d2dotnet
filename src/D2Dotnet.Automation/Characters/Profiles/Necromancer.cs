using System.Collections.Frozen;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Characters;

// The Necromancer's build (Profiles.cs tells where the tables came from).
public static partial class Profiles
{
    /// <summary>
    /// A Bone Necromancer, levelled as the guides have it (section 6.2's row, from Maxroll's Necromancer leveling guide, read
    /// 2026-12-11): Teeth from 2, Clay Golem at 6, Amplify Damage, Iron Maiden, Bone Armor at 14, Bone Wall, Corpse Explosion
    /// at 17 and Bone Spear from 18; at 24 the Den of Evil's reset into Corpse Explosion, Bone Spear and
    /// Bone Prison (the guide's comes on reaching Nightmare), then Bone Spear, Bone Prison, Bone Wall and Teeth maxed. Bone Armor and the Clay Golem kept up; a corpse
    /// among the monsters blown up before each attack. Proven live: Osmund played every quest of
    /// Normal with it, Baal killed by level 32 (23 December 2026).
    /// </summary>
    /// <remarks>
    /// (Stage 45 of the architecture's migration. Departures from section 6.2's row, and why: the attack table is today's list
    /// shape, Bone Spear and Teeth by what each does to the target with their points (Bone Spear from its first point on),
    /// with no boss skill of its own; Bone Prison and Bone Wall are in the plan (Bone Prison is the guide's, and needs Bone
    /// Wall) but are not cast: a wall round a boss is a placement no role makes yet; Iron Maiden and Amplify Damage are in
    /// the plan as the guide's, Amplify cast only at a monster their attacks do not hurt (the immunity's curse), Iron Maiden
    /// on bosses; the respec's points beyond what level 24 allows (Bone Spear 7,
    /// Bone Prison 1) go into Bone Wall, so they are spent at once.)
    /// </remarks>
    public static CharacterProfile BoneNecro { get; } = new()
    {
        Class = CharacterClass.Necromancer,
        Build = "Bone Necromancer",
        // From afar, with a clear line, as the Fire Sorceress (RangedPositioning); the wand only without a castable skill.
        Style = new CombatStyle(CombatKind.Ranged, CastRange: 20, MissileHalfWidth: 0.75, MeleeIsFallback: true),
        // Bone Spear (through every monster on its line) from the point at 18 on, Teeth before: the one that does more to the target. A
        // fan of Teeth lands one of them on it (Mephisto lost 8% to ten bursts of Teeth, 27 a tooth, with Bone Spear's 3 points worth 69
        // for the same mana and never cast, the guide's build keeping it at 3 to 26; run3918 13:42:59, 23 December 2026).
        Skills = new SkillTable([SkillId.BoneSpear, SkillId.Teeth])
        {
            HitsPerCast = new Dictionary<SkillId, double> { [SkillId.Teeth] = 1, [SkillId.BoneSpear] = 1 }.ToFrozenDictionary(),
        },
        // A corpse among the monsters blown up before an attack: Bone Spear kills one or two, the blast clears the rest.
        CorpseFollowUp = SkillId.CorpseExplosion,
        // Bone Armor (it soaks melee damage) from their point at 14; the Clay Golem (they slow what they hit and hold them
        // off them) from 6.
        Buffs = [new BuffSpec(SkillId.BoneArmor, StateId.BoneArmor) { Soaks = (StatId.BoneArmor, StatId.BoneArmorMax) }],
        Summons = [new SummonSpec(SkillId.ClayGolem) { Units = [MonsterId.ClayGolem], Shields = true }],
        // On a boss with the golem beside it: its blows come back on it.
        BossCurse = new BuffSpec(SkillId.IronMaiden, StateId.IronMaiden),
        // A synergy of Bone Spear's, maxed for it: cast too, round a pack that runs up.
        PackWall = SkillId.BonePrison,
        Plan = new BuildPlan(
            // Strength as the gear asks (15 is their start); Energy to 35 with the points of levels 2 and 3 (Teeth's mana);
            // Strength to 25 at 12 and 13 and to 47 from 17 (the guide's bursts for Stealth's and Ancient's Pledge's
            // shields and armour); the rest Vitality.
            Stats:
            [
                new StatTarget(StatId.Strength, 15), new StatTarget(StatId.Energy, 35),
                new StatTarget(StatId.Strength, 25) { FromLevel = 12 }, new StatTarget(StatId.Strength, 47) { FromLevel = 17 },
            ],
            RestOfTheStats: StatId.Vitality,
            // Teeth from 2 (the Den of Evil's point too: a point Clay Golem cannot take before 6 goes on to Teeth), Clay
            // Golem at 6, Teeth again to 10, Amplify Damage at 11, Iron Maiden at 12, Teeth at 13, Bone Armor at 14, Bone
            // Wall with Radament's point and 15 and 16, Corpse Explosion at 17, Bone Spear from 18 to 20, then Corpse
            // Explosion with Izual's points and from 21 to 8 (a blast 7 and a half steps wide catches a pack), and from there Bone
            // Spear first: a lone boss leaves no corpses, and each point is a seventh more of what a spear does to it. (With three
            // points Osmund took 7 % off Diablo with five spears, run3924 15:09, 23 December 2026; Maxroll's guide: act bosses are
            // killed with Bone Spear.)
            Skills:
            [
                new(SkillId.Teeth, 4), new(SkillId.ClayGolem, 1), new(SkillId.Teeth, 9), new(SkillId.AmplifyDamage, 1),
                new(SkillId.IronMaiden, 1), new(SkillId.Teeth, 10), new(SkillId.BoneArmor, 1), new(SkillId.BoneWall, 3),
                new(SkillId.CorpseExplosion, 1), new(SkillId.BoneSpear, 3), new(SkillId.CorpseExplosion, 8),
                new(SkillId.BoneSpear, 20), new(SkillId.CorpseExplosion, 20),
            ])
        {
            // At 24 in Normal, where Bone Prison opens: the Den of Evil's reset (Normal's Akara; free, and else never used). Teeth has done
            // its work by then, and eight points of Bone Spear do half as much again as three with the rest in Corpse Explosion. (The guides
            // reset on reaching Nightmare. Osmund had Diablo to kill first, who leaves no corpses to blow up: 10 % of Diablo's life a
            // round at three points of Bone Spear, run3925 15:23-15:24, 23 December 2026; the Ancients and Baal come after.)
            Respec = new RespecTrigger(QuestId.Act1DenOfEvil, Stat: null, Above: 0) { AtLevel = 24, OnlyOn = Difficulty.Normal },
            AfterRespec = new BuildPlan(
                // Strength as the gear asks (their start of 15, then what the worn gear and a clear upgrade ask), the Energy they
                // had; the rest Vitality.
                Stats: [new StatTarget(StatId.Strength, 15), new StatTarget(StatId.Energy, 35)],
                RestOfTheStats: StatId.Vitality,
                // At 24: Corpse Explosion 6 (a blast 6.5 steps wide catches a pack), the Clay Golem, Amplify Damage and Iron Maiden 1,
                // Bone Spear 7 and Bone Prison 1 (their most at 24; Teeth, Bone Armor and Bone Wall on the way), the rest of the
                // points into Bone Wall, a synergy of Bone Spear's; then Bone Spear, Bone Prison, Bone Wall and Teeth maxed.
                Skills:
                [
                    new(SkillId.CorpseExplosion, 6), new(SkillId.ClayGolem, 1), new(SkillId.AmplifyDamage, 1), new(SkillId.IronMaiden, 1),
                    new(SkillId.BoneSpear, 20), new(SkillId.BonePrison, 20), new(SkillId.BoneWall, 20), new(SkillId.Teeth, 20),
                    // Then Bone Spirit, the last of Bone Spear's synergies (Maxroll's Bone Spear Necromancer, read 28 December 2026).
                    new(SkillId.BoneSpirit, 20),
                ]),
        },
        // A magic immune (their Teeth and Bone Spear are magic): a corpse beside it blown up, Amplify Damage on it once a
        // fight (the blast's physical half), else left to the mercenary.
        Immunity = new ImmunityFallback(Curses: [SkillId.AmplifyDamage], Mercenary: true) { AtCorpse = SkillId.CorpseExplosion },
        // The Act 2 Defensive mercenary (Holy Freeze from Nightmare on), as today's KindFor gave a Necromancer.
        Mercenary = new MercenaryPlan(MercenaryKind.Act2Defensive, MercenaryKind.Act2Defensive, MercenaryKind.Act2Defensive, AreaId.LutGholein),
        // A caster: healing in the first two columns, mana in the last two.
        Belt = new BeltLayout(HealingColumns: 2, ManaColumns: 2, RejuvenationColumns: 0),
        UsesMana = true,
        // Their own runewords, from the guides (read 2026-12-16): Maxroll's Necromancer leveling guide (Stealth, Lore, White,
        // Ancients' Pledge, then Rhyme; Ground, Temper and Splendor as options). Picked before what the scoring alone likes
        // (GearEvaluator.GuidePick).
        GuideRunewords = ["Stealth", "Lore", "White", "Ancients' Pledge", "Rhyme", "Ground", "Temper", "Splendor"],
        // (GearEvaluator.NeedsOf's numbers for a Necromancer: 2 life a point of Vitality, 2 mana a point of Energy.)
        LifePerVitality = 2,
        ManaPerEnergy = 2,
        // No Teleport: no mana kept for one.
        MobilityManaReserve = [],
    };
}
