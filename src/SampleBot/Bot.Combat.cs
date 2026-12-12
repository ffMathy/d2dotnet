using D2Dotnet;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Navigation;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using Microsoft.Extensions.DependencyInjection;

// Stage 34 of docs/architecture.md: the monster reads, the threats on the way, the monsters given up on, the fire and
// lightning, the clear of an area and the clear shot are the library's (World.MonsterQueries, ThreatTracker,
// TargetBlacklist; Combat.HazardService, AreaClearer with its SummonersFirstSelector, RangedPositioning; ClassCombat
// holds a Combat.MonsterMotionTracker), moved verbatim. The bot's members forward to them (deleted at stage 69); what
// they still borrow from the bot is the seam ILegacyCombat, implemented below.
//
// Stage 35: the fight of one monster (Bot.Fight) is the library's Combat.FightEngine, its first rules tactics in the
// old order (LightningDodge, FireStep, ImmuneTarget, CurseEvasion, SummonerPriority, BossKite, DiabloBeamDodge,
// AvoidRetaliation), the rest of the old loop the bot's LegacyFightTail (Bot.Fight.cs, until stage 36); what they
// borrowed from the bot was the seam ILegacyFight (retired at stage 69, step 10).
//
// Stage 36: the rest of the loop is split into the tactics PressingAttacker, DoorOnLine, LineOfSight, Approach, Kite,
// ArmsLengthAttacker, ClearLine, NoDamageReposition, CasterMeleeGiveUp and AttackTarget, in the old order; the class's
// attack (ClassCombat) is the library's SkillTableAttack with the Sorceress's SorceressMeteorTactics (also the walk's
// IPackOpener), what it borrows the seam ILegacyAttack (stage 69, step 6: retired; the attack takes the GameWindowAim,
// the targeter, the SkillMana and the SkillKeyBinder the seam forwarded to); Boss.Fight is the BossFighter with its
// PlainBossTactic and PortalFirstBossTactic.
//
// Stage 43: the new roles. The attack swings through MeleeSwing for a melee build; the immune target asks the profile's
// ImmunityPolicy (every built-in profile skips, as before); a ranged build's AvoidRetaliation, LineOfSight, Kite and
// ClearLine are turned off for a melee or stationary build (ForCombatKinds), MoveIntoReach and LayTraps added for those
// and for a trapper; CasterMeleeGiveUp only where melee is a fallback; the buffs (ProfileBuffs) and summons
// (ProfileSummons) before a boss and in the walk's Buffs interjection. For the Fire Sorceress, a ranged build with no
// buffs or summons, each passes or does nothing until Frozen Armor is turned on.
//
// Stage 69 (step 9): ILegacyCombat retired. The roles take her read (HeartbeatPlayer), the act's map (IActMap: the
// ActMapCache), the grid (IPlayerGrid), the walk's state (IWalkState: the WalkState over the Traveler, the Retreat and the
// Walker), the fight of one monster (IMonsterFight: the FightEngine) and the class's attack as the monster reads' hurt
// check (IHurtCheck: the SkillTableAttack, through Lazy); the fight's range is ThreatTracker.FightRange. CurseMarks and
// TargetBlacklist are registered by AddD2Automation and resolved here.
//
// Stage 69 (step 10): ILegacyFight retired. The fight's parts take what it forwarded to: the casts' mana (Mana, the
// SkillMana), the walk straight at a spot (IStraightWalk: Walking, the WalkMobility), the pictures (the ProofTrail and
// IScreenshots), the survival check (IFieldUpkeep: Upkeep, through Lazy), the mercenary's kind (IMercenaryKindCheck:
// Mercenaries, through Lazy) and the skill chosen last (Combat.Selected). FlinchWatch, the attack's MonsterMotionTracker and
// WeaponSkills are registered by AddD2Automation and resolved here; the rest of the fight (the casts, the attack, the
// buffs, the summons, the engine with its tactics and the boss fight) still takes roles hand-built here (the movement and
// its walker, the key binder over the movement, the field upkeep, the town portal) and is registered with them.
internal sealed partial class Bot
{
    private MonsterQueries? _monsterQueries;
    private ThreatTracker? _threats;
    private HazardService? _hazards;
    private RangedPositioning? _positioning;
    private AreaClearer? _clearer;

    /// <summary>What the monsters near her are: enemies, worth their experience, immune, deadly, summoners.</summary>
    public MonsterQueries MonsterQueries => _monsterQueries ??= new MonsterQueries(reader, data, ActMap, new Lazy<IHurtCheck>(() => TableAttack))
    {
        Curses = CurseMarks,
    };

    /// <summary>The curses she cast lately, which count in the monsters' resistances (stage 47: Lower Resist from a wand).</summary>
    public CurseMarks CurseMarks => field ??= _services.GetRequiredService<CurseMarks>();

    /// <summary>What she is doing on her feet, for the threats on the way and the clear (stage 69, step 9).</summary>
    public IWalkState WalkState => field ??= new WalkState(new Lazy<Traveler>(() => Traveler), new Lazy<D2Dotnet.Automation.Survival.Retreat>(() => Retreater),
        new Lazy<Walker>(() => Walker));

    private D2Dotnet.Automation.Items.WeaponSkills? _weaponSkills;

    /// <summary>Which skills the weapon she wears casts (stage 47: a bow's arrows, a javelin's throws).</summary>
    // (Stage 69, step 10: registered by AddD2Automation, over the reader's equipped items and the clock's time, as made here.)
    public D2Dotnet.Automation.Items.WeaponSkills WeaponSkills => _weaponSkills ??= _services.GetRequiredService<D2Dotnet.Automation.Items.WeaponSkills>();

    private WeaponSwapCast? _swapCast;

    /// <summary>A curse cast from the weapon swap's charges (stage 47: the Amazon's Wand of Lower Resistance).</summary>
    public WeaponSwapCast SwapCast => _swapCast ??= new WeaponSwapCast(reader, PlayerRead, input, Hotkeys, Caster, SkillCast, Clock,
        new BotLogger<WeaponSwapCast>());

    /// <summary>The monsters given up on, and the kinds left alone in an area.</summary>
    public TargetBlacklist Blacklist => field ??= _services.GetRequiredService<TargetBlacklist>();

    /// <summary>The monsters that threaten her walk.</summary>
    public ThreatTracker Threats => _threats ??= new ThreatTracker(MonsterQueries, Blacklist, PlayerRead, PlayerGrid, WalkState, Clock,
        RangedPositioning.MissileHalfWidth);

    /// <summary>The fire on the ground and the lightning.</summary>
    public HazardService Hazards => _hazards ??= new HazardService(reader, PlayerRead, PlayerGrid, Movement, BotDiagnostics.Reporter, Clock, new BotLogger<HazardService>(), ProfileProvider);

    /// <summary>Where she stands for a clear shot.</summary>
    public RangedPositioning Positioning => _positioning ??= new RangedPositioning(Hazards, PlayerRead, ActMap, MonsterQueries);

    /// <summary>The clear of the enemies near her.</summary>
    public AreaClearer Clearer => _clearer ??= new AreaClearer(MonsterQueries, Blacklist, new SummonersFirstSelector(MonsterQueries), PlayerRead,
        PlayerGrid, WalkState, Fights, BotDiagnostics.Reporter);

    private FlinchWatch? _flinches;
    private SorceressMeteorTactics? _meteors;
    private CorpseExplosionFollowUp? _corpseExplosions;
    private SkillTableAttack? _attack;

    /// <summary>When she last flinched from a hit.</summary>
    // (Stage 69, step 10: registered by AddD2Automation, over the clock's time, as made here.)
    public FlinchWatch Flinches => _flinches ??= _services.GetRequiredService<FlinchWatch>();

    /// <summary>The class's attack: the skill table, the Sorceress's Meteor round it (ClassCombat, moved).</summary>
    public IAttackStrategy Combat => TableAttack;

    private SkillTableAttack TableAttack => _attack ??= NewAttack();

    // (ClassCombat held one motion tracker for its choice and its Meteor: the attack and its Meteor tactics share one.)
    // (Stage 69, step 10: that one is the provider's, registered by AddD2Automation; nothing else asks for it.)
    private SkillTableAttack NewAttack()
    {
        var motion = _services.GetRequiredService<MonsterMotionTracker>();
        _meteors = new SorceressMeteorTactics(reader, MonsterQueries, PlayerRead, Mana, ScreenAim, SkillKeys, Caster, input, Clock, motion, new BotLogger<SorceressMeteorTactics>());
        // (Stage 45: the Necromancer's Corpse Explosion beside the Meteor; each does nothing for a build without its skill.)
        // (Stage 48: the Druid's Hurricane cast round her first, as the fight begins.)
        return new SkillTableAttack(reader, MonsterQueries, PlayerRead, new Lazy<D2Dotnet.Automation.Survival.IFieldUpkeep>(() => Upkeep), ScreenAim, Targeter, Mana, SkillKeys, Caster, input, Clock, Flinches, motion,
            new AttackTacticsChain(FightBuffs, _meteors, CorpseExplosions),
            new BotLogger<SkillTableAttack>(), ProfileProvider, new MeleeSwing(reader, PlayerRead, ScreenAim, Targeter, SkillKeys, Caster, input, Clock), WeaponSkills);
    }

    private SkillCast? _skillCast;
    private ProfileBuffs? _buffs;
    private ProfileSummons? _summons;

    /// <summary>One cast at herself, a unit or a spot (a buff, a curse, a summon, a trap; stage 43).</summary>
    public SkillCast SkillCast => _skillCast ??= new SkillCast(Caster, ScreenAim, Targeter, SkillKeys, input, Clock);

    /// <summary>Her profile's buffs, kept up (stage 43).</summary>
    public IBuffStrategy Buffs => _buffs ??= new ProfileBuffs(PlayerRead, Mana, SkillCast, Clock, BotDiagnostics.Reporter,
        new BotLogger<ProfileBuffs>(), ProfileProvider);

    /// <summary>Her profile's summons, kept up (stage 43).</summary>
    public ISummonStrategy Summons => _summons ??= new ProfileSummons(reader, MonsterQueries, PlayerRead, Mana, SkillCast, BotDiagnostics.Reporter,
        new BotLogger<ProfileSummons>(), ProfileProvider);

    private FightBuffs? _fightBuffs;

    /// <summary>Her profile's fight buffs, cast round her before an attack (the Druid's Hurricane; stage 48).</summary>
    public FightBuffs FightBuffs => _fightBuffs ??= new FightBuffs(Mana, SkillCast, Clock.Time, BotDiagnostics.Reporter,
        new BotLogger<FightBuffs>(), ProfileProvider);

    /// <summary>A corpse among the monsters blown up before an attack, and beside one her attacks do not hurt (stage 45).</summary>
    public CorpseExplosionFollowUp CorpseExplosions => _corpseExplosions ??= new CorpseExplosionFollowUp(reader, MonsterQueries, Mana, SkillCast,
        BotDiagnostics.Reporter, new BotLogger<CorpseExplosionFollowUp>(), ProfileProvider);

    /// <summary>The Meteor at a pack where a teleport lands (ICombat.MeteorAt, moved).</summary>
    /// <remarks>(Stage 45: the attack's tactics are a chain now; the Meteor's are made with the attack.)</remarks>
    public IPackOpener PackOpener => (TableAttack is not null ? _meteors : null) ?? (IPackOpener)new NoPackOpener();

    private FightEngine? _fights;

    /// <summary>The fight of one monster: the tactics in order each tick, the attack on the target last.</summary>
    public FightEngine Fights => _fights ??= new FightEngine(reader, data, MonsterQueries, Blacklist, PlayerRead, PlayerGrid, Heart.Trail, Screenshots,
        new Lazy<D2Dotnet.Automation.Survival.IFieldUpkeep>(() => Upkeep), new Lazy<D2Dotnet.Automation.Town.IMercenaryKindCheck>(() => Mercenaries), Combat,
        BotDiagnostics.Reporter, Clock,
    [
        new LightningDodge(Hazards),
        new FireStep(Hazards),
        new ImmuneTarget(MonsterQueries, new ProfileImmunityPolicy((player, skill) => CanCast(player, skill, false), ProfileProvider,
                CorpseExplosions.TakeCorpseNear, (_, skill) => SwapCast.OnSwap(skill)), SkillCast,
            new BotLogger<ImmuneTarget>(), SwapCast, CurseMarks),
        new CurseEvasion(MonsterQueries, Hazards, ActMap, Movement, BotDiagnostics.Reporter, Clock, new BotLogger<CurseEvasion>()),
        new SummonerPriority(MonsterQueries, Blacklist),
        new BossKite(MonsterQueries, Movement, PlayerRead, BotDiagnostics.Reporter, new BotLogger<BossKite>()),
        new DiabloBeamDodge(Hazards, Vitals, Heart.Trail, Movement, BotDiagnostics.Reporter, Clock, new BotLogger<DiabloBeamDodge>()),
        new ForCombatKinds(new AvoidRetaliation(MonsterQueries, Walking, BotDiagnostics.Reporter, new BotLogger<AvoidRetaliation>()), ProfileProvider,
            ForCombatKinds.RangedKinds),
        new PressingAttacker(MonsterQueries, Combat, Clock),
        new DoorOnLine(reader, Doors),
        new ForCombatKinds(new LineOfSight(MonsterQueries, Positioning, Movement, BotDiagnostics.Reporter, TeleportHop, new BotLogger<LineOfSight>()),
            ProfileProvider, ForCombatKinds.RangedKinds),
        new Approach(MonsterQueries, PlayerRead, Walking, Movement, BotDiagnostics.Reporter, TeleportHop, new BotLogger<Approach>()),
        new MoveIntoReach(Movement, PlayerRead, BotDiagnostics.Reporter, new BotLogger<MoveIntoReach>(), ProfileProvider),
        new ForCombatKinds(new Kite(MonsterQueries, Hazards, Flinches, Movement, ActMap, BotDiagnostics.Reporter, Clock, new BotLogger<Kite>()),
            ProfileProvider, ForCombatKinds.RangedKinds),
        new ArmsLengthAttacker(MonsterQueries, Combat, Clock),
        new ForCombatKinds(new ClearLine(MonsterQueries, Positioning, Combat, Walking, BotDiagnostics.Reporter, Clock, new BotLogger<ClearLine>()),
            ProfileProvider, ForCombatKinds.RangedKinds),
        new NoDamageReposition(MonsterQueries, Walking, BotDiagnostics.Reporter, Clock, new BotLogger<NoDamageReposition>()),
        new CasterMeleeGiveUp(MonsterQueries, Combat, ActMap, new BotLogger<CasterMeleeGiveUp>(), ProfileProvider),
        new LayTraps(reader, Mana, SkillCast, Clock, BotDiagnostics.Reporter, new BotLogger<LayTraps>(), ProfileProvider),
        new AttackTarget(Combat, BotDiagnostics.Reporter, Clock),
    ], new BotLogger<FightEngine>());

    private BossFighter? _bosses;

    /// <summary>A boss fought until dead (Boss.Fight, moved): in an act boss's level with a town portal standing first.</summary>
    public BossFighter Bosses => _bosses ??= new BossFighter(PlayerRead,
    [
        new PortalFirstBossTactic(reader, MonsterQueries, PlayerRead, PlayerGrid, Fights, Heart.Trail, Walker, TownPortal, HitAndRunAreas, new BotLogger<PortalFirstBossTactic>()),
        new PlainBossTactic(reader, MonsterQueries, PlayerRead, PlayerGrid, Fights, Heart.Trail, Walker, new BotLogger<PlainBossTactic>()),
    ], Buffs, Summons);
}
