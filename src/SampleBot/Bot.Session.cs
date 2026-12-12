using D2Dotnet;
using D2Dotnet.Automation.Migration;
using D2Dotnet.Automation.Session;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Game;

// Stage 26 of docs/architecture.md: the session and the death. The new game is the library's GameSessionManager, the one
// path every exit calls (GameSession's static members went with it); getting into a game is its GameEntry; the death,
// the corpse and the retreat are the library's DeathRecovery, CorpseRecovery and Retreat. What they still borrow from
// the bot (the dialogs, the loading screen, the corpse's pickup, the portal, the travel, the healer, the diagnostics) is
// their seams, implemented here.
internal sealed partial class Bot : ILegacySession, ILegacyDeath, ILegacyRetreat
{
    private GameEntry? _entry;
    private GameSessionManager? _session;
    private CorpseRecovery? _corpses;
    private DeathRecovery? _death;
    private D2Dotnet.Automation.Survival.Retreat? _retreat;

    /// <summary>Getting into a game: the title screen, the offline character, Play and the difficulty.</summary>
    public GameEntry Entry => _entry ??= new GameEntry(reader, input, window, Clock, BotStores.ChosenDifficulty,
        reason => Screenshot(reason), new BotLogger<GameEntry>());

    /// <summary>
    /// The one new-game path: Save and Exit, Play, and around it the old game's portal forgotten, the skill keys bound
    /// again and her corpse picked up.
    /// </summary>
    // (Stage 69, step 5: with Bot.ExitAndRetryAsync, which takes the panels, the healer through Lazy and the trail.)
    public GameSessionManager Session => _session ??= new GameSessionManager(Entry, reader, input, Clock, Transitions, Death, this,
        LifecycleHandlers(), PanelCloser, new Lazy<D2Dotnet.Automation.Town.TownHealer>(() => Healer), moment => Proof(moment),
        new BotLogger<GameSessionManager>());

    /// <summary>Her corpse: the marker on disk, the gear remembered, the check after a pickup.</summary>
    public CorpseRecovery Corpses => _corpses ??= new CorpseRecovery(BotStores.Corpse, reader, Clock, this, new BotLogger<CorpseRecovery>());

    /// <summary>A death: back to life, a new game for the corpse, the corpse picked up.</summary>
    public DeathRecovery Death => _death ??= new DeathRecovery(reader, input, Clock, Transitions, Heart.Death, Corpses, () => Session, this,
        new BotLogger<DeathRecovery>());

    /// <summary>The retreat to town, and the areas it avoids.</summary>
    public D2Dotnet.Automation.Survival.Retreat Retreater => _retreat ??= new D2Dotnet.Automation.Survival.Retreat(
        RetreatRules, Clock, this, new BotLogger<D2Dotnet.Automation.Survival.Retreat>());

    /// <summary>
    /// The retreat's rules (the GoalHost injects the registered ones; stage 69, step 5: the defaults when none, whose
    /// hit-and-run levels equal the bot's HitAndRun table of Bot.Tables.cs, deleted).
    /// </summary>
    public RetreatOptions RetreatRules { get; } = retreatOptions ?? new RetreatOptions();

    /// <summary>The levels fought hit and run from her own standing portal (the retreat's rules').</summary>
    public System.Collections.Frozen.FrozenSet<AreaId> HitAndRunAreas => field ??= System.Collections.Frozen.FrozenSet.ToFrozenSet(RetreatRules.HitAndRunAreas);

    /// <summary>The one new game a process may start for want of a route.</summary>
    public NewGameFallbackBudget NewGameBudget => _newGameBudget;

    /// <summary>True while she is retreating to town (the retreat's).</summary>
    internal bool Retreating => Retreater.Retreating;

    // What is done around a new game, by their order: the portal of the old game forgotten (0: the PortalTracker, stage 27;
    // was the ForgetPortalOnNewGame handler of stage 26), the skill keys bound again (100), her corpse picked up (200).
    // Stage 39: the items refused by unit id (the mercenary's, the runeword bases') and the carried gear explained, forgotten
    // with the old game (0). Stage 40: the new game's scope opened first (-100). Stage 69: the scope's handler is the DI
    // extensions' GameScopeOnEntry over the CurrentGame, and the keys' the SkillKeyBinder (was SkillKeysOnEntry).
    private List<IGameLifecycleHandler> LifecycleHandlers() =>
    [
        new D2Dotnet.Extensions.DependencyInjection.GameScopeOnEntry(Game),
        Portals,
        Mercenaries,
        Runewords,
        Selling,
        SkillKeys,
        new CorpsePickupHandler(Corpses, reader, this, new BotLogger<CorpsePickupHandler>()),
    ];

    // ---- ILegacySession ----


    // (Stage 63: the dialog's close awaited by Save and Exit.)
    Task ILegacySession.CloseDialogAsync(CancellationToken cancellationToken) => Npcs.CloseDialogAsync(cancellationToken);

    void ILegacySession.Screenshot(string reason) => Screenshot(reason);

    // ---- ILegacyDeath ----

    MainPlayer ILegacyDeath.Player() => Player();

    void ILegacyDeath.Screenshot(string reason) => Screenshot(reason);

    string ILegacyDeath.Surroundings(Point at) => Surroundings(at);

    // ---- ILegacyRetreat ----

    MainPlayer ILegacyRetreat.Player() => Player();

    bool ILegacyRetreat.HasRouteToTown(AreaId from) => ActMap.HasRouteToTown(from, Town);

    async Task ILegacyRetreat.HealInTownAsync(CancellationToken cancellationToken) => await HealInTownAsync(cancellationToken: cancellationToken);

    // (Stage 63: the portal home and the walk home awaited by the retreat.)
    Task<bool> ILegacyRetreat.TownPortalHomeAsync(string why, CancellationToken cancellationToken) => TownPortal.TownPortalHomeAsync(why, cancellationToken);

    Task ILegacyRetreat.TravelToAsync(AreaId area, bool fight, CancellationToken cancellationToken) => Traveler.TravelToAsync(area, fight, cancellationToken);
}
