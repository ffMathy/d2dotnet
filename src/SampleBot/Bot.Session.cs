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
    public GameSessionManager Session => _session ??= new GameSessionManager(Entry, reader, input, Clock, Transitions, Death, this,
        LifecycleHandlers(), new BotLogger<GameSessionManager>());

    /// <summary>Her corpse: the marker on disk, the gear remembered, the check after a pickup.</summary>
    public CorpseRecovery Corpses => _corpses ??= new CorpseRecovery(BotStores.Corpse, reader, Clock, this, new BotLogger<CorpseRecovery>());

    /// <summary>A death: back to life, a new game for the corpse, the corpse picked up.</summary>
    public DeathRecovery Death => _death ??= new DeathRecovery(reader, input, Clock, Transitions, Heart.Death, Corpses, () => Session, this,
        new BotLogger<DeathRecovery>());

    /// <summary>The retreat to town, and the areas it avoids.</summary>
    public D2Dotnet.Automation.Survival.Retreat Retreater => _retreat ??= new D2Dotnet.Automation.Survival.Retreat(
        retreatOptions ?? new RetreatOptions { HitAndRunAreas = HitAndRun }, Clock, this, new BotLogger<D2Dotnet.Automation.Survival.Retreat>());

    /// <summary>The one new game a process may start for want of a route.</summary>
    public NewGameFallbackBudget NewGameBudget => _newGameBudget;

    /// <summary>True while she is retreating to town (the retreat's).</summary>
    internal bool Retreating => Retreater.Retreating;

    // What is done around a new game, by their order: the portal of the old game forgotten (0: the PortalTracker, stage 27;
    // was the ForgetPortalOnNewGame handler of stage 26), the skill keys bound again (100), her corpse picked up (200).
    // Stage 39: the items refused by unit id (the mercenary's, the runeword bases') and the carried gear explained, forgotten
    // with the old game (0). Stage 40: the new game's scope opened first (-100).
    private List<IGameLifecycleHandler> LifecycleHandlers() =>
    [
        new GameScopeOnEntry(this),
        Portals,
        Mercenaries,
        Runewords,
        Selling,
        new SkillKeysOnEntry(this),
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

    bool ILegacyRetreat.HasRouteToTown(AreaId from) => Act.FindRoute(from, Town) is not null;

    async Task ILegacyRetreat.HealInTownAsync(CancellationToken cancellationToken) => await HealInTownAsync(cancellationToken: cancellationToken);

    // (Stage 63: the portal home and the walk home awaited by the retreat.)
    Task<bool> ILegacyRetreat.TownPortalHomeAsync(string why, CancellationToken cancellationToken) => TownPortal.TownPortalHomeAsync(why, cancellationToken);

    Task ILegacyRetreat.TravelToAsync(AreaId area, bool fight, CancellationToken cancellationToken) => Traveler.TravelToAsync(area, fight, cancellationToken);
}

/// <summary>
/// The game loads the character's saved hotkeys with a new game: the bot's own bound again, after every entry (a new
/// game, and a start from the character selection), as GameSession did.
/// </summary>
internal sealed class SkillKeysOnEntry(Bot bot) : IGameLifecycleHandler
{
    public int Order => 100;

    public ValueTask BeforeLeavingAsync(GameLifecycleContext context, CancellationToken cancellationToken = default) => default;

    // (Stage 64: the keys bound through the library's async hotkeys, awaited.)
    public async ValueTask AfterEnteringAsync(GameLifecycleContext context, CancellationToken cancellationToken = default) =>
        await bot.BindSkillKeysAsync(cancellationToken: cancellationToken);
}
