using D2Dotnet;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Migration;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Maps;

// Stage 34 of docs/architecture.md: the monster reads, the threats on the way, the monsters given up on, the fire and
// lightning, the clear of an area and the clear shot are the library's (World.MonsterQueries, ThreatTracker,
// TargetBlacklist; Combat.HazardService, AreaClearer with its SummonersFirstSelector, RangedPositioning; ClassCombat
// holds a Combat.MonsterMotionTracker), moved verbatim. The bot's members forward to them (deleted at stage 69); what
// they still borrow from the bot is the seam ILegacyCombat, implemented below.
//
// Stage 35: the fight of one monster (Bot.Fight) is the library's Combat.FightEngine, its first rules tactics in the
// old order (LightningDodge, FireStep, ImmuneTarget, CurseEvasion, SummonerPriority, BossKite, DiabloBeamDodge,
// AvoidRetaliation), the rest of the old loop the bot's LegacyFightTail (Bot.Fight.cs, until stage 36); what they
// borrow from the bot is the seam ILegacyFight, implemented below.
//
// Stage 36: the rest of the loop is split into the tactics PressingAttacker, DoorOnLine, LineOfSight, Approach, Kite,
// ArmsLengthAttacker, ClearLine, NoDamageReposition, CasterMeleeGiveUp and AttackTarget, in the old order; the class's
// attack (ClassCombat) is the library's SkillTableAttack with the Sorceress's SorceressMeteorTactics (also the walk's
// IPackOpener), what it borrows the seam ILegacyAttack, implemented below; Boss.Fight is the BossFighter with its
// PlainBossTactic and PortalFirstBossTactic.
//
// Stage 43: the new roles. The attack swings through MeleeSwing for a melee build; the immune target asks the profile's
// ImmunityPolicy (every built-in profile skips, as before); a ranged build's AvoidRetaliation, LineOfSight, Kite and
// ClearLine are turned off for a melee or stationary build (ForCombatKinds), MoveIntoReach and LayTraps added for those
// and for a trapper; CasterMeleeGiveUp only where melee is a fallback; the buffs (ProfileBuffs) and summons
// (ProfileSummons) before a boss and in the walk's Buffs interjection. For the Fire Sorceress, a ranged build with no
// buffs or summons, each passes or does nothing until Frozen Armor is turned on.
internal sealed partial class Bot : ILegacyCombat, ILegacyFight, ILegacyAttack
{
    private MonsterQueries? _monsterQueries;
    private TargetBlacklist? _blacklist;
    private ThreatTracker? _threats;
    private HazardService? _hazards;
    private RangedPositioning? _positioning;
    private AreaClearer? _clearer;

    /// <summary>What the monsters near her are: enemies, worth their experience, immune, deadly, summoners.</summary>
    public MonsterQueries MonsterQueries => _monsterQueries ??= new MonsterQueries(reader, data, this) { Curses = CurseMarks };

    private CurseMarks? _curseMarks;

    /// <summary>The curses she cast lately, which count in the monsters' resistances (stage 47: Lower Resist from a wand).</summary>
    public CurseMarks CurseMarks => _curseMarks ??= new CurseMarks(Clock.Time);

    private D2Dotnet.Automation.Items.WeaponSkills? _weaponSkills;

    /// <summary>Which skills the weapon she wears casts (stage 47: a bow's arrows, a javelin's throws).</summary>
    public D2Dotnet.Automation.Items.WeaponSkills WeaponSkills => _weaponSkills ??= new D2Dotnet.Automation.Items.WeaponSkills(data,
        () => reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Equipped).ToList(), Clock.Time);

    private WeaponSwapCast? _swapCast;

    /// <summary>A curse cast from the weapon swap's charges (stage 47: the Amazon's Wand of Lower Resistance).</summary>
    public WeaponSwapCast SwapCast => _swapCast ??= new WeaponSwapCast(reader, this, input, Hotkeys, Caster, SkillCast, Clock,
        new BotLogger<WeaponSwapCast>());

    /// <summary>The monsters given up on, and the kinds left alone in an area.</summary>
    public TargetBlacklist Blacklist => _blacklist ??= new TargetBlacklist(Clock);

    /// <summary>The monsters that threaten her walk.</summary>
    public ThreatTracker Threats => _threats ??= new ThreatTracker(MonsterQueries, Blacklist, this, Clock, RangedPositioning.MissileHalfWidth);

    /// <summary>The fire on the ground and the lightning.</summary>
    public HazardService Hazards => _hazards ??= new HazardService(reader, this, Movement, BotDiagnostics.Reporter, Clock, new BotLogger<HazardService>(), ProfileProvider);

    /// <summary>Where she stands for a clear shot.</summary>
    public RangedPositioning Positioning => _positioning ??= new RangedPositioning(Hazards, this, MonsterQueries);

    /// <summary>The clear of the enemies near her.</summary>
    public AreaClearer Clearer => _clearer ??= new AreaClearer(MonsterQueries, Blacklist, new SummonersFirstSelector(MonsterQueries), this,
        BotDiagnostics.Reporter);

    private FlinchWatch? _flinches;
    private SorceressMeteorTactics? _meteors;
    private CorpseExplosionFollowUp? _corpseExplosions;
    private SkillTableAttack? _attack;

    /// <summary>When she last flinched from a hit.</summary>
    public FlinchWatch Flinches => _flinches ??= new FlinchWatch(Clock.Time);

    /// <summary>The class's attack: the skill table, the Sorceress's Meteor round it (ClassCombat, moved).</summary>
    public IAttackStrategy Combat => TableAttack;

    private SkillTableAttack TableAttack => _attack ??= NewAttack();

    // (ClassCombat held one motion tracker for its choice and its Meteor: the attack and its Meteor tactics share one.)
    private SkillTableAttack NewAttack()
    {
        var motion = new MonsterMotionTracker(Clock.Time);
        _meteors = new SorceressMeteorTactics(reader, MonsterQueries, this, this, this, Caster, input, Clock, motion, new BotLogger<SorceressMeteorTactics>());
        // (Stage 45: the Necromancer's Corpse Explosion beside the Meteor; each does nothing for a build without its skill.)
        // (Stage 48: the Druid's Hurricane cast round her first, as the fight begins.)
        return new SkillTableAttack(reader, MonsterQueries, this, this, this, Caster, input, Clock, Flinches, motion,
            new AttackTacticsChain(FightBuffs, _meteors, CorpseExplosions),
            new BotLogger<SkillTableAttack>(), ProfileProvider, new MeleeSwing(reader, this, this, Caster, input, Clock), WeaponSkills);
    }

    private SkillCast? _skillCast;
    private ProfileBuffs? _buffs;
    private ProfileSummons? _summons;

    /// <summary>One cast at herself, a unit or a spot (a buff, a curse, a summon, a trap; stage 43).</summary>
    public SkillCast SkillCast => _skillCast ??= new SkillCast(Caster, this, input, Clock);

    /// <summary>Her profile's buffs, kept up (stage 43).</summary>
    public IBuffStrategy Buffs => _buffs ??= new ProfileBuffs(this, this, SkillCast, Clock, BotDiagnostics.Reporter,
        new BotLogger<ProfileBuffs>(), ProfileProvider);

    /// <summary>Her profile's summons, kept up (stage 43).</summary>
    public ISummonStrategy Summons => _summons ??= new ProfileSummons(reader, MonsterQueries, this, this, SkillCast, BotDiagnostics.Reporter,
        new BotLogger<ProfileSummons>(), ProfileProvider);

    private FightBuffs? _fightBuffs;

    /// <summary>Her profile's fight buffs, cast round her before an attack (the Druid's Hurricane; stage 48).</summary>
    public FightBuffs FightBuffs => _fightBuffs ??= new FightBuffs(this, SkillCast, Clock.Time, BotDiagnostics.Reporter,
        new BotLogger<FightBuffs>(), ProfileProvider);

    /// <summary>A corpse among the monsters blown up before an attack, and beside one her attacks do not hurt (stage 45).</summary>
    public CorpseExplosionFollowUp CorpseExplosions => _corpseExplosions ??= new CorpseExplosionFollowUp(reader, MonsterQueries, this, SkillCast,
        BotDiagnostics.Reporter, new BotLogger<CorpseExplosionFollowUp>(), ProfileProvider);

    /// <summary>The Meteor at a pack where a teleport lands (ICombat.MeteorAt, moved).</summary>
    /// <remarks>(Stage 45: the attack's tactics are a chain now; the Meteor's are made with the attack.)</remarks>
    public IPackOpener PackOpener => (TableAttack is not null ? _meteors : null) ?? (IPackOpener)new NoPackOpener();

    private FightEngine? _fights;

    /// <summary>The fight of one monster: the tactics in order each tick, the attack on the target last.</summary>
    public FightEngine Fights => _fights ??= new FightEngine(reader, data, MonsterQueries, Blacklist, this, this, BotDiagnostics.Reporter, Clock,
    [
        new LightningDodge(Hazards),
        new FireStep(Hazards),
        new ImmuneTarget(MonsterQueries, new ProfileImmunityPolicy((player, skill) => CanCast(player, skill, false), ProfileProvider,
                CorpseExplosions.TakeCorpseNear, (_, skill) => SwapCast.OnSwap(skill)), SkillCast,
            new BotLogger<ImmuneTarget>(), SwapCast, CurseMarks),
        new CurseEvasion(MonsterQueries, Hazards, this, Movement, BotDiagnostics.Reporter, Clock, new BotLogger<CurseEvasion>()),
        new SummonerPriority(MonsterQueries, Blacklist, this),
        new BossKite(MonsterQueries, Movement, this, BotDiagnostics.Reporter, new BotLogger<BossKite>()),
        new DiabloBeamDodge(Hazards, Vitals, this, Movement, BotDiagnostics.Reporter, Clock, new BotLogger<DiabloBeamDodge>()),
        new ForCombatKinds(new AvoidRetaliation(MonsterQueries, this, BotDiagnostics.Reporter, new BotLogger<AvoidRetaliation>()), ProfileProvider,
            ForCombatKinds.RangedKinds),
        new PressingAttacker(MonsterQueries, Combat, Clock),
        new DoorOnLine(reader, Doors),
        new ForCombatKinds(new LineOfSight(MonsterQueries, Positioning, Movement, BotDiagnostics.Reporter, TeleportHop, new BotLogger<LineOfSight>()),
            ProfileProvider, ForCombatKinds.RangedKinds),
        new Approach(MonsterQueries, this, this, Movement, BotDiagnostics.Reporter, TeleportHop, new BotLogger<Approach>()),
        new MoveIntoReach(Movement, this, BotDiagnostics.Reporter, new BotLogger<MoveIntoReach>(), ProfileProvider),
        new ForCombatKinds(new Kite(MonsterQueries, Hazards, Flinches, Movement, this, BotDiagnostics.Reporter, Clock, new BotLogger<Kite>()),
            ProfileProvider, ForCombatKinds.RangedKinds),
        new ArmsLengthAttacker(MonsterQueries, Combat, Clock),
        new ForCombatKinds(new ClearLine(MonsterQueries, Positioning, Combat, this, BotDiagnostics.Reporter, Clock, new BotLogger<ClearLine>()),
            ProfileProvider, ForCombatKinds.RangedKinds),
        new NoDamageReposition(MonsterQueries, this, BotDiagnostics.Reporter, Clock, new BotLogger<NoDamageReposition>()),
        new CasterMeleeGiveUp(MonsterQueries, Combat, this, new BotLogger<CasterMeleeGiveUp>(), ProfileProvider),
        new LayTraps(reader, this, SkillCast, Clock, BotDiagnostics.Reporter, new BotLogger<LayTraps>(), ProfileProvider),
        new AttackTarget(Combat, BotDiagnostics.Reporter, Clock),
    ], new BotLogger<FightEngine>());

    private BossFighter? _bosses;

    /// <summary>A boss fought until dead (Boss.Fight, moved): in an act boss's level with a town portal standing first.</summary>
    public BossFighter Bosses => _bosses ??= new BossFighter(this,
    [
        new PortalFirstBossTactic(reader, MonsterQueries, this, this, Walker, TownPortal, HitAndRunAreas, new BotLogger<PortalFirstBossTactic>()),
        new PlainBossTactic(reader, MonsterQueries, this, this, Walker, new BotLogger<PlainBossTactic>()),
    ], Buffs, Summons);

    // ---- ILegacyCombat ----

    MainPlayer ILegacyCombat.Player() => Player();

    GeneratedAct ILegacyCombat.Act => Act;

    GeneratedAct? ILegacyCombat.KnownAct => ActMap.KnownAct;

    MapGrid ILegacyCombat.GridHere() => GridHere();

    MapGrid? ILegacyCombat.KnownGrid => Grid.KnownGrid;

    bool ILegacyCombat.Retreating => Retreating;

    bool ILegacyCombat.Travelling => Traveler.Travelling;

    (Point Target, IReadOnlyList<Point>? Path)? ILegacyCombat.CurrentWalk =>
        Walker.Current is { } walk ? (walk.Target, walk.Path) : null;

    int ILegacyCombat.FightRange => FightRange;

    bool ILegacyCombat.CanHurt(MainPlayer player, Monster monster) => Combat.CanHurt(player, monster);

    Task ILegacyCombat.FightAsync(UnitId id, int seconds, CancellationToken cancellationToken) => Fights.FightAsync(id, seconds, cancellationToken);

    // ---- ILegacyFight ----

    bool ILegacyFight.CanCast(MainPlayer player, SkillId skill, bool fleeing) => CanCast(player, skill, fleeing);

    Task<bool> ILegacyFight.MoveToAsync(Point point, CancellationToken cancellationToken) => Walking.MoveToAsync(point, cancellationToken);

    void ILegacyFight.Proof(string moment, bool log) => Proof(moment, log);

    void ILegacyFight.Screenshot(string reason) => Screenshot(reason);

    Task ILegacyFight.DrinkIfNeededAsync(MainPlayer player, CancellationToken cancellationToken) => DrinkIfNeededAsync(player, cancellationToken);

    void ILegacyFight.CheckMercenaryKind() => TownChores.CheckMercenaryKind(this);

    SkillId? ILegacyFight.SelectedAttack => Combat.Selected;

    // ---- ILegacyAttack ----

    (int X, int Y) ILegacyAttack.Aim(Point player, Point target, int aimHeight) => Aim(player, target, aimHeight);

    // (ClassCombat.Attack's height: found on the screen without the hook, the window's own with it. Stage 69: the rule is
    // the GameWindowAim's.)
    int ILegacyAttack.AimHeightFor(Monster target) => ScreenAim.AimHeightFor(target);

    IDisposable? ILegacyAttack.HoldHover(UnitId target) => Hover?.Holding(UnitType.Monster, target);

    double ILegacyAttack.ManaCostOf(MainPlayer player, SkillId skill) => ManaCostOf(player, skill);

    Task ILegacyAttack.SkillKeyFailedAsync(SkillId skill, CancellationToken cancellationToken) => SkillKeyFailedAsync(skill, cancellationToken);
}
