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
internal sealed partial class Bot : ILegacyCombat
{
    private MonsterQueries? _monsterQueries;
    private TargetBlacklist? _blacklist;
    private ThreatTracker? _threats;
    private HazardService? _hazards;
    private RangedPositioning? _positioning;
    private AreaClearer? _clearer;

    /// <summary>What the monsters near her are: enemies, worth their experience, immune, deadly, summoners.</summary>
    public MonsterQueries MonsterQueries => _monsterQueries ??= new MonsterQueries(reader, data, this);

    /// <summary>The monsters given up on, and the kinds left alone in an area.</summary>
    public TargetBlacklist Blacklist => _blacklist ??= new TargetBlacklist(Clock);

    /// <summary>The monsters that threaten her walk.</summary>
    public ThreatTracker Threats => _threats ??= new ThreatTracker(MonsterQueries, Blacklist, this, Clock, RangedPositioning.MissileHalfWidth);

    /// <summary>The fire on the ground and the lightning.</summary>
    public HazardService Hazards => _hazards ??= new HazardService(reader, this, Movement, BotDiagnostics.Reporter, Clock, new BotLogger<HazardService>());

    /// <summary>Where she stands for a clear shot.</summary>
    public RangedPositioning Positioning => _positioning ??= new RangedPositioning(Hazards, this);

    /// <summary>The clear of the enemies near her.</summary>
    public AreaClearer Clearer => _clearer ??= new AreaClearer(MonsterQueries, Blacklist, new SummonersFirstSelector(MonsterQueries), this,
        BotDiagnostics.Reporter);

    // ---- ILegacyCombat ----

    MainPlayer ILegacyCombat.Player() => Player();

    GeneratedAct ILegacyCombat.Act => Act;

    GeneratedAct? ILegacyCombat.KnownAct => _act;

    MapGrid ILegacyCombat.GridHere() => GridHere();

    MapGrid? ILegacyCombat.KnownGrid => _grid;

    bool ILegacyCombat.Retreating => Retreating;

    bool ILegacyCombat.Travelling => Traveler.Travelling;

    (Point Target, IReadOnlyList<Point>? Path)? ILegacyCombat.CurrentWalk =>
        Walker.Current is { } walk ? (walk.Target, walk.Path) : null;

    int ILegacyCombat.FightRange => FightRange;

    bool ILegacyCombat.CanHurt(MainPlayer player, Monster monster) => Combat.CanHurt(this, player, monster);

    void ILegacyCombat.Fight(UnitId id, int seconds) => Fight(id, seconds);
}
