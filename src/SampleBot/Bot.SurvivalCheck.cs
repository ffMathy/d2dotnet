using D2Dotnet;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Game;
using Microsoft.Extensions.DependencyInjection;

// Stage 25 of docs/architecture.md: the survival switch. DrinkIfNeeded's old tree is gone; the library's SurvivalCheck
// evaluates the survival policy (DefaultSurvivalPolicy, the same tree, moved at stage 24) and acts on its decision through
// the PotionDrinker (the one way a potion is drunk: the belt's key, else a right click in the inventory). What the check
// read through the bot (the context, the player, the enemies, a big blow's surroundings and proof) was its seam,
// ILegacySurvival, implemented here until stage 69 (step 7): it takes the SurvivalContextReader, the heartbeat's player
// read, the monster queries, the SceneDescriber and the trail.
internal sealed partial class Bot
{
    private readonly ISurvivalPolicy _survivalPolicy = survivalPolicy ?? new DefaultSurvivalPolicy(new SurvivalOptions(), data);
    private PotionDrinker? _drinker;
    private SurvivalCheck? _survivalCheck;

    /// <summary>The survival policy the check decides by.</summary>
    public ISurvivalPolicy SurvivalPolicy => _survivalPolicy;

    /// <summary>
    /// Her life seen at the last checks (how fast it falls; Diablo's lightning; stage 69, step 7: the provider's, registered
    /// by AddD2Automation).
    /// </summary>
    public VitalsHistory Vitals => field ??= _services.GetRequiredService<VitalsHistory>();

    /// <summary>The potions drunk (belt or inventory), and when each kind was last.</summary>
    public PotionDrinker Drinker => _drinker ??= new PotionDrinker(reader, input, () => Keys, Clock, InventoryUi, Ui);

    /// <summary>The survival check of the FieldUpkeep's DrinkIfNeededAsync (<see cref="Upkeep"/>): the policy's decision, acted on.</summary>
    public SurvivalCheck SurvivalCheck => _survivalCheck ??= new SurvivalCheck(_survivalPolicy, Drinker, Vitals, SurvivalReader, Player,
        MonsterQueries, Scenes, Heart.Trail, Clock, new BotLogger<SurvivalCheck>());

    /// <summary>
    /// The survival context at a check now, as the check decides on it: her life seen in the last 3 seconds with this
    /// reading added, the enemies within 30, her own portal only in a hit-and-run level, the potions' times.
    /// </summary>
    public SurvivalContext SurvivalContextOf(MainPlayer player) => SurvivalCheck.ContextOf(player);

    /// <summary>
    /// The read of a survival check (stage 69, step 5: the library's SurvivalContextReader, was ILegacySurvival.ReadSurvival's
    /// body here; hand-built: the retreat, the town portals, the monster queries and the restock plan are the bot's).
    /// </summary>
    public SurvivalContextReader SurvivalReader => field ??= new SurvivalContextReader(reader, RetreatRules, Game.ProfileOf, ActMap, Retreater,
        FieldMode, TownPortal, MonsterQueries, RestockPlan);
}
