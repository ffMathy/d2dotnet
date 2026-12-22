using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Interaction;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Movement;
using D2Dotnet.Automation.Navigation;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.Tests.Movement;
using D2Dotnet.Automation.Tests.Session;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Navigation;

/// <summary>
/// What the walk asks of the other roles on the way, recorded. Stage 69 of the architecture's migration (step 11): the ILegacyWalk
/// seam is retired, and the walk's tests' fakes of it (WalkerTests' Walk, the WalkSeams of the interaction's, the stuck
/// handlers' and the traveller's tests) became this: fakes of the small roles the walk takes (the spot's name, the cursor,
/// the fight, the pick-up, the chests and shrines, the belt, the screenshot, the travel flag and the Meteor), each noting
/// its call in <see cref="Calls"/> as the seam's fake did, and the library's own roles where they need no game (the
/// <see cref="TargetBlacklist"/>, the <see cref="ThreatTracker"/> over the movement's world, the <see cref="LevelExplorer"/>).
/// </summary>
internal sealed class WalkErrands(string spot = "Akara") : ISpotDescriber, ICursorClearer, INearbyFight, INearbyLoot, INearbyObjects, IBeltRefill,
    IScreenshots, IWalkState, IPackOpener
{
    public List<string> Calls { get; } = [];

    /// <summary>The screenshots taken ("screenshot stuck").</summary>
    public List<string> Shots => [.. Calls.Where(c => c.StartsWith("screenshot ", StringComparison.Ordinal))];

    // (Stage 64: awaited, a walk inside it asynchronous.)
    public Func<Task>? OnPickUp { get; set; }

    /// <summary>Told which monsters each fight is with.</summary>
    public Action<Func<Monster, bool>>? OnFight { get; set; }

    public Action? OnDescribe { get; set; }

    /// <summary>The roles the walker takes, over <paramref name="movement"/>; <paramref name="walker"/> for the explorer.</summary>
    /// <param name="movement">Them and the monsters near them.</param>
    /// <param name="walker">The walker the explorer walks with.</param>
    /// <param name="clock">The threats' and the explorer's times.</param>
    /// <param name="moves">Their ways of moving, for the teleport's rule (none: the character never teleports on the way, as the seam's fakes had it).</param>
    /// <param name="rest">The rest and the survival check before a hop (none: never).</param>
    /// <param name="field">What the field is played for (none: nothing special).</param>
    public WalkerRoles Roles(MoveWorld movement, Func<Walker> walker, IGameClock clock, IEnumerable<IMobility>? moves = null, IHopRest? rest = null,
        D2Dotnet.Automation.Survival.FieldMode? field = null)
    {
        var blacklist = new TargetBlacklist(clock);
        return new WalkerRoles(this, this,
            new Lazy<LevelExplorer>(() => Explorer(movement, walker(), clock)),
            this, new Lazy<IMovement>(() => movement.Movement(moves ?? [])), blacklist, Threats(movement, blacklist, clock),
            RecordingBus.Over(this), new Lazy<IPackOpener>(this), field, rest: rest is null ? null : new Lazy<IHopRest>(rest));
    }

    /// <summary>
    /// The explorer over <paramref name="movement"/>, walking with <paramref name="walker"/>: only the spots passed are
    /// asked of it here; the act's map, the mercenary's kind and the repairs trip throw when asked (stage 69, step 12: as
    /// the retired ILegacyNavigation seam's proxy did), the fight is this one's.
    /// </summary>
    public LevelExplorer Explorer(MoveWorld movement, Walker walker, IGameClock clock) =>
        new(movement.Heart, movement.Monsters, System.Reflection.DispatchProxy.Create<IActMap, FakeGame.NoCombat>(),
            new Lazy<D2Dotnet.Automation.Town.IMercenaryKindCheck>(System.Reflection.DispatchProxy.Create<D2Dotnet.Automation.Town.IMercenaryKindCheck, FakeGame.NoCombat>()),
            new Lazy<D2Dotnet.Automation.Town.TownTripCheck>(() => throw new InvalidOperationException("The repairs trip was asked of an explorer that holds none.")),
            RecordingBus.Over(walker, this), clock);

    /// <summary>
    /// The threats on the way over <paramref name="movement"/>'s monsters, every one immune as the threats read them: what
    /// ends a step early is never there (the seam's fakes' MonsterToFight was false), and those coming at them are the game's.
    /// </summary>
    public ThreatTracker Threats(MoveWorld movement, TargetBlacklist blacklist, IGameClock clock) =>
        new(movement.Queries(hurts: false), blacklist, movement.Heart, movement, this, clock, RangedPositioning.MissileHalfWidth);

    // ---- ISpotDescriber ----

    public string Describe(Point at)
    {
        Calls.Add("describe");
        OnDescribe?.Invoke();
        return spot;
    }

    // ---- ICursorClearer ----

    public Task ClearCursorAsync(CancellationToken cancellationToken = default)
    {
        Calls.Add("clear cursor");
        return Task.CompletedTask;
    }

    // ---- INearbyFight ----

    public Task FightNearbyAsync(int range, Func<Monster, bool>? worth = null, CancellationToken cancellationToken = default)
    {
        Calls.Add($"fight {range} worth={worth is not null}");
        OnFight?.Invoke(worth ?? (static _ => true));
        return Task.CompletedTask;
    }

    // ---- INearbyLoot ----

    public async Task PickUpNearbyAsync(CancellationToken cancellationToken = default)
    {
        Calls.Add("pick up");
        if (OnPickUp is not null)
            await OnPickUp();
    }

    // ---- INearbyObjects ----

    public Task UseNearbyObjectsAsync(bool shrinesOnly, CancellationToken cancellationToken = default)
    {
        Calls.Add(shrinesOnly ? "shrines only" : "chests and shrines");
        return Task.CompletedTask;
    }

    // ---- IBeltRefill ----

    public Task RefillBeltWhenQuietAsync(CancellationToken cancellationToken = default)
    {
        Calls.Add("refill belt");
        return Task.CompletedTask;
    }

    // ---- IScreenshots ----

    public string Folder => "";

    public string? Screenshot(string reason)
    {
        Calls.Add($"screenshot {reason}");
        return null;
    }

    // (A picture in the screenshots' own folder is one asked for on the flow: ScreenshotLater.)
    public string? Save(string folder, string prefix, string reason, bool log) => folder == Folder ? Screenshot(reason) : null;

    public void KeepWithinBudget()
    {
    }

    public void Flush()
    {
    }

    // ---- IWalkState ----

    public bool Travelling { get; set; }

    public bool Retreating => false;

    public (Point Target, IReadOnlyList<Point>? Path)? CurrentWalk => null;

    // ---- IPackOpener ----

    public Task<bool> OpenOnPackAsync(MainPlayer player, Point at, CancellationToken cancellationToken = default) => Task.FromResult(false);
}
