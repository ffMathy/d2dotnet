using D2Dotnet;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using D2Dotnet.Memory;
using D2Dotnet.Screen;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.World;
using Microsoft.Extensions.DependencyInjection;

/// <summary>
/// What every task of the bot uses: reading the game, aiming, walking, travelling between levels, fighting with the
/// class's combat, drinking potions and exploring a level.
/// </summary>
/// <remarks>
/// It only reads the game's memory and sends the mouse and keys a player would: as window messages (the game can be in
/// the background; the real cursor is borrowed for about 80 ms per click or key, as the game aims at it) or synthesized
/// (the game must be in front, and the bot pauses while it is not). It stops when End is pressed, when life is low with
/// no potion left, or when it is stuck.
/// </remarks>
internal sealed partial class Bot(GameReader reader, GameDatabase data, GameWindow window, IGameInput input,
    IUnitTargeter? targeter = null, InputHook? hook = null, StashLayout? stashLayout = null,
    D2Dotnet.Automation.Survival.ISurvivalPolicy? survivalPolicy = null, D2Dotnet.Automation.Survival.RetreatOptions? retreatOptions = null,
    D2Dotnet.Automation.Session.NewGameFallbackBudget? newGameBudget = null, D2Dotnet.Automation.Town.ArrivalOptions? arrivalOptions = null,
    D2Dotnet.Automation.Movement.TeleportOptions? teleportOptions = null, D2Dotnet.Automation.Movement.CastTiming? castTiming = null,
    D2Dotnet.Automation.Characters.ICharacterProfileProvider? profiles = null, D2Dotnet.Extensions.DependencyInjection.GameScopeFactory? gameScopes = null,
    IServiceProvider? services = null)
    : D2Dotnet.Automation.Migration.ILegacyNpcDialog
{
    // The game's provider (stage 69 of docs/architecture.md): the roles registered in AddD2Automation are resolved from
    // it, and Bot's members that moved into them forward there (the provider's singletons, one per process as Bot was).
    private readonly IServiceProvider _services = services ?? throw new ArgumentNullException(nameof(services));

    public const int FightRange = 18; // subtiles: monsters nearer than this are fought
    public const int StepLength = D2Dotnet.Automation.Movement.WalkMobility.StepLength; // subtiles between the points the bot moves to (stage 28: the WalkMobility's)

    // (The times of the last potions are the PotionDrinker's since stage 25: Bot.SurvivalCheck; the retreat under way is
    // the Retreat's since stage 26: Bot.Session. Stage 69: the act's map and _act are the ActMapCache's, the key bindings
    // and _keys the KeyBindingsCache's.)

    /// <summary>The act's generated map, generated again on a new act, seed or difficulty (stage 69: the library's).</summary>
    public ActMapCache ActMap => field ??= _services.GetRequiredService<ActMapCache>();

    /// <summary>The walkable grid of her level, with the game's live collision over it (stage 69: the library's).</summary>
    public WorldGrid Grid => field ??= _services.GetRequiredService<WorldGrid>();

    /// <summary>The game's key bindings, read once (stage 69: the library's).</summary>
    public KeyBindingsCache KeyCache => field ??= _services.GetRequiredService<KeyBindingsCache>();

    /// <summary>
    /// What the Act getter set when it generated an act (stage 69: the composition subscribes it to
    /// <see cref="ActMapCache.Generated"/>): the gear evaluator's difficulty and its runeword bases.
    /// </summary>
    public void ActGenerated(GeneratedAct act)
    {
        Items.Difficulty = act.Difficulty;
        Items.IsRunewordBase ??= item => Runewords.IsWorthyBase(item);
    }

    public GameReader Reader => reader;

    public GameDatabase Data => data;

    public GameWindow Window => window;

    public IGameInput Input => input;

    /// <summary>
    /// The hook in the game (null without it): the aim, Shift and the calls it blocked. (Stage 19 of
    /// docs/architecture.md: no longer reached through <see cref="Input"/>; the hover is <see cref="Targeter"/>'s, a write
    /// into the game <see cref="Memory"/>.)
    /// </summary>
    public IInputHook? Hook => hook;

    /// <summary>Writes into the game through the hook's handle (null without the hook).</summary>
    public IProcessMemoryWriter? Memory => hook?.Memory;

    // (Stage 36 of docs/architecture.md: the class's attack is the library's IAttackStrategy, SkillTableAttack, built in
    // Bot.Combat.cs.)

    /// <summary>
    /// What the bot thinks of items (stage 39: the library's GearEvaluator; stage 40: the build's skills and the attack
    /// skills from the class's profile).
    /// </summary>
    public D2Dotnet.Automation.Items.GearEvaluator Items { get; } =
        D2Dotnet.Automation.Items.GearEvaluator.FromProfiles(data, profiles ?? D2Dotnet.Automation.Characters.CharacterProfileProvider.Default,
            new D2Dotnet.Automation.Items.GearStrengthGoal(new BotLogger<D2Dotnet.Automation.Items.GearStrengthGoal>()));

    /// <summary>The key bindings, read once.</summary>
    public KeyBindings Keys => KeyCache.Keys;

    /// <summary>Reads the key bindings again (after binding skills).</summary>
    public void RefreshKeys() => KeyCache.Refresh();

    private SkillHotkeys? _hotkeys;
    private SkillCaster? _caster;

    /// <summary>
    /// The skill hotkeys, bound through the game's memory (stage 20 of docs/architecture.md: was SkillBinder.Bind). Without
    /// the hook nothing is bound.
    /// </summary>
    public ISkillHotkeys Hotkeys => _hotkeys ??= new SkillHotkeys(reader, Memory, Player, Clock, ClosePanels, RefreshKeys, Failure,
        new BotLogger<SkillHotkeys>());

    /// <summary>
    /// Selects skills by their hotkeys and casts them (stage 20 of docs/architecture.md: the select-and-cast of
    /// ClassCombat.Select, TeleportTo and CastTownPortal).
    /// </summary>
    public ISkillCaster Caster => _caster ??= new SkillCaster(input, () => Keys, Player, Clock);

    /// <summary>
    /// Binds the skills she casts to the hotkeys, again after each game entered and when a key did not select its skill
    /// (stage 69 of docs/architecture.md: the library's; was BindSkillKeysAsync, SkillKeyFailedAsync and _keysCheckedAt
    /// here, and the SkillKeysOnEntry handler). Hand-built: it takes the bot's hotkeys and movement.
    /// </summary>
    public D2Dotnet.Automation.Combat.SkillKeyBinder SkillKeys => field ??= new D2Dotnet.Automation.Combat.SkillKeyBinder(Hotkeys, KeyCache,
        () => Profile, () => Movement, TimeProvider.System, new BotLogger<D2Dotnet.Automation.Combat.SkillKeyBinder>());

    /// <summary>Binds the skills she casts where one has lost its key; how many were bound (stage 69: the SkillKeyBinder's).</summary>
    public Task<int> BindSkillKeysAsync(CancellationToken cancellationToken = default) => SkillKeys.BindAsync(cancellationToken);

    // A skill key that did not select its skill: the bindings are read again and bound anew, at most every 10 s (stage 69:
    // the SkillKeyBinder's).
    internal Task SkillKeyFailedAsync(SkillId skill, CancellationToken cancellationToken = default) => SkillKeys.KeyFailedAsync(skill, cancellationToken);

    /// <summary>The generated map of the act the player is in, generated again when the act or the game changes.</summary>
    public GeneratedAct Act => ActMap.Act;

    // ---- Reading ----

    /// <summary>The main player; stops the bot when End is pressed or the game is gone.</summary>
    /// <remarks>
    /// Stage 16 of docs/architecture.md cut its body, in order, into the heartbeat's guards (End, the death, the
    /// arrival in an area, the stuck watchdog: <see cref="BotHeartbeat"/>) and its read into the cached game state. The
    /// state is invalidated first, so each call still reads the player afresh, as it always did (callers read it again
    /// in loops with no wait or input between, and golden tests change the replayed player between calls); the beat's
    /// guards and the value returned share that one read (the beat's: another thread's wait may move the generation on
    /// in between, and the player returned is still the one the guards checked).
    /// </remarks>
    public MainPlayer Player()
    {
        var heart = Heart;
        heart.State.Invalidate();
        var beat = heart.Heartbeat.NewContext();
        heart.Heartbeat.Beat(beat);
        return beat.Player;
    }

    private BotHeartbeat? _heart;
    private readonly Lock _heartLock = new();

    /// <summary>
    /// The bot's game state, heartbeat, guards and trail (stage 69, step 3: the provider's, registered by AddD2Automation
    /// in BotHeartbeat's order; resolved on first use, as BotHeartbeat was made).
    /// </summary>
    internal BotHeartbeat Heart
    {
        get
        {
            if (Volatile.Read(ref _heart) is { } heart)
                return heart;
            lock (_heartLock)
                return _heart ??= new BotHeartbeat(_services);
        }
    }

    /// <summary>The area she was last seen in by <see cref="Player"/> (null before the first read).</summary>
    public AreaId? LastArea => Heart.Arrival.LastArea;

    // (Stage 69, step 3: StuckLimit, how long she may stay within the same 10 by 10 tiles before the bot stops, is the
    // StuckWatchdogOptions' Limit AddD2Automation registers, five minutes.)

    private GameUi? _ui;

    /// <summary>
    /// Where units are clicked (stage 69 of docs/architecture.md: the library's UnitClicks, registered by
    /// AddWindowsGameInput; was the SampleBot's ClickTargets).
    /// </summary>
    public IUnitClicks Clicks => field ??= _services.GetRequiredService<IUnitClicks>();

    private D2Dotnet.Automation.Items.RunewordPlanner? _runewords;

    /// <summary>The runewords her runes make, and the bases for them (stage 39: the library's RunewordPlanner).</summary>
    public D2Dotnet.Automation.Items.RunewordPlanner Runewords =>
        _runewords ??= new D2Dotnet.Automation.Items.RunewordPlanner(reader, data, Items, BotStores.Sockets, this, Clock.Time,
            new BotLogger<D2Dotnet.Automation.Items.RunewordPlanner>());

    /// <summary>
    /// The game's hovered unit held by the bot (null without the hooks): casts and clicks go at a unit by its id, not by
    /// a pixel inside its selection box.
    /// </summary>
    /// <remarks>The memory targeter's (stage 18), so one override serves the clicks and the casts.</remarks>
    public HoveredUnitOverride? Hover => (Targeter as MemoryUnitTargeter)?.Override;

    private IUnitTargeter? _targeter = targeter;

    /// <summary>
    /// How units are clicked (stage 18): through the game's memory with the hook in, else searched for on the screen.
    /// The provider's (AddWindowsGameInput; stage 69: also for the bots the golden tests make, whose providers register
    /// it the same way).
    /// </summary>
    public IUnitTargeter Targeter => _targeter ??= _services.GetRequiredService<IUnitTargeter>();

    /// <summary>
    /// The aim at the game's window (stage 69: the library's GameWindowAim, registered by AddWindowsGameInput; was Aim,
    /// AimHeightFor and Calibrate here).
    /// </summary>
    public GameWindowAim ScreenAim => field ??= _services.GetRequiredService<GameWindowAim>();

    /// <summary>Closes the open panels with Escape (stage 69: the library's PanelCloser).</summary>
    public PanelCloser PanelCloser => field ??= _services.GetRequiredService<PanelCloser>();

    /// <summary>The game's panels, for the bot's own use (waypoints, the inventory).</summary>
    public GameUi Ui => _ui ??= NewUi();

    /// <summary>
    /// A new set of the game's panels' clicks (stage 21 of docs/architecture.md: was <c>new GameUi(bot)</c>, which the
    /// quests and town chores made their own of; each loads the window's calibration on first use, as before).
    /// </summary>
    public GameUi NewUi() => new(reader, data, input, window, Player, () => Keys, Clock, BotStores.UiCalibration, Failure,
        HdLayout.Default, new BotLogger<GameUi>());

    private D2Dotnet.Automation.Steps.Panels.InventoryPanel? _inventoryUi;
    private D2Dotnet.Automation.Steps.Panels.StashPanel? _stashUi;
    private GoldDialog? _goldUi;

    /// <summary>The inventory panel (stage 21: the library's; stage 69: the SampleBot's static InventoryPanel, which forwarded to it, is gone).</summary>
    public D2Dotnet.Automation.Steps.Panels.InventoryPanel InventoryUi => _inventoryUi ??= new(reader, input, () => Keys, Clock, HdLayout.Default);

    /// <summary>
    /// The stash's panel: its tabs, grid and stacking slots (stage 21: the library's; the SampleBot's static StashPanel
    /// keeps what goes in and out, and forwards its geometry here). The slots are the install's (Program.cs), none for the
    /// bots made without them.
    /// </summary>
    public D2Dotnet.Automation.Steps.Panels.StashPanel StashUi => _stashUi ??= new(Ui, Clock, stashLayout ?? StashLayout.Empty, HdLayout.Default);

    /// <summary>The gold dialog, gold into the stash and out of it (stage 21).</summary>
    public GoldDialog GoldUi => _goldUi ??= new GoldDialog(Ui, input, Clock, HdLayout.Default);

    // Stage 22 of docs/architecture.md: the NPC menu, the shops, the waypoint panel, the orifice's panel and the cube's
    // panel are the library's (Steps.Panels); Shop, UseWaypoint, PlaceStaff and HoradricCube call them through these.
    private NpcDialog? _dialogUi;
    private VendorPanel? _vendorUi;
    private WaypointPanel? _waypointUi;
    private ImbuePanel? _imbueUi;
    private CubePanel? _cubeUi;

    /// <summary>An NPC's dialog menu (stage 22: Shop.ChooseOption and ChooseOptionByKeys forward to it).</summary>
    public NpcDialog DialogUi => _dialogUi ??= new NpcDialog(reader, input, Player, Clock, BotStores.Clicks, this, new BotLogger<NpcDialog>());

    /// <summary>The shop, clicked through <see cref="Ui"/> (stage 22).</summary>
    public VendorPanel VendorUi => _vendorUi ??= VendorOn(Ui);

    /// <summary>
    /// The shop clicked through <paramref name="ui"/>: the town chores and quests click through their own panels' clicks
    /// (each with the calibration it loaded), as before stage 22.
    /// </summary>
    public VendorPanel VendorOn(GameUi ui) =>
        ReferenceEquals(ui, _ui) && _vendorUi is { } mine ? mine : new VendorPanel(reader, ui, DialogUi, Clock, HdLayout.Default, new BotLogger<VendorPanel>());

    /// <summary>The waypoint panel (stage 22).</summary>
    public WaypointPanel WaypointUi => _waypointUi ??= new WaypointPanel(Ui, input, reader, Clock, HdLayout.Default);

    /// <summary>The orifice's panel, where the Horadric Staff goes (stage 22).</summary>
    public ImbuePanel ImbueUi => _imbueUi ??= new ImbuePanel(Ui, reader, Clock, HdLayout.Default);

    /// <summary>The Horadric Cube's panel (stage 22).</summary>
    public CubePanel CubeUi => _cubeUi ??= new CubePanel(Ui, reader, Clock, HdLayout.Default);

    // The NPC menu's seam (stage 22): the dialog opened and closed, and the aim, until NpcInteractor moves (stage 33).
    // (Stage 63: asynchronous, the NpcInteractor's awaited.)
    Task<bool> D2Dotnet.Automation.Migration.ILegacyNpcDialog.OpenDialogAsync(MonsterId npc, CancellationToken cancellationToken) =>
        Npcs.OpenDialogAsync(npc, cancellationToken: cancellationToken);

    Task D2Dotnet.Automation.Migration.ILegacyNpcDialog.CloseDialogAsync(CancellationToken cancellationToken) => Npcs.CloseDialogAsync(cancellationToken);

    /// <summary>Closes the open panels (inventory, stash, shop...) with Escape: a panel covers half the screen, where clicks to walk would land on it.</summary>
    // (Stage 69: the PanelCloser's; a forwarder while the seams and the SampleBot's files call it.)
    public void ClosePanels() => PanelCloser.ClosePanels();

    /// <summary>What the field is played for now: gold farming drinks no potion (stage 69, step 5: the library's FieldMode).</summary>
    public D2Dotnet.Automation.Survival.FieldMode FieldMode => field ??= _services.GetRequiredService<D2Dotnet.Automation.Survival.FieldMode>();

    /// <summary>
    /// Gold farming: no potion bought or drunk (they cost what the farming earns). Low life or mana sends her to town by
    /// portal instead (healed there for nothing); close to dying with monsters about, out of the game.
    /// </summary>
    // (Stage 69, step 5: the FieldMode's; a forwarder while the seams and the SampleBot's files read and set it.)
    public bool NoPotions
    {
        get => FieldMode.NoPotions;
        set => FieldMode.NoPotions = value;
    }

    // A new game started for want of a route (once a process: it starts in town): the NewGameFallbackBudget (stage 26).
    private readonly D2Dotnet.Automation.Session.NewGameFallbackBudget _newGameBudget = newGameBudget ?? new();

    /// <summary>The path walked last (for the overlay's trail) and when it was set.</summary>
    // (Stage 28 of docs/architecture.md: the WalkMobility's.)
    public IReadOnlyList<Point> Route => Walking.Route;
    public DateTime RouteAt => Walking.RouteAt;

    // (Stage 33: the reaches are the ShrineUser's and the LootCollector's; forwarders until stage 69.)
    /// <summary>How far off a chest or shrine is gone to on the way (farther while gold farming: chests are loot).</summary>
    public int ObjectReach
    {
        get => Shrines.ObjectReach;
        set => Shrines.ObjectReach = value;
    }

    /// <summary>How far off a shrine is gone to (a detour for an experience shrine is worth it).</summary>
    public int ShrineReach
    {
        get => Shrines.ShrineReach;
        set => Shrines.ShrineReach = value;
    }

    /// <summary>How far off items are gone for on the way (wider while gold farming).</summary>
    public int PickupReach
    {
        get => Loot.PickupReach;
        set => Loot.PickupReach = value;
    }

    // ---- Input ----

    /// <summary>Aims the next click or key at <paramref name="target"/>, and returns where that is on screen.</summary>
    // (Stage 69: the GameWindowAim's; a forwarder while the seams and the SampleBot's files call it.)
    public (int X, int Y) Aim(Point player, Point target, int aimHeight) => ScreenAim.Aim(player, target, aimHeight);

    // (Stage 20 of docs/architecture.md: Press and KeyOf are the library's VirtualKeys extensions; forwarders until stage 69.)
    public void Press(KeyBinding binding) => input.Press(binding);

    /// <summary>The virtual key of a binding (its primary key, else its secondary), or null when it has none.</summary>
    public static int? KeyOf(KeyBinding binding) => binding.VirtualKey();
}
