using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Memory;

namespace D2Dotnet.Automation.Survival;

// Moved at stage 25 of the architecture's migration: the one way a potion is drunk. The SampleBot's belt key presses (Bot.Survival:
// DrinkIfNeeded's belt column, DrinkRejuvenation, DrinkSpecial, TopUpMana's), InventoryPanel.Drink (TownChores.cs: the
// right click in the opened inventory) and the times of the last potion of each kind (Bot.Core's _lastPotion,
// _lastHealing, _lastMana, _lastAntidote, _lastThawing, _lifeAtHealing; Bot.Survival's _lastRejuvenation; Bot.Retreat's
// _lastFleeToTown), verbatim.
// Stage 62: the drinks from the inventory are asynchronous (DrinkFromInventoryAsync, DrinkAsync), the panel's opening and
// closing and the click's wait awaited; the belt's key press waits on nothing and stays synchronous.

/// <summary>
/// Drinks potions and keeps when each kind was last drunk: from the belt with its key; antidotes and thawing potions, which are
/// carried in the inventory, from there too (healing, mana and rejuvenation potions from the belt alone).
/// </summary>
public sealed class PotionDrinker
{
    private readonly GameReader _reader;
    private readonly IGameInput _input;
    private readonly Func<KeyBindings> _keys;
    private readonly IGameClock _clock;
    private readonly InventoryPanel _inventory;
    private readonly GameUi _ui;

    // The potions drunk within the last half minute (the longest work 10 s, and one after another they follow on).
    private static readonly TimeSpan DrunkKept = TimeSpan.FromSeconds(30);
    private readonly Queue<PotionDrunk> _drunk = new();
    private int _healingDrunk, _manaDrunk;

    /// <summary>
    /// The healing and mana potions drunk from the belt since the bot started: what the character really drank, which the belt does not
    /// tell once it has been refilled from the bag on the way.
    /// </summary>
    public (int Healing, int Mana) DrunkFromBelt
    {
        get
        {
            lock (_drunk)
                return (_healingDrunk, _manaDrunk);
        }
    }

    /// <summary>A drinker pressing the belt's keys through <paramref name="input"/> and clicking the inventory through <paramref name="ui"/>.</summary>
    /// <param name="reader">Reads the belt and the inventory.</param>
    /// <param name="input">The key presses.</param>
    /// <param name="keys">The game's key bindings (the belt's keys).</param>
    /// <param name="clock">The waits.</param>
    /// <param name="inventory">The inventory panel, opened to drink from it.</param>
    /// <param name="ui">The panels' clicks.</param>
    public PotionDrinker(GameReader reader, IGameInput input, Func<KeyBindings> keys, IGameClock clock, InventoryPanel inventory, GameUi ui)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(keys);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(inventory);
        ArgumentNullException.ThrowIfNull(ui);
        (_reader, _input, _keys, _clock, _inventory, _ui) = (reader, input, keys, clock, inventory, ui);
    }

    /// <summary>The last potion of any kind (one a second at most).</summary>
    public DateTime LastPotion { get; private set; } = DateTime.MinValue;

    /// <summary>The last rejuvenation drunk as a way out.</summary>
    public DateTime LastRejuvenation { get; private set; } = DateTime.MinValue;

    /// <summary>When a healing potion was last asked for (whether or not one was there to drink).</summary>
    public DateTime LastHealing { get; private set; } = DateTime.MinValue;

    /// <summary>The life (percent) when a healing potion was last asked for.</summary>
    public int LifeAtHealing { get; private set; }

    /// <summary>When a mana potion was last asked for (whether or not one was there to drink).</summary>
    public DateTime LastMana { get; private set; } = DateTime.MinValue;

    /// <summary>The last antidote.</summary>
    public DateTime LastAntidote { get; private set; } = DateTime.MinValue;

    /// <summary>The last thawing potion.</summary>
    public DateTime LastThawing { get; private set; } = DateTime.MinValue;

    /// <summary>The last flight to town from a fast fall (not twice within a minute: then out of the game).</summary>
    public DateTime LastFleeToTown { get; private set; } = DateTime.MinValue;

    /// <summary>When the character last landed clear of the monsters after a hop out of a fall.</summary>
    public DateTime LastHopAway { get; private set; } = DateTime.MinValue;

    /// <summary>When the character last landed clear of the monsters, by whatever hop.</summary>
    public DateTime LastLandedClear { get; private set; } = DateTime.MinValue;

    /// <summary>The potions drunk from the belt of late, oldest first: what they still give is reckoned from it.</summary>
    public IReadOnlyCollection<PotionDrunk> Drunk
    {
        get
        {
            lock (_drunk)
                return [.. _drunk];
        }
    }

    /// <summary>The times above, as the survival policy reads them.</summary>
    public SurvivalTimers Timers => new()
    {
        LastPotion = LastPotion,
        LastRejuvenation = LastRejuvenation,
        LastHealing = LastHealing,
        LastMana = LastMana,
        LastAntidote = LastAntidote,
        LastThawing = LastThawing,
        LastFleeToTown = LastFleeToTown,
        LastHopAway = LastHopAway,
        LastLandedClear = LastLandedClear,
    };

    /// <summary>The character landed clear of the monsters at <paramref name="at"/>, after a hop out of a fall.</summary>
    public void HoppedAway(DateTime at) => LastHopAway = LastLandedClear = at;

    /// <summary>The character landed clear of the monsters at <paramref name="at"/> by another hop: what struck them before it strikes there.</summary>
    public void LandedClear(DateTime at) => LastLandedClear = at;

    /// <summary>A potion was drunk at <paramref name="at"/> (the next waits a second).</summary>
    public void Drank(DateTime at) => LastPotion = at;

    /// <summary>A healing potion was asked for at <paramref name="at"/>, their life then <paramref name="life"/>.</summary>
    public void HealingAsked(DateTime at, int life) => (LastHealing, LifeAtHealing) = (at, life);

    /// <summary>A mana potion was asked for at <paramref name="at"/> (another not in the next 3 s).</summary>
    public void ManaAsked(DateTime at) => LastMana = at;

    /// <summary>A rejuvenation was drunk for its mana at <paramref name="at"/>: no sign of how hard their life was pressed (<see cref="RejuvenationsDrunkLately"/>).</summary>
    // (One drunk at 100 % life for want of mana kept every healing potion from the mercenary for fifteen minutes: 31 % life, four of them in the belt and the character
    // at 99 %; run4313 05:33:01 and 05:41:39-05:42:14, 28 December 2026.)
    internal void RejuvenatedForMana(DateTime at) => (LastRejuvenation, LastPotion) = (at, at);

    /// <summary>A rejuvenation was drunk as a way out at <paramref name="at"/>.</summary>
    public void Rejuvenated(DateTime at)
    {
        (LastRejuvenation, LastPotion) = (at, at);
        Loaded();
        _rejuvenations.Enqueue(at);
        while (_rejuvenations.Count > 0 && at - _rejuvenations.Peek() > RejuvenationPaceWindow)
            _rejuvenations.Dequeue();
        if (PaceFile is { } file)
        {
            try
            {
                Persistence.DataFolder.WriteAllLines(file, _rejuvenations.Select(t => t.Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            }
            catch (IOException)
            {
                // only a memory across restarts
            }
        }
    }

    /// <summary>
    /// Where the rejuvenations drunk lately are kept across restarts (each try of a quest is a new process, and the pace of the
    /// last began at nothing again: run2739); null: kept in memory only.
    /// </summary>
    public string? PaceFile { get; init; }

    private bool _loaded;

    private void Loaded()
    {
        if (_loaded)
            return;
        _loaded = true;
        if (PaceFile is not { } file)
            return;
        try
        {
            foreach (var line in Persistence.DataFolder.ReadAllLines(file))
            {
                if (long.TryParse(line, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var ticks))
                    _rejuvenations.Enqueue(new DateTime(ticks, DateTimeKind.Utc));
            }
        }
        catch (IOException)
        {
            // none kept
        }
    }

    /// <summary>How far back <see cref="RejuvenationsDrunkLately"/> counts.</summary>
    public static readonly TimeSpan RejuvenationPaceWindow = TimeSpan.FromMinutes(15);

    private readonly Queue<DateTime> _rejuvenations = new();

    /// <summary>
    /// The rejuvenations drunk in the last <see cref="RejuvenationPaceWindow"/> (by the clock of the last one drunk): the pace of
    /// the areas the character has been fighting in, which sizes the reserve the town tops up (<see cref="Town.ProfileRestockPlan"/>).
    /// </summary>
    public int RejuvenationsDrunkLately(DateTime now)
    {
        Loaded();
        return _rejuvenations.Count(t => now - t <= RejuvenationPaceWindow);
    }

    /// <summary>The character fled with no potion of <paramref name="kind"/> left in their belt, at <paramref name="at"/>.</summary>
    public void RanDry(PotionType kind, DateTime at) => Dry.Add(kind, at);

    /// <summary>Where the flights with a kind of potion all gone are kept across restarts, as <see cref="PaceFile"/>; null: kept in memory only.</summary>
    // (Thornwyn, a Druid of 58 mana, fled for mana five times in an hour and was sold four spares each time: every restart had
    // forgotten the flight before it, runs 3861 to 3865, 22 December 2026.)
    public string? DryFile { get; init; }

    private PotionLog? _dry;

    private PotionLog Dry => LazyInitializer.EnsureInitialized(ref _dry, () => new PotionLog(RanDryWindow, DryFile));

    /// <summary>
    /// The times the character fled with no potion of <paramref name="kind"/> left in the last <see cref="RanDryWindow"/>: what sizes the
    /// spares the town buys (<see cref="Town.ProfileRestockPlan"/>). Kept over games, and over restarts in <see cref="DryFile"/>.
    /// </summary>
    public int RanDryLately(PotionType kind, DateTime now) => Dry.Count(kind, now);

    /// <summary>How far back <see cref="RanDryLately"/> counts.</summary>
    public static readonly TimeSpan RanDryWindow = TimeSpan.FromHours(1);

    /// <summary>Where the mana potions drunk lately are kept across restarts, as <see cref="PaceFile"/>; null: kept in memory only.</summary>
    public string? ManaPaceFile { get; init; }

    private PotionLog? _manaPace;

    private PotionLog ManaPace => LazyInitializer.EnsureInitialized(ref _manaPace, () => new PotionLog(ManaPaceWindow, ManaPaceFile));

    /// <summary>The mana potions drunk from the belt in the last <see cref="ManaPaceWindow"/>: how much of their fighting is paid in them.</summary>
    public int ManaDrunkLately(DateTime now) => ManaPace.Count(PotionType.Mana, now);

    /// <summary>How far back <see cref="ManaDrunkLately"/> counts.</summary>
    public static readonly TimeSpan ManaPaceWindow = TimeSpan.FromMinutes(15);

    /// <summary>An antidote was drunk at <paramref name="at"/>.</summary>
    public void AntidoteDrunk(DateTime at) => (LastAntidote, LastPotion) = (at, at);

    /// <summary>A thawing potion was drunk at <paramref name="at"/>.</summary>
    public void ThawingDrunk(DateTime at) => (LastThawing, LastPotion) = (at, at);

    /// <summary>The character fled to town from a fast fall at <paramref name="at"/>.</summary>
    public void FledToTown(DateTime at) => LastFleeToTown = at;

    /// <summary>Drinks <paramref name="potion"/> from the belt: the key of its column.</summary>
    public void DrinkFromBelt(Item potion)
    {
        ArgumentNullException.ThrowIfNull(potion);
        var key = _keys().UseBelt[potion.Position.X];
        // Beside a cast under way, where the input allows (a player drinks while casting): never behind its lock.
        if (_input is IKeysBeside beside)
            beside.PressBeside(key.VirtualKey() ?? throw new AutomationStoppedException("A belt slot's key is not bound."));
        else
            _input.Press(key);
        var now = _clock.Time.GetUtcNow().UtcDateTime;
        // (Drunk by the flow and by the survival watch's thread both.)
        lock (_drunk)
        {
            _drunk.Enqueue(new PotionDrunk(potion.Class, now));
            if (potion.IsHealingPotion)
                _healingDrunk++;
            else if (potion.IsManaPotion)
                _manaDrunk++;
            while (now - _drunk.Peek().At > DrunkKept)
                _drunk.Dequeue();
        }

        if (potion.IsManaPotion)
            ManaPace.Add(PotionType.Mana, now);
    }

    /// <summary>
    /// Drinks a potion of the kind from the inventory (a right click on it), for the kinds carried there (antidotes, thawing
    /// potions); false when there is none.
    /// </summary>
    public async Task<bool> DrinkFromInventoryAsync(PotionType type, CancellationToken cancellationToken = default)
    {
        var potion = _reader.ReadInventory().Items.FirstOrDefault(i => i.Location == ItemLocation.Inventory && i.IsPotionOf(type));
        if (potion is null)
            return false;
        await _inventory.OpenAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        _ui.ClickRightPanel(_inventory.CentreOf(potion), right: true);
        // (Until it is drunk, gone from their items; 250 ms, the fixed wait it was, caps a click the game did not take.)
        await _clock.UntilAsync(() => _reader.ReadInventory().Items.All(i => i.Id != potion.Id), TimeSpan.FromMilliseconds(250), "InventoryPanel.Drink",
            cancellationToken).ConfigureAwait(false);
        await _inventory.CloseAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// A potion of the kind: from its belt column (a key) when it has one, else an antidote or a thawing potion from the
    /// inventory; false with none.
    /// </summary>
    public async Task<bool> DrinkAsync(PotionType type, CancellationToken cancellationToken = default)
    {
        if (_reader.ReadInventory().Belt.FindPotion(type) is { } potion)
        {
            DrinkFromBelt(potion);
            return true;
        }

        return type is PotionType.Antidote or PotionType.Thawing && await DrinkFromInventoryAsync(type, cancellationToken).ConfigureAwait(false);
    }
}
