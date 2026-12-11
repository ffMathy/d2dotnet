using D2Dotnet;
using D2Dotnet.Automation.Migration;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Game;

// Stage 25 of docs/architecture.md: the survival switch. DrinkIfNeeded's old tree is gone; the library's SurvivalCheck
// evaluates the survival policy (DefaultSurvivalPolicy, the same tree, moved at stage 24) and acts on its decision through
// the PotionDrinker (the one way a potion is drunk: the belt's key, else a right click in the inventory). What the check
// still reads through the bot (the context, the player, the enemies, a big blow's surroundings and proof) is its seam,
// ILegacySurvival, implemented here.
internal sealed partial class Bot : ILegacySurvival
{
    private readonly ISurvivalPolicy _survivalPolicy = survivalPolicy ?? new DefaultSurvivalPolicy(new SurvivalOptions(), data);
    private VitalsHistory? _vitals;
    private PotionDrinker? _drinker;
    private SurvivalCheck? _survivalCheck;

    /// <summary>The survival policy the check decides by.</summary>
    public ISurvivalPolicy SurvivalPolicy => _survivalPolicy;

    /// <summary>Her life seen at the last checks (how fast it falls; Diablo's lightning).</summary>
    public VitalsHistory Vitals => _vitals ??= new VitalsHistory();

    /// <summary>The potions drunk (belt or inventory), and when each kind was last.</summary>
    public PotionDrinker Drinker => _drinker ??= new PotionDrinker(reader, input, () => Keys, Clock, InventoryUi, Ui);

    /// <summary>The survival check of <see cref="DrinkIfNeededAsync"/>: the policy's decision, acted on.</summary>
    public SurvivalCheck SurvivalCheck => _survivalCheck ??= new SurvivalCheck(_survivalPolicy, Drinker, Vitals, this, Clock, new BotLogger<SurvivalCheck>());

    /// <summary>
    /// The survival context at a check now, as the check decides on it: her life seen in the last 3 seconds with this
    /// reading added, the enemies within 30, her own portal only in a hit-and-run level, the potions' times.
    /// </summary>
    public SurvivalContext SurvivalContextOf(MainPlayer player) => SurvivalCheck.ContextOf(player);

    // The read of a check (stage 24's SurvivalContextOf, without the life seen and the times: the check adds them).
    SurvivalContext ILegacySurvival.ReadSurvival(MainPlayer player)
    {
        var now = DateTime.UtcNow;
        var inventory = reader.ReadInventory();
        var hitAndRun = HitAndRun.Contains(player.Area);
        return new SurvivalContext
        {
            Now = now,
            Life = player.LifePercent ?? 100,
            Mana = player.ManaPercent ?? 100,
            Area = player.Area,
            Position = player.Position,
            Class = player.Class,
            UsesMana = (_gameScope?.Profile ?? ProfileProvider.For(player)).UsesMana,
            States = player.States,
            LifeReplenishing = player.BaseStats.Contains(StatId.ReplenishLife),
            Difficulty = ActMap.KnownAct?.Difficulty,
            Retreating = this.Retreating,
            NoPotions = NoPotions,
            InHitAndRunLevel = hitAndRun,
            OwnPortalDistance = hitAndRun && OwnPortalHere(player, 400) is { } portal ? player.Position.DistanceTo(portal.Position) : null,
            TownPortals = inventory.TownPortalCharges(),
            Enemies = [.. Enemies(player.Position, 30)],
            Belt = inventory.Belt,
            Carried = [.. inventory.Items.Where(i => i.Location == ItemLocation.Inventory)],
            HealingSurplus = () => Shop.Surplus(this, inventory.Belt, PotionType.Healing),
        };
    }

    MainPlayer ILegacySurvival.Player() => Player();

    IEnumerable<Monster> ILegacySurvival.Enemies(Point from, int range) => Enemies(from, range);

    string ILegacySurvival.Surroundings(Point at) => Surroundings(at);

    void ILegacySurvival.Proof(string moment) => Proof(moment);
}
