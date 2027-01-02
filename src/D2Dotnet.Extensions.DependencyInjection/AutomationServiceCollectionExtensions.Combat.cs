using Microsoft.Extensions.Logging;
using D2Dotnet.Automation.Steps.Routines;
using System.Collections.Frozen;
using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Movement;
using D2Dotnet.Automation.Navigation;
using D2Dotnet.Automation.Learned;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.Town;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace D2Dotnet.Extensions.DependencyInjection;

// Stage 69 (step 21) of the architecture's migration: the monster reads, the threats, the casts, the class's attack, the fight with
// its tactics in their order and the boss fight, as the SampleBot's Bot.Combat.cs built them.
public static partial class AutomationServiceCollectionExtensions
{
    // What the best healing potion in their belt gives them a second.
    // The life their belt's rejuvenation potions give back at once (their share of their most life, by the tables), read once a
    // second at most, as HealingOf.
    private static Func<MainPlayer, double> RejuvenationReserveOf(IServiceProvider sp)
    {
        var (reader, effects, time) = (sp.Get<GameReader>(), new PotionEffects(sp.Get<GameDatabase>()), sp.Get<IGameClock>().Time);
        Tuple<DateTimeOffset, double>? known = null;
        return character =>
        {
            var now = time.GetUtcNow();
            if (Volatile.Read(ref known) is { } before && (now - before.Item1).Duration() < TimeSpan.FromSeconds(1))
                return before.Item2;
            var most = character.GetStat(StatId.MaxLife) ?? 0;
            var reserve = reader.ReadInventory().Belt.Items.Where(i => i.IsRejuvenationPotion)
                .Sum(i => (effects.Of(i.Class, character.Class)?.AtOnce ?? 0) * most / 100.0);
            Volatile.Write(ref known, Tuple.Create(now, reserve));
            return reserve;
        };
    }

    // Where a build that fights from afar shoots a boss from, clear of its pack.
    // To town for healing potions and back between the rounds of a boss's fight, on the terms of the same errand on the way (the walker's): no portal of the
    // character's standing, and no monster near.
    private static Task<bool> PotionsBeforeBossAsync(IServiceProvider sp, CancellationToken cancellationToken)
    {
        var trips = sp.Get<TownTripCheck>();
        return sp.Get<PortalTracker>().Area is null && trips.WantsPotionTrip()
            && !sp.Get<MonsterQueries>().Enemies(sp.Get<HeartbeatPlayer>().Player().Position, trips.QuietForPotions()).Any()
            ? trips.PotionTripAsync(cancellationToken) : Task.FromResult(false);
    }

    private static Func<MainPlayer, Monster, Point?> ShotSpotOf(IServiceProvider sp) => (player, boss) =>
        ForCombatKinds.RangedKinds.Contains(sp.Get<ICharacterProfileProvider>().For(player).Style.Kind) ? sp.Get<RaiserReach>().Landing(player, boss, sp.Get<IPlayerGrid>().GridHere()) : null;

    private static Func<MainPlayer, double> HealingOf(IServiceProvider sp)
    {
        var (reader, effects) = (sp.Get<GameReader>(), new PotionEffects(sp.Get<GameDatabase>()));
        // (Read once a second at most: an area is weighed pack by pack, and an act's areas one after another. Read for each, the
        // 740 packs of Act 3 had them stand 5 s by the stash, their inventory some 7 ms to read: run 2707. Asked on another thread too, so kept whole.)
        var time = sp.Get<IGameClock>().Time;
        Tuple<DateTimeOffset, CharacterClass, double>? known = null;
        return character =>
        {
            var now = time.GetUtcNow();
            if (Volatile.Read(ref known) is { } before && before.Item2 == character.Class && (now - before.Item1).Duration() < TimeSpan.FromSeconds(1))
                return before.Item3;
            var best = reader.ReadInventory().Belt.Items.Where(i => i.IsHealingPotion).Select(i => effects.Of(i.Class, character.Class)?.Rate ?? 0).DefaultIfEmpty(0).Max();
            Volatile.Write(ref known, Tuple.Create(now, character.Class, best));
            return best;
        };
    }

    private static IServiceCollection AddCombat(this IServiceCollection services)
    {
        services.TryAddSingleton<MonsterSightings>();
        // What the monsters near them are: enemies, worth their experience, immune, deadly, summoners (stage 47: the curses the character
        // cast count in their resistances).
        services.TryAddSingleton(sp => new MonsterQueries(sp.Get<GameReader>(), sp.Get<GameDatabase>(), sp.Get<IActMap>(), sp.Late<IHurtCheck>())
        {
            Curses = sp.Get<CurseMarks>(),
            Pierce = new ResistancePierce(new(() => new SkillDamage(sp.Get<GameDatabase>()))),
            Motion = sp.Get<MonsterMotionTracker>(),
            Sightings = sp.Get<MonsterSightings>(),
            ShootsAndHops = () => sp.ReadCharacter()() is { } character && ForCombatKinds.RangedKinds.Contains(sp.Get<ICharacterProfileProvider>().For(character).Style.Kind)
                && sp.Get<IMovement>().Can(MobilityKind.Blink, new MoveContext(character)) ? character : null,
        });
        // What is round a spot, for the lines of a death or a big blow.
        services.TryAddSingleton(sp => new SceneDescriber(sp.Get<GameReader>(), sp.Get<MonsterQueries>()));
        // The monsters that threaten them walk.
        services.TryAddSingleton(sp => new ThreatTracker(sp.Get<MonsterQueries>(), sp.Get<TargetBlacklist>(), sp.Get<HeartbeatPlayer>(), sp.Get<IPlayerGrid>(),
            sp.Get<IWalkState>(), sp.Get<IGameClock>(), RangedPositioning.MissileHalfWidth)
        {
            Worth = character => sp.Get<Engagement>().Choice(character, ThreatTracker.FightRange),
        });
        // What monsters are to them, by the game's tables and their own stats, and which of them are worth stopping for.
        services.TryAddSingleton(sp => new MonsterStrength(sp.Get<GameDatabase>()));
        services.TryAddSingleton(sp => new MonsterExperience(sp.Get<GameDatabase>()));
        services.TryAddSingleton<ThreatOptions>();
        services.TryAddSingleton<GoldHuntOptions>();
        services.TryAddSingleton(sp => new GoldHunt(sp.Get<IGameClock>(), sp.Get<GoldHuntOptions>())
            { Difficulty = () => sp.Get<IActMap>().KnownAct?.Difficulty, LittleHurt = LittleHurt(sp) });
        services.TryAddSingleton<IThreatAssessment>(sp => new ThreatAssessment(sp.Get<GameDatabase>(), sp.Get<MonsterStrength>(), sp.Get<IActMap>(), sp.Get<MonsterQueries>(),
            sp.Get<ICharacterProfileProvider>(), HealingOf(sp), sp.Get<ThreatOptions>())
            { Measured = sp.Get<FoughtPlaces>().Measured, MeasuredKind = sp.Get<FoughtKinds>().Measured, StrikeShare = sp.Get<StrikeShares>().Of });
        services.TryAddSingleton(sp => new Engagement(sp.Get<IThreatAssessment>(), sp.Get<MonsterQueries>(), sp.Get<FieldMode>(), sp.Get<IWalkState>())
        {
            HuntFights = (me, monster) => sp.Get<GoldHunt>() is { On: true } hunt && !hunt.PassesBy(me, monster),
            MeetsOnFoot = (me, monster) => !sp.Get<IMovement>().Can(MobilityKind.Blink, new MoveContext(me))
                && (sp.Get<IPlayerGrid>().KnownGrid is not { } grid || grid.IsLineClear(me.Position, monster.Position, RangedPositioning.MissileHalfWidth)),
        });
        // The fire on the ground and the lightning; where the character stands for a clear shot.
        services.TryAddSingleton(sp => new HazardService(sp.Get<GameReader>(), sp.Get<HeartbeatPlayer>(), sp.Get<IPlayerGrid>(), sp.Get<IMovement>(),
            sp.Get<IActivityReporter>(), sp.Get<IGameClock>(), sp.Log<HazardService>(), sp.Get<ICharacterProfileProvider>())
        {
            Steps = sp.Get<StepScope>(),
            Monsters = sp.Get<MonsterQueries>(),
            Difficulty = () => sp.Get<IActMap>().KnownAct?.Difficulty ?? Difficulty.Normal,
            HopIsDear = p => sp.Get<SkillMana>().IsDearHop(p, SkillId.Teleport),
            Casts = sp.Get<TeleportPlanner>(),
            ComesClose = p => sp.Get<CastReach>().ComesClose(p),
            Portal = p => PortalOnFoot(sp, p),
            // (Only while the walk is under way, and by the stride it takes now: each lasts 2.5 s at the most.)
            Way = () => sp.Get<Walker>().WalkingTo is not null && sp.Get<WalkMobility>() is var walk && sp.Get<IGameClock>().Time.GetUtcNow().UtcDateTime - walk.RouteAt < TimeSpan.FromSeconds(2.5) ? walk.Route : [],
        });
        // How far the character casts: the reach of the skill the character would use, from the game's tables (the attack asked late: it is made after the fight's parts).
        services.TryAddSingleton(sp =>
        {
            var attack = sp.Late<IAttackStrategy>();
            return new CastReach(sp.Get<ICharacterProfileProvider>(), () => sp.Get<GameDatabase>().SkillTraits, () => attack.Value)
            {
                TrapsSee = trap => TrapPlacement.Reach(sp.Get<GameDatabase>(), trap),
                TrapDoesNothing = (player, monster, trap) => TrapPlacement.DoesNothingTo(sp.Get<MonsterQueries>(), player, monster, trap),
                Difficulty = () => sp.Get<IActMap>().KnownAct?.Difficulty,
                Mana = sp.Get<SkillMana>(),
                Weapons = sp.Get<WeaponSkills>(),
            };
        });
        services.TryAddSingleton(sp => new RangedPositioning(sp.Get<HazardService>(), sp.Get<HeartbeatPlayer>(), sp.Get<IActMap>(), sp.Get<MonsterQueries>()) { Reach = sp.Get<CastReach>() });
        // The clear of the enemies near them, the summoners first.
        // Which monsters shoot from afar, and so never come to the character: one answer for the tactics that wait, walk up or hide.
        services.TryAddSingleton(sp => new Shooters(sp.Get<MonsterStrength>(), sp.Get<GameDatabase>(), sp.Get<IActMap>()));
        services.TryAddSingleton<ITargetSelector>(sp => new SummonersFirstSelector(sp.Get<MonsterQueries>()) { Logger = sp.Log<SummonersFirstSelector>(), Reach = sp.Get<RaiserReach>(), Blasts = sp.Get<SkillCooldowns>(), Shots = sp.Get<ShotsInFlight>(), Beyond = sp.Get<IThreatAssessment>().IsBeyond, SecondsToKill = sp.Get<IThreatAssessment>() is ThreatAssessment threats ? threats.SecondsToKill : null });
        services.TryAddSingleton(sp => new AreaClearer(sp.Get<MonsterQueries>(), sp.Get<TargetBlacklist>(), sp.Get<ITargetSelector>(), sp.Get<HeartbeatPlayer>(),
            sp.Get<IPlayerGrid>(), sp.Get<IWalkState>(), sp.Get<Wolverine.IMessageBus>(), sp.Get<IActivityReporter>()) { Steps = sp.Get<StepScope>(), Reader = sp.Get<GameReader>(), Way = () => sp.Get<WalkMobility>().Route, ByTheDead = sp.Get<DeathTraps>(), Blasts = sp.Get<CorpseExplosionFollowUp>(), Curse = sp.Get<WeakenTheImmune>(), HoldAura = ct => sp.Get<IBuffStrategy>().KeepUpAsync(BuffMoment.BeforeBoss, ct), ShutDoor = (from, to) => sp.Get<DoorService>().ClosedDoorOnLine(from, to) is not null, Vitals = sp.Get<VitalsHistory>(), Leave = sp.Get<FightLeave>(), Vain = sp.Get<StandInVain>(), Raisers = sp.Get<RaiserReach>(), Engagement = sp.Get<Engagement>(), Hunt = sp.Get<GoldHunt>(), Mercenary = sp.GetService<MercenaryState>(), BringBack = () => sp.Get<MercenaryService>().BringBackAgainstImmunes(), LedOffHere = () => sp.Get<HeartbeatPlayer>().Player().Area == AreaId.ChaosSanctuary && sp.Get<LeadOff>().Knows, Movement = sp.Get<IMovement>(), Logger = sp.Log<AreaClearer>(), Clock = sp.Get<IGameClock>(), Reach = sp.Get<CastReach>(), Share = sp.Get<LifeShare>(), BeltDry = () => BeltRunsDry.NeedsRefill(sp.Get<GameReader>().ReadInventory()) });
        services.TryAddRole<INearbyFight, AreaClearer>();

        // One cast at themselves, a unit or a spot (a buff, a curse, a summon, a trap; stage 43), and a curse cast from the
        // weapon swap's charges (stage 47: the Amazon's Wand of Lower Resistance).
        services.TryAddSingleton(sp => new SkillCast(sp.Get<ISkillCaster>(), sp.Get<IScreenAim>(), sp.Get<IUnitTargeter>(), sp.Get<SkillKeyBinder>(), sp.Get<IGameInput>(),
            sp.Get<IGameClock>()) { Aims = sp.Get<AttackAims>(), Character = sp.Get<HeartbeatPlayer>().Player });
        // Where each attack is aimed, told for the overlay's lines to their targets.
        services.TryAddSingleton(sp => new AttackAims(sp.Get<IAutomationEvents>(), () => sp.Get<GameDatabase>().SkillTraits));
        services.TryAddSingleton(sp => new WeaponSwapCast(sp.Get<GameReader>(), sp.Get<HeartbeatPlayer>(), sp.Get<IGameInput>(), sp.Get<ISkillHotkeys>(),
            sp.Get<ISkillCaster>(), sp.Get<SkillCast>(), sp.Get<IGameClock>(), sp.Log<WeaponSwapCast>()));

        // Their profile's buffs and summons, kept up (stage 43), and its fight buffs, cast round them before an attack (the
        // Druid's Hurricane; stage 48).
        services.TryAddSingleton<IBuffStrategy>(sp => new ProfileBuffs(sp.Get<HeartbeatPlayer>(), sp.Get<SkillMana>(), sp.Get<SkillCast>(), sp.Get<IGameClock>(),
            sp.Get<IActivityReporter>(), sp.Log<ProfileBuffs>(), sp.Get<ICharacterProfileProvider>()) { Steps = sp.Get<StepScope>(), Monsters = sp.Get<MonsterQueries>(), Bodies = sp.Get<GameReader>(),
            CastInTown = skill => sp.Get<GameDatabase>().SkillTraits.Find(skill)?.InTown == true,
            Lasts = (player, skill) => sp.Get<GameDatabase>().SkillLengths.Of(skill, SkillLevels.Total(sp.Get<GameDatabase>(), player, skill),
                s => player.Skills.TryGetValue(s, out var fed) ? fed.Learned : 0) });
        services.TryAddSingleton<ISummonStrategy>(sp => new ProfileSummons(sp.Get<GameReader>(), sp.Get<MonsterQueries>(), sp.Get<HeartbeatPlayer>(), sp.Get<SkillMana>(),
            sp.Get<SkillCast>(), sp.Get<IActivityReporter>(), sp.Log<ProfileSummons>(), sp.Get<ICharacterProfileProvider>()) { Steps = sp.Get<StepScope>(), Grid = () => sp.Get<IPlayerGrid>().GridHere(), Time = sp.Get<IGameClock>().Time,
            CastInTown = skill => sp.Get<GameDatabase>().SkillTraits.Find(skill)?.InTown == true });
        services.TryAddSingleton(sp => new FightBuffs(sp.Get<SkillMana>(), sp.Get<SkillCast>(), sp.Get<IGameClock>().Time, sp.Get<IActivityReporter>(), sp.Log<FightBuffs>(),
            sp.Get<ICharacterProfileProvider>()) { Steps = sp.Get<StepScope>(), EachShotCounts = sp.Get<MonsterQueries>().BlastRunsUp });
        // A corpse among the monsters blown up before an attack, and beside one their attacks do not hurt (stage 45).
        services.TryAddSingleton(sp => new CorpseExplosionFollowUp(sp.Get<GameReader>(), sp.Get<MonsterQueries>(), sp.Get<SkillMana>(), sp.Get<SkillCast>(),
            sp.Get<IActivityReporter>(), sp.Log<CorpseExplosionFollowUp>(), sp.Get<ICharacterProfileProvider>()) { Steps = sp.Get<StepScope>(), Damage = sp.Get<SkillOnTarget>(), Curse = sp.Get<WeakenTheImmune>() });
        // The curse on what only the mercenary or the blasts of the dead can hurt.
        services.TryAddSingleton(sp => new WeakenTheImmune(sp.Get<GameDatabase>(), sp.Get<SkillMana>(), sp.Get<SkillCast>(), sp.Get<ICharacterProfileProvider>(), sp.Get<IGameClock>(), sp.Get<StepScope>(),
            sp.Log<WeakenTheImmune>()) { Reach = sp.Get<CastReach>() });
        // The trap that blows up the dead: beside a trapper's others, and among the monsters those do not hurt.
        services.TryAddSingleton(sp => new DeathTraps(sp.Get<GameReader>(), sp.Get<MonsterQueries>(), sp.Get<IPlayerGrid>(), sp.Get<SkillMana>(), sp.Get<SkillCast>(),
            sp.Get<IGameClock>().Time, sp.Get<ICharacterProfileProvider>(), sp.Get<StepScope>(), sp.Log<DeathTraps>()));
        // The Sorceress's Meteor, beside their attacks and at a pack where a teleport lands (the walk's IPackOpener).
        services.TryAddSingleton(sp => new SorceressMeteorTactics(sp.Get<MonsterQueries>(), sp.Get<HeartbeatPlayer>(), sp.Get<SkillMana>(),
            sp.Get<IScreenAim>(), sp.Get<SkillKeyBinder>(), sp.Get<ISkillCaster>(), sp.Get<IGameInput>(), sp.Get<IGameClock>(), sp.Get<MonsterMotionTracker>(),
            sp.Log<SorceressMeteorTactics>()) { Damage = sp.Get<SkillOnTarget>(), Cooldowns = sp.Get<SkillCooldowns>(), Line = sp.Get<SpotLine>(), Aims = sp.Get<AttackAims>() });
        services.TryAddSingleton(sp => new SpotLine(() => sp.Get<GameDatabase>().SkillTraits, sp.Get<IPlayerGrid>()));
        services.TryAddSingleton(sp => new SkillCooldowns(sp.Get<IGameClock>().Time, () => sp.Get<GameDatabase>().SkillTraits)
        {
            StateShown = () => sp.Get<HeartbeatPlayer>().Player().States.Contains(StateId.Cooldown),
        });
        services.TryAddSingleton(sp => new AreaPrecast(sp.Get<HeartbeatPlayer>(), sp.Get<SkillTableAttack>(), sp.Get<CrowdBlast>()) { Reach = sp.Get<CastReach>(), Traps = sp.Get<TrapsAhead>(), Hammers = sp.Get<HammersAhead>(), Potion = () => sp.Get<FieldUpkeep>().DrinkManaAhead() });
        // A Hammerdin's hammers, thrown where Baal's next wave comes out.
        services.TryAddSingleton(sp => new HammersAhead(sp.Get<HeartbeatPlayer>(), sp.Get<SkillMana>(), sp.Get<ISkillCaster>(), sp.Get<SkillCast>(), sp.Get<IScreenAim>(), sp.Get<IGameInput>(),
            sp.Get<IGameClock>(), sp.Get<ICharacterProfileProvider>(), sp.Get<StepScope>(), sp.Log<HammersAhead>()) { Potion = () => sp.Get<FieldUpkeep>().DrinkManaAhead() });
        // A trapper's traps, laid before what is about to come (the Ancients, a seal's boss, Baal's waves).
        services.TryAddSingleton(sp => new TrapsAhead(sp.Get<GameReader>(), sp.Get<HeartbeatPlayer>(), sp.Get<IPlayerGrid>(), sp.Get<SkillMana>(), sp.Get<SkillCast>(),
            sp.Get<ICharacterProfileProvider>(), sp.Get<StepScope>(), sp.Log<TrapsAhead>()));
        services.TryAddSingleton<CrowdBlastOptions>();
        services.TryAddSingleton(sp => new CrowdBlast(sp.Get<GameReader>(), sp.Get<MonsterQueries>(), sp.Get<MonsterMotionTracker>(), sp.Get<HeartbeatPlayer>(), sp.Get<SkillMana>(),
            sp.Get<ISkillCaster>(), sp.Get<SkillKeyBinder>(), sp.Get<IScreenAim>(), sp.Get<IGameInput>(), sp.Get<IGameClock>(), sp.Get<SkillCooldowns>(), sp.Get<CrowdBlastOptions>(),
            sp.Log<CrowdBlast>())
        {
            Line = sp.Get<SpotLine>(), Aims = sp.Get<AttackAims>(), Shots = sp.Get<ShotsInFlight>(), Landings = sp.Get<BlinkLandings>(), Grid = sp.Get<IPlayerGrid>(),
            Damage = new(() => new SkillDamage(sp.Get<GameDatabase>())), Profiles = sp.Get<ICharacterProfileProvider>(),
            InHarmsWay = me => HazardService.InFire(me.Position, sp.Get<HazardService>().GroundFire()),
        });
        services.TryAddRole<IPackOpener, SorceressMeteorTactics>();

        // The class's attack: the skill table, with the fight buffs first, then the Meteor and the Corpse Explosion (each
        // does nothing for a build without its skill). The attack and its Meteor share one motion tracker.
        services.TryAddSingleton(sp => new SkillOnTarget(sp.Get<GameDatabase>(), sp.Get<MonsterQueries>(), () => sp.Get<IActMap>().KnownAct?.Difficulty ?? Difficulty.Normal));
        services.TryAddSingleton(sp => new ShotsInFlight(sp.Get<SkillOnTarget>(), sp.Get<SkillCooldowns>(), sp.Get<GameReader>(), sp.Get<SkillMana>(), sp.Get<IGameClock>().Time,
            () => sp.Get<GameDatabase>().SkillTraits, sp.Log<ShotsInFlight>()) { Motion = sp.Get<MonsterMotionTracker>() });
        services.TryAddSingleton(sp => new NearlyDead(sp.Get<SkillOnTarget>(), sp.Get<SkillMana>(), sp.Get<ICharacterProfileProvider>(), sp.Get<IGameClock>()) { Vitals = sp.Get<VitalsHistory>() });
        services.TryAddSingleton(sp => new BlastAboutToLand(sp.Get<MonsterQueries>(), sp.Get<SkillCooldowns>(), sp.Get<VitalsHistory>(), sp.Get<IGameClock>()));
        services.TryAddSingleton(sp => new SkillEconomy(sp.Get<SkillOnTarget>(), sp.Get<MonsterQueries>(), sp.Get<SkillMana>()) { OnItsWay = sp.Get<ShotsInFlight>().ExpectedOfShots });
        services.TryAddSingleton(sp => new SkillTableAttack(sp.Get<GameReader>(), sp.Get<MonsterQueries>(), sp.Get<HeartbeatPlayer>(), sp.Late<IFieldUpkeep>(), sp.Get<IScreenAim>(),
            sp.Get<IUnitTargeter>(), sp.Get<SkillMana>(), sp.Get<SkillKeyBinder>(), sp.Get<ISkillCaster>(), sp.Get<IGameInput>(), sp.Get<IGameClock>(), sp.Get<FlinchWatch>(),
            sp.Get<MonsterMotionTracker>(), new AttackTacticsChain(sp.Get<FightBuffs>(), sp.Get<CrowdBlast>(), sp.Get<SorceressMeteorTactics>(), sp.Get<CorpseExplosionFollowUp>()),
            sp.Log<SkillTableAttack>(), sp.Get<ICharacterProfileProvider>(),
            new MeleeSwing(sp.Get<GameReader>(), sp.Get<HeartbeatPlayer>(), sp.Get<IScreenAim>(), sp.Get<IUnitTargeter>(), sp.Get<SkillKeyBinder>(), sp.Get<ISkillCaster>(),
                sp.Get<IGameInput>(), sp.Get<IGameClock>()),
            sp.Get<WeaponSkills>())
        {
            Casts = sp.Get<SkillCooldowns>(),
            Economy = sp.Get<SkillEconomy>(),
            Hits = sp.Get<SkillOnTarget>(),
            Finisher = sp.Get<NearlyDead>(),
            Shots = sp.Get<ShotsInFlight>(),
            Aims = sp.Get<AttackAims>(),
            Traps = sp.Get<SkillCast>(),
            Grid = sp.Get<IPlayerGrid>(),
            Lead = new ShotLead(() => sp.Get<GameDatabase>().SkillTraits, sp.Get<MonsterMotionTracker>(), sp.Get<GameReader>(), sp.Get<IPlayerGrid>(), sp.Get<IGameClock>().Time, sp.Log<ShotLead>()),
            Damage = new(() => new SkillDamage(sp.Get<GameDatabase>())),
        });
        services.TryAddSingleton<LifeShareOptions>();
        services.TryAddSingleton(sp => new LifeShare(sp.Get<GameDatabase>(), sp.Get<MonsterQueries>(), sp.Get<IActMap>(), sp.Get<SkillMana>(), sp.Get<SkillOnTarget>(), sp.Get<SkillCast>(), sp.Get<CrowdBlast>(),
            sp.Get<ICharacterProfileProvider>(), sp.Get<IActivityReporter>(), sp.Get<IGameClock>(), sp.Get<LifeShareOptions>(), sp.Log<LifeShare>()) { Steps = sp.Get<StepScope>() });
        services.TryAddRole<IAttackStrategy, SkillTableAttack>();
        services.TryAddRole<IHurtCheck, SkillTableAttack>();

        // What the character does against a monster immune to their attack: their profile's fallbacks, with the mana for them, a corpse beside
        // the target, the curse on the weapon swap.
        services.TryAddSingleton<IImmunityPolicy>(sp =>
        {
            var (mana, swap) = (sp.Get<SkillMana>(), sp.Get<WeaponSwapCast>());
            return new ProfileImmunityPolicy((character, skill) => mana.CanCast(character, skill, false), sp.Get<ICharacterProfileProvider>(),
                sp.Get<CorpseExplosionFollowUp>().TakeCorpseNear, (_, skill) => swap.OnSwap(skill));
        });

        // The fight of one monster: the tactics in order each tick, the attack on the target last.
        services.TryAddSingleton(sp => new FightEngine(sp.Get<GameReader>(), sp.Get<GameDatabase>(), sp.Get<MonsterQueries>(), sp.Get<TargetBlacklist>(), sp.Get<HeartbeatPlayer>(),
            sp.Get<IPlayerGrid>(), sp.Get<ProofTrail>(), sp.Get<IScreenshots>(), sp.Late<IFieldUpkeep>(), sp.Late<IMercenaryKindCheck>(), sp.Get<IAttackStrategy>(),
            sp.Get<IActivityReporter>(), sp.Get<IGameClock>(), FightTactics(sp), sp.Log<FightEngine>(), sp.Get<FightLeave>())
        {
            Steps = sp.Get<StepScope>(),
            Names = sp.Get<GameDatabase>().Localization,
            Reach = sp.Get<CastReach>(),
            Selector = sp.Get<ITargetSelector>() as SummonersFirstSelector,
        });
        services.TryAddSingleton<FightLeave>();
        services.TryAddSingleton(sp => new StandInVain
        {
            KeepsGame = () => sp.Get<D2Dotnet.Automation.Goals.GameWorthKeeping>() is var game && (game.BossWaits || game.FightUnderWay) || sp.Get<D2Dotnet.Automation.Quests.Act4.ChaosSanctuaryProgress>().KeepsGame,
        });
        services.TryAddSingleton(sp =>
        {
            var (planner, movement) = (sp.Get<TeleportPlanner>(), sp.Get<IMovement>());
            return new RaiserReach(sp.Get<MonsterQueries>(), sp.Get<HazardService>(), character => movement.Can(MobilityKind.Blink, new MoveContext(character)), planner.Reaches) { Time = sp.Get<IGameClock>().Time, Vitals = sp.Get<VitalsHistory>(), Reach = sp.Get<CastReach>(), Shoots = sp.Get<Shooters>().Shoots, Generation = sp.Get<GameStateGeneration>(), Log = sp.Log<RaiserReach>() is { } log ? line => log.LogInformation("{Line}", line) : null };
        });
        services.TryAddRole<IMonsterFight, FightEngine>();

        // A boss fought until dead: in an act boss's level with a town portal standing first.
        services.TryAddSingleton(sp => new LeadOff(sp.Get<MonsterQueries>(), sp.Get<HeartbeatPlayer>(), sp.Get<IPlayerGrid>(), sp.Get<IMovement>(), sp.Get<IActivityReporter>(),
            sp.Get<IGameClock>(), sp.Log<LeadOff>()) { Steps = sp.Get<StepScope>(), Casts = sp.Get<TeleportPlanner>(), Walked = sp.Get<WalkedGround>() });
        services.TryAddSingleton(sp => new MercenaryBossFight(sp.Get<GameReader>(), sp.Get<MonsterQueries>(), sp.Get<HeartbeatPlayer>(), sp.Get<IPlayerGrid>(), sp.Get<Wolverine.IMessageBus>(),
            sp.Get<ICharacterProfileProvider>(), sp.Get<IActivityReporter>(), sp.Get<IGameClock>(), sp.Log<MercenaryBossFight>()) { Steps = sp.Get<StepScope>(), Kept = sp.Get<D2Dotnet.Automation.Town.MercenaryState>(), Share = sp.Get<LifeShare>(), Curse = sp.Get<WeakenTheImmune>(), Lead = sp.Get<LeadOff>(), Blacklist = sp.Get<TargetBlacklist>() });
        // A boss nothing else of theirs hurts, with the blasts of the dead.
        services.TryAddSingleton(sp => new BlastBossFight(sp.Get<GameReader>(), sp.Get<MonsterQueries>(), sp.Get<HeartbeatPlayer>(), sp.Get<IPlayerGrid>(), sp.Get<Wolverine.IMessageBus>(),
            sp.Get<ICharacterProfileProvider>(), sp.Get<DeathTraps>(), sp.Get<CorpseExplosionFollowUp>(), sp.Get<SkillMana>(), sp.Get<SkillCast>(), sp.Get<StepScope>(), sp.Get<IGameClock>(),
            sp.Log<BlastBossFight>()) { Curse = sp.Get<WeakenTheImmune>(), Blacklist = sp.Get<TargetBlacklist>() });
        services.TryAddSingleton(sp => new AwayFromTheCorpseBlower(sp.Get<MonsterQueries>(), sp.Get<IMovement>(), sp.Get<HeartbeatPlayer>(), sp.Get<IGameClock>(), sp.Get<ICharacterProfileProvider>(), sp.Get<StepScope>(),
            sp.Log<AwayFromTheCorpseBlower>()));
        services.TryAddSingleton(sp => new BossFighter(sp.Get<HeartbeatPlayer>(),
        [
            new PortalFirstBossTactic(sp.Get<GameReader>(), sp.Get<MonsterQueries>(), sp.Get<HeartbeatPlayer>(), sp.Get<IPlayerGrid>(), sp.Get<Wolverine.IMessageBus>(), sp.Get<ProofTrail>(),
                sp.Get<ITownPortalHere>(), sp.Get<RetreatOptions>().HitAndRunAreas.ToFrozenSet(), sp.Get<IGameClock>(), sp.Log<PortalFirstBossTactic>(), sp.Get<MercenaryBossFight>())
                { Tracker = sp.Get<D2Dotnet.Automation.Town.PortalTracker>(), Blacklist = sp.Get<TargetBlacklist>(), Restock = ct => PotionsBeforeBossAsync(sp, ct), HardlyHurt = sp.Get<IThreatAssessment>().IsBeyond, LeadsGuardsOff = (player, grid) => sp.Get<AwayFromTheCorpseBlower>().CanLead(player, grid), BeyondThisGame = sp.Get<IThreatAssessment>().IsBeyondThisGame, ByTheDead = sp.Get<BlastBossFight>(), BringBack = () => sp.Get<D2Dotnet.Automation.Town.MercenaryService>().BringBackBeforeBoss(), ShotSpot = ShotSpotOf(sp), Movement = sp.Get<IMovement>(), Lead = sp.Get<LeadOff>() },
            new PlainBossTactic(sp.Get<GameReader>(), sp.Get<MonsterQueries>(), sp.Get<HeartbeatPlayer>(), sp.Get<IPlayerGrid>(), sp.Get<Wolverine.IMessageBus>(), sp.Get<ProofTrail>(),
                sp.Get<IGameClock>(), sp.Log<PlainBossTactic>(), sp.Get<MercenaryBossFight>())
                { Blacklist = sp.Get<TargetBlacklist>(), Restock = ct => PotionsBeforeBossAsync(sp, ct), HardlyHurt = sp.Get<IThreatAssessment>().IsBeyond, LeadsGuardsOff = (player, grid) => sp.Get<AwayFromTheCorpseBlower>().CanLead(player, grid), BeyondThisGame = sp.Get<IThreatAssessment>().IsBeyondThisGame, ByTheDead = sp.Get<BlastBossFight>(), BringBack = () => sp.Get<D2Dotnet.Automation.Town.MercenaryService>().BringBackBeforeBoss(), ShotSpot = ShotSpotOf(sp), Movement = sp.Get<IMovement>(), Lead = sp.Get<LeadOff>() },
        ], sp.Get<IBuffStrategy>(), sp.Get<ISummonStrategy>())
        {
            Steps = sp.Get<StepScope>(), Mercenary = sp.Get<D2Dotnet.Automation.Town.MercenaryService>(), Monsters = sp.Get<MonsterQueries>(),
            // (Just back through their portal; or a twentieth of their life gone within the last second.)
            AtOnce = () => sp.Get<D2Dotnet.Automation.Town.TownPortalService>().SinceArrival < TimeSpan.FromSeconds(3) || sp.Get<VitalsHistory>().HighestWithin(sp.Get<IGameClock>().Time.GetUtcNow().UtcDateTime, TimeSpan.FromSeconds(1), 0) - (sp.Get<HeartbeatPlayer>().Player().LifePercent ?? 100) >= 5,
        });
        services.TryAddRole<IBossFight, BossFighter>();
        // The one summon at the boss, the fight's tactic and the first thing done at a portal beside one (its last cast counts for both).
        services.TryAddSingleton(sp => new SummonAtTheBoss(sp.Get<GameReader>(), sp.Get<SkillMana>(), sp.Get<SkillCast>(), sp.Get<ICharacterProfileProvider>(),
            sp.Get<IGameClock>(), sp.Get<StepScope>(), sp.Log<SummonAtTheBoss>()));
        // The one blinding of a crowd, the fight's tactic and the first thing done on coming out of a portal among one (its last cast counts for both).
        services.TryAddSingleton(sp => new BlindTheCrowd(sp.Get<MonsterQueries>(), sp.Get<SkillMana>(), sp.Get<SkillCast>(), sp.Get<ICharacterProfileProvider>(),
            sp.Get<IGameClock>(), sp.Get<StepScope>(), sp.Log<BlindTheCrowd>()));
        // The one stun of a crowd, the fight's tactic and the first thing done before a portal home among one.
        services.TryAddSingleton(sp => new StunTheCrowd(sp.Get<MonsterQueries>(), sp.Get<SkillMana>(), sp.Get<SkillCast>(), sp.Get<ICharacterProfileProvider>(),
            sp.Get<IGameClock>(), sp.Get<StepScope>(), sp.Log<StunTheCrowd>()));
        services.TryAddSingleton(sp => new PushAside(sp.Get<SkillMana>(), sp.Get<SkillCast>(), sp.Get<ICharacterProfileProvider>(), sp.Get<StepScope>(), sp.Log<PushAside>())
        {
            StandsFirm = m => sp.Get<MonsterQueries>().StandsFirm(m),
        });
        return services;
    }

    // The tactics of a fight in their order (stages 35, 36 and 43): the first rules, then the rest of the old loop; a ranged
    // build's are turned off for a melee or stationary build (ForCombatKinds).
    private static IFightTactic[] FightTactics(IServiceProvider sp)
    {
        var (monsters, hazards, movement, reporter, clock, player, profiles) = (sp.Get<MonsterQueries>(), sp.Get<HazardService>(), sp.Get<IMovement>(), sp.Get<IActivityReporter>(),
            sp.Get<IGameClock>(), sp.Get<HeartbeatPlayer>(), sp.Get<ICharacterProfileProvider>());
        var (walking, acts, attack, positioning, mana, cast) = (sp.Get<IStraightWalk>(), sp.Get<IActMap>(), sp.Get<IAttackStrategy>(), sp.Get<RangedPositioning>(),
            sp.Get<SkillMana>(), sp.Get<SkillCast>());
        var traps = new TrapsAtWork(sp.Get<GameReader>(), mana, profiles) { Grid = sp.Get<IPlayerGrid>(), Monsters = monsters };
        var raisers = sp.Get<RaiserReach>();
        var shooters = sp.Get<Shooters>();
        var (swap, hop) = (sp.Get<WeaponSwapCast>(), sp.Get<TeleportPlanner>().Options.Hop);
        var runners = new LetRunnersCome(monsters, reporter, clock) { Steps = sp.Get<StepScope>() };
        var cover = new TakeCover(monsters, sp.Get<MonsterStrength>(), sp.Get<GameDatabase>(), acts, movement, clock, reporter, sp.Log<TakeCover>())
        {
            // (Ended after 3 s: a cap for a way that something blocks, some two seconds' run long; and as soon as the armour that soaks blows is to be cast anew.)
            Walk = async (grid, to, token) =>
            {
                var until = clock.Time.GetUtcNow() + TimeSpan.FromSeconds(3);
                await sp.Get<Wolverine.IMessageBus>().InvokeAsync(new D2Dotnet.Automation.Navigation.WalkTo(grid, to, ArriveWithin: 1, Fight: false,
                    Until: () => clock.Time.GetUtcNow() >= until || sp.Get<FightBuffs>().IsArmourDue(player.Player()), What: "a corner to stand behind"), token).ConfigureAwait(false);
            },
            Blacklist = sp.Get<TargetBlacklist>(), Selector = sp.Get<ITargetSelector>() as SummonersFirstSelector, Blinks = (me, to) => movement.Can(MobilityKind.Blink, new MoveContext(me)) && sp.Get<TeleportPlanner>().Reaches(me.Position, to) && !HazardService.InFire(to, hazards.GroundFire()), TrapsWork = traps.On, Profiles = profiles, Steps = sp.Get<StepScope>(), Vitals = sp.Get<VitalsHistory>() };
        var intoReach = new MoveIntoReach(movement, player, reporter, sp.Log<MoveIntoReach>(), profiles) { Steps = sp.Get<StepScope>(), Monsters = monsters, Time = clock.Time, Portal = p => PortalOnFoot(sp, p) };
        var layTraps = new LayTraps(sp.Get<GameReader>(), mana, cast, clock, reporter, sp.Log<LayTraps>(), profiles)
            { Steps = sp.Get<StepScope>(), Monsters = monsters, Character = player.Player, InFire = () => HazardService.InFire(player.Player().Position, hazards.GroundFire()) };
        var walls = new WallThePack(monsters, mana, cast, profiles, clock, sp.Get<StepScope>(), sp.Log<WallThePack>()) { Shooters = shooters };
        return
        [
            new BreakOut(monsters, attack, movement, reporter, clock, sp.Log<BreakOut>())
            {
                Steps = sp.Get<StepScope>(), WayOut = token => sp.Get<D2Dotnet.Automation.Town.TownPortalService>().OpenWithinBarsAsync(token) },
            new LightningDodge(hazards) { Profiles = profiles },
            new ForCombatKinds(new DeathNovaDodge(monsters, sp.Get<GameDatabase>().Missiles.Values, movement, reporter, sp.Log<DeathNovaDodge>())
            {
                Steps = sp.Get<StepScope>(), NextCastKills = (me, m) => sp.Get<NearlyDead>().ByTheNextCast(me, m, sp.Get<ShotsInFlight>().Expected(me, m)),
                Weighed = (me, m) => sp.Get<NearlyDead>().Weighed(me, m, sp.Get<ShotsInFlight>().Expected(me, m)) }, profiles, ForCombatKinds.RangedKinds),
            new ArmourFirst(sp.Get<FightBuffs>(), monsters),
            new CorpsesFirst(sp.Get<CorpseExplosionFollowUp>(), clock) { Walls = walls },
            new FirstCorpse(sp.Get<CorpseExplosionFollowUp>(), attack, (me, m) => !sp.Get<ShotsInFlight>().Enough(me, m) && sp.Get<NearlyDead>().ByTheNextCast(me, m, sp.Get<ShotsInFlight>().Expected(me, m)) == true,
                clock, sp.Get<StepScope>()),
            new FireStep(hazards),
            new ImmuneTarget(monsters, sp.Get<IImmunityPolicy>(), cast, sp.Log<ImmuneTarget>(), swap, sp.Get<CurseMarks>()),
            new CurseEvasion(monsters, hazards, acts, movement, reporter, clock, sp.Log<CurseEvasion>(), sp.Get<TeleportPlanner>(), sp.Get<WalkedGround>()) { Steps = sp.Get<StepScope>() },
            new BeltRunsDry(sp.Get<GameReader>(), sp.Get<Wolverine.IMessageBus>(), clock) { Profiles = profiles, Monsters = sp.Get<MonsterQueries>(), Movement = movement },
            new PotionsWhileClear(monsters, () => sp.Get<TownTripCheck>().OutOfPotions(), ct => sp.Get<TownTripCheck>().PotionTripAsync(ct)),
            sp.Get<BlindTheCrowd>(),
            sp.Get<StunTheCrowd>(),
            new ThrowTheStrongBack(monsters, sp.Get<PushAside>(), clock, sp.Log<ThrowTheStrongBack>()) { TrapsWork = traps.On },
            walls,
            new CurseFromTheSwap(sp.Get<CurseMarks>(), profiles, clock, sp.Get<StepScope>(), sp.Log<CurseFromTheSwap>())
            {
                OnSwap = swap.OnSwap, OwnHands = swap.OwnHandsAsync, Cast = (m, curse, token) => swap.AtUnitAsync(m, curse, "CurseFromTheSwap", token),
                SecondsToKill = (me, m) => sp.Get<IThreatAssessment>() is ThreatAssessment threat ? threat.SecondsToKill(me, m) : 0,
                Near = monsters.Enemies,
            },
            new CurseTheBoss(sp.Get<GameReader>(), mana, cast, profiles, clock, sp.Get<StepScope>(), sp.Log<CurseTheBoss>()),
            new WayOutKeptNear(ct => sp.Get<D2Dotnet.Automation.Town.TownPortalService>().BringPortalIntoFightAsync(ct))
                { NoTrapYet = traps.NoneYet, Unseen = () => sp.Get<D2Dotnet.Automation.Town.TownPortalService>().SeenByNone() },
            sp.Get<SummonAtTheBoss>(),
            new SummonerPriority(monsters, sp.Get<TargetBlacklist>()) { Time = clock.Time, Reach = raisers, Blasts = sp.Get<SkillCooldowns>(), Selector = sp.Get<ITargetSelector>() as SummonersFirstSelector },
            new ForCombatKinds(new OutOfThePack(monsters, movement, reporter, clock, sp.Log<OutOfThePack>(), sp.Get<TeleportPlanner>(), sp.Get<WalkedGround>()) { Steps = sp.Get<StepScope>(), Threats = sp.Get<IThreatAssessment>(), Healing = HealingOf(sp), Reserve = RejuvenationReserveOf(sp), Vitals = sp.Get<VitalsHistory>(),
                LandedClear = () => sp.Get<PotionDrinker>().LandedClear(sp.Get<IGameClock>().Time.GetUtcNow().UtcDateTime) }, profiles, ForCombatKinds.RangedKinds),
            new ForCombatKinds(new MercenaryRescue(sp.Get<GameReader>(), monsters, movement, reporter, clock, sp.Log<MercenaryRescue>(), sp.Get<TeleportPlanner>(), sp.Get<WalkedGround>()) { Steps = sp.Get<StepScope>() }, profiles, ForCombatKinds.RangedKinds),
            // (A boss kept beyond its reach is shot at from there: a melee build's reach of 3 made the keep's bounds cross, and
            // Brakka, a Barbarian, left the Den of Evil three times over Corpsefire, run3651 18:55:04, 19 December 2026.)
            new ForCombatKinds(new BossKite(monsters, movement, player, reporter, sp.Log<BossKite>(), sp.Get<TeleportPlanner>())
            {
                Dry = p => profiles.For(p).Style.SwingsWithoutSkills(sp.Get<IActMap>().KnownAct?.Difficulty) && sp.Get<SkillMana>().CastsLeft(p) <= 1, Steps = sp.Get<StepScope>(), Walked = sp.Get<WalkedGround>(), NearlyDead = (me, m) => sp.Get<NearlyDead>().Is(me, m) || sp.Get<BlastAboutToLand>().On(me, m),
                TrapsWork = traps.On, UnderTraps = traps.Cover, ShutDoor = (from, to) => sp.Get<DoorService>().ClosedDoorOnLine(from, to) is not null,
                Portal = area => sp.Get<PortalTracker>().Opened is { } open && open.Area == area ? open.At : null }, profiles, ForCombatKinds.RangedKinds),
            new ForCombatKinds(new LureUnderTheBlast(monsters, sp.Get<SkillOnTarget>(), sp.Get<SkillCooldowns>(), mana, sp.Get<CrowdBlast>(), movement, sp.Get<VitalsHistory>(), clock, sp.Get<StepScope>())
            {
                Line = sp.Get<SpotLine>(), Hops = sp.Get<TeleportPlanner>(), Walked = sp.Get<WalkedGround>(), Motion = sp.Get<MonsterMotionTracker>(),
            }, profiles, ForCombatKinds.RangedKinds),
            new DiabloBeamDodge(hazards, sp.Get<VitalsHistory>(), sp.Get<ProofTrail>(), movement, reporter, clock, sp.Log<DiabloBeamDodge>())
            {
                Steps = sp.Get<StepScope>(), Portal = area => sp.Get<PortalTracker>().Opened is { } open && open.Area == area ? open.At : null },
            new ForCombatKinds(new AvoidRetaliation(monsters, walking, reporter, sp.Log<AvoidRetaliation>()) { Steps = sp.Get<StepScope>(), Portal = p => PortalOnFoot(sp, p) }, profiles, ForCombatKinds.RangedKinds),
            sp.Get<AwayFromTheCorpseBlower>(),
            new OutOfTheCorner(monsters, movement, player, clock, reporter, profiles, sp.Log<OutOfTheCorner>())
            {
                Steps = sp.Get<StepScope>(), Mercenary = () => sp.Get<GameReader>().ReadMonsters().FirstOrDefault(m => m.IsMercenary),
            },
            new PressingAttacker(monsters, attack, clock)
            {
                Profiles = profiles, TrapsWork = traps.On, TrapsHurt = layTraps.Hurts, Logger = sp.Log<PressingAttacker>(), StepsFirst = intoReach.StepsForMore,
                ComesTooLate = (me, m) => ForCombatKinds.RangedKinds.Contains(profiles.For(me).Style.Kind) && attack.Choose(me, m) is { } skill
                    && (SkillCooldowns.FallOf(skill) > TimeSpan.Zero || sp.Get<SkillCooldowns>().Cooling(skill)),
            },
            new ForCombatKinds(new HealClear(monsters, () => sp.Get<PotionDrinker>().LastHopAway, reporter, clock) { Steps = sp.Get<StepScope>() }, profiles, ForCombatKinds.RangedKinds),
            new ForCombatKinds(runners, profiles, ForCombatKinds.RangedKinds),
            new ForCombatKinds(new ToTheRaiser(monsters, raisers, attack, movement, reporter, sp.Log<ToTheRaiser>()) { Steps = sp.Get<StepScope>(), Motion = sp.Get<MonsterMotionTracker>(), InCover = cover.IsIn, Ground = sp.Get<HeldGround>() }, profiles, ForCombatKinds.RangedKinds),
            new DoorOnLine(sp.Get<GameReader>(), sp.Get<DoorService>()) { Steps = sp.Get<StepScope>() },
            new LetThemRun(sp.Get<Runaways>(), sp.Get<MonsterMotionTracker>(), profiles) { Boss = c => sp.Get<GameDatabase>().Monsters.Find(c)?.IsBoss == true, Finished = monsters.WoundedHealer },
            // (Out of the lines of a pack that shoots, for every class: ten Burning Dead Archers drove an Amazon out of the
            // Sewers four times, run3736-3737, 20 December 2026.)
            cover,
            new ForCombatKinds(new LineOfSight(monsters, positioning, movement, reporter, hop, sp.Log<LineOfSight>()) { Raisers = raisers, Shots = sp.Get<CastReach>(), HopIsDear = p => sp.Get<SkillMana>().IsDearHop(p, SkillId.Teleport), Profiles = profiles, Blacklist = sp.Get<TargetBlacklist>(), Selector = sp.Get<ITargetSelector>() as SummonersFirstSelector, Shooters = shooters, Vitals = sp.Get<VitalsHistory>(), Clock = sp.Get<IGameClock>(), Steps = sp.Get<StepScope>(), Ground = sp.Get<HeldGround>() }, profiles, ForCombatKinds.RangedKinds),
            new Approach(monsters, player, walking, movement, reporter, hop, sp.Log<Approach>()) { Raisers = raisers, HopIsDear = p => sp.Get<SkillMana>().IsDearHop(p, SkillId.Teleport), Shots = sp.Get<CastReach>(), Shooters = shooters, Blacklist = sp.Get<TargetBlacklist>(), Selector = sp.Get<ITargetSelector>() as SummonersFirstSelector, Steps = sp.Get<StepScope>(), Motion = sp.Get<MonsterMotionTracker>(), Clock = clock, Positioning = positioning, Ground = sp.Get<HeldGround>(), Profiles = profiles, Vitals = sp.Get<VitalsHistory>() },
            intoReach,
            new ForCombatKinds(new Kite(monsters, hazards, sp.Get<FlinchWatch>(), movement, acts, reporter, clock, sp.Log<Kite>()) { Portal = area => sp.Get<PortalTracker>().Opened is { } open && open.Area == area ? open.At : null, Runners = runners, Vitals = sp.Get<VitalsHistory>(), TrapsWork = traps.On, UnderTraps = traps.Cover, Steps = sp.Get<StepScope>(), NearlyDead = (me, m) => sp.Get<NearlyDead>().Is(me, m) || sp.Get<BlastAboutToLand>().On(me, m), Walked = sp.Get<WalkedGround>(), Casts = sp.Get<TeleportPlanner>(), Teleport = sp.Get<TeleportOptions>(), HopIsDear = p => sp.Get<SkillMana>().IsDearHop(p, SkillId.Teleport) }, profiles, ForCombatKinds.RangedKinds),
            new ForCombatKinds(new BackToTheWall(monsters, movement, reporter, clock, sp.Log<BackToTheWall>()) { Steps = sp.Get<StepScope>() }, profiles, CombatKind.Melee),
            new ShareOfABossFirst(sp.Get<LifeShare>(), monsters, clock) { Vitals = sp.Get<VitalsHistory>(), Shooters = shooters },
            new ShareOfLifeCast(sp.Get<LifeShare>(), clock) { Monsters = monsters },
            new BlowUpTheDead(sp.Get<DeathTraps>(), clock),
            new TrapThoseAbout(layTraps),
            new ArmsLengthAttacker(monsters, attack, clock),
            new ForCombatKinds(new ClearLine(monsters, positioning, attack, walking, reporter, clock, sp.Log<ClearLine>())
            {
                Steps = sp.Get<StepScope>(), Movement = movement, Casts = sp.Get<TeleportPlanner>(), HopIsDear = p => sp.Get<SkillMana>().IsDearHop(p, SkillId.Teleport),
            }, profiles, ForCombatKinds.RangedKinds),
            new NoDamageReposition(monsters, walking, reporter, clock, sp.Log<NoDamageReposition>()) { Steps = sp.Get<StepScope>(), GroundStops = sp.Get<SkillTableAttack>().GroundStops, ShotsStopped = sp.Get<ShotsInFlight>().StoppedShort },
            new CasterMeleeGiveUp(monsters, attack, acts, sp.Log<CasterMeleeGiveUp>(), profiles) { Weapons = sp.Get<WeaponSkills>(), ChanceToHit = (player, monster) => sp.Get<SkillOnTarget>().ChanceToHit(player, monster),
                CastsLeft = (player, monster) => sp.Get<SkillMana>().CastsLeft(player, skill => sp.Get<SkillTableAttack>().SkillHurts(player, skill, monster)), Clock = clock },
            layTraps,
            new EnoughOnItsWay(sp.Get<ShotsInFlight>(), monsters, sp.Get<TargetBlacklist>(), clock),
            new AttackTarget(attack, reporter, clock) { Steps = sp.Get<StepScope>() },
        ];
    }

    // Where their own town portal stands in the level, for one who walks; null: none, or a hop is at hand.
    private static Point? PortalOnFoot(IServiceProvider sp, MainPlayer player) =>
        sp.Get<PortalTracker>().Opened is { } open && open.Area == player.Area && !sp.Get<IMovement>().Can(MobilityKind.Blink, new MoveContext(player, Fleeing: true)) ? open.At : null;
}
