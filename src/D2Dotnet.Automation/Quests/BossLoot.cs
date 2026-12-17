using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Quests;

/// <summary>What a fallen quest boss (or the Hellforge) dropped and where, until it is picked up.</summary>
/// <param name="From">Who dropped it, as a player says it ("Izual", "the Hellforge").</param>
/// <param name="Area">The level it lies in.</param>
/// <param name="At">Where it lies.</param>
public sealed record OwedDrop(string From, AreaId Area, Point At);

/// <summary>
/// The drop still to be picked up in this game: kept over a trip to town, so she goes back for it before anything else, and
/// forgotten with the game, whose items are gone.
/// </summary>
public sealed class OwedLoot
{
    /// <summary>The drop still lying; null: nothing is owed.</summary>
    public OwedDrop? Drop { get; private set; }

    /// <summary>How many times she went back for it.</summary>
    public int Returns { get; private set; }

    /// <summary><paramref name="drop"/> lies there, or is about to.</summary>
    public void Owe(OwedDrop drop)
    {
        ArgumentNullException.ThrowIfNull(drop);
        if (drop != Drop)
            (Drop, Returns) = (drop, 0);
    }

    /// <summary>She sets out for it again.</summary>
    public void GoingBack() => Returns++;

    /// <summary>It is picked up, or given up.</summary>
    public void Settle() => (Drop, Returns) = (null, 0);

    /// <summary>A new game: what lay in the old one is lost. Returns it, to be told.</summary>
    public OwedDrop? ForgetGame()
    {
        var lost = Drop;
        Settle();
        return lost;
    }
}

/// <summary>
/// A quest boss killed and his drop picked up where he fell before she goes anywhere: once his body is down, with the
/// monsters about him fought first. An interrupt leaves it owed (<see cref="OwedLoot"/>), and <see cref="GoBackAsync"/>
/// fetches it in the same game.
/// </summary>
/// <param name="services">What the quests' steps are taken with.</param>
public sealed class BossLoot(QuestServices services)
{
    private const int FightWithin = 20, PickUpWithin = 30, MaxReturns = 2, Rounds = 3;

    // The modes of a monster dying and dead (monmode.txt: DT 0, DD 12).
    internal const uint Dying = 0, Dead = 12;

    // (The longest deaths, Diablo's and Baal's, take some seconds; what they drop lies once the body is down.)
    private static readonly TimeSpan DownWithin = TimeSpan.FromSeconds(10);

    private OwedLoot Owed => services.Acts.Owed;

    /// <summary>
    /// Fights the boss <paramref name="isBoss"/> picks (<paramref name="name"/>) by <paramref name="fight"/>, then picks up
    /// his drop; what <paramref name="fight"/> says (true: he is dead).
    /// </summary>
    public async Task<bool> KillAsync(Func<Monster, bool> isBoss, string name, Func<Func<Monster, bool>, Task<bool>> fight, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(isBoss);
        ArgumentNullException.ThrowIfNull(fight);
        var area = services.Player().Area;
        // (Where he fell: where the fight last saw him alive, as she stands a screen off.)
        Monster? last = services.ReadMonsters().FirstOrDefault(isBoss);
        bool Watched(Monster m)
        {
            if (!isBoss(m))
                return false;
            last = m;
            return true;
        }

        var ended = false;
        try
        {
            var dead = await fight(Watched).ConfigureAwait(false);
            ended = true;
            if (!dead)
                return false;
        }
        finally
        {
            // (Interrupted at the moment he fell: his drop lies there all the same.)
            if (!ended && last is { } hurt && Body(hurt.Id) is { } down)
                Owed.Owe(new OwedDrop(name, area, down.Position));
        }

        Log($"{char.ToUpperInvariant(name[0])}{name[1..]} killed.");
        services.Proof($"{name} killed");
        if (last is { } fell && services.Player().Area == area)
            await TakeAsync(new OwedDrop(name, area, Body(fell.Id)?.Position ?? fell.Position), fell.Id, cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// <see cref="KillAsync"/> as a routine: the boss fought by the routine <paramref name="fight"/> makes (given who to watch
    /// and where to say he died), then his drop picked up; whether he died put in <paramref name="killed"/>.
    /// </summary>
    /// <param name="isBoss">Which monster is the boss.</param>
    /// <param name="name">His name, as a player says it.</param>
    /// <param name="fight">The fight, given the boss watched and the box for his death.</param>
    /// <param name="killed">Set true once he is dead.</param>
    public Routine Kill(Func<Monster, bool> isBoss, string name, Func<Func<Monster, bool>, StrongBox<bool>, Routine> fight, StrongBox<bool> killed)
    {
        ArgumentNullException.ThrowIfNull(isBoss);
        ArgumentNullException.ThrowIfNull(fight);
        ArgumentNullException.ThrowIfNull(killed);
        return ct => KillCore(isBoss, name, fight, killed, ct);
    }

    private async IAsyncEnumerable<RoutineMark> KillCore(Func<Monster, bool> isBoss, string name, Func<Func<Monster, bool>, StrongBox<bool>, Routine> fight,
        StrongBox<bool> killed, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var area = services.Player().Area;
        // (Where he fell: where the fight last saw him alive, as she stands a screen off.)
        Monster? last = services.ReadMonsters().FirstOrDefault(isBoss);
        bool Watched(Monster m)
        {
            if (!isBoss(m))
                return false;
            last = m;
            return true;
        }

        var ended = false;
        var dead = new StrongBox<bool>();
        try
        {
            await foreach (var mark in fight(Watched, dead)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
            ended = true;
        }
        finally
        {
            // (Interrupted at the moment he fell: his drop lies there all the same.)
            if (!ended && last is { } hurt && Body(hurt.Id) is { } down)
                Owed.Owe(new OwedDrop(name, area, down.Position));
        }

        if (!dead.Value)
            yield break;
        killed.Value = true;
        Log($"{char.ToUpperInvariant(name[0])}{name[1..]} killed.");
        services.Proof($"{name} killed");
        if (last is { } fell && services.Player().Area == area)
        {
            await foreach (var mark in Take(new OwedDrop(name, area, Body(fell.Id)?.Position ?? fell.Position), fell.Id)(cancellationToken)
                               .WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
        }
    }

    /// <summary>Picks up <paramref name="drop"/>, owed until done; with the body of <paramref name="body"/> waited for first.</summary>
    public Task TakeAsync(OwedDrop drop, UnitId? body = null, CancellationToken cancellationToken = default) =>
        services.Runner.RunAsync(Take(drop, body), cancellationToken: cancellationToken);

    /// <summary><see cref="TakeAsync"/> as a routine: the walk to the drop, the fights and the pick-ups nested.</summary>
    /// <param name="drop">What is owed.</param>
    /// <param name="body">The boss whose body is waited for first, if any.</param>
    public Routine Take(OwedDrop drop, UnitId? body = null)
    {
        ArgumentNullException.ThrowIfNull(drop);
        return ct => TakeCore(drop, body, ct);
    }

    private async IAsyncEnumerable<RoutineMark> TakeCore(OwedDrop drop, UnitId? body, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        Owed.Owe(drop);
        var clock = services.Clock;
        var since = clock.Time.GetUtcNow();
        while (body is { } id && services.ReadMonsters().Any(m => m.Id == id && m.Mode == Dying) && clock.Time.GetUtcNow() - since < DownWithin)
        {
            if (services.Enemies(services.Player().Position, FightWithin).Any())
                await foreach (var mark in services.FightNearby(FightWithin)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                    yield return mark;
            await clock.DelayAsync(TimeSpan.FromMilliseconds(50), "BossLoot.BodyDown", cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        if (services.Player().Position.DistanceTo(drop.At) > 8)
            await foreach (var mark in services.Walk(drop.At, arriveWithin: 6, what: $"what {drop.From} dropped")(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
        var lay = Lying(drop.At);
        for (var round = 0; round < Rounds; round++)
        {
            await foreach (var mark in services.FightNearby(FightWithin)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
            await foreach (var mark in services.PickUp(PickUpWithin)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
            // (The pick-up leaves off when a monster comes near: that one fought, then the rest.)
            if (!services.Enemies(services.Player().Position, 10).Any())
                break;
        }

        // Taken: what she carries now (in her bag, belt or cube), not what is no longer seen lying there: after a trip to
        // town for room, unique Greaves out of sight were counted as taken while they lay on (17 December 2026).
        var carried = services.ReadItems().Where(i => i.Location != ItemLocation.Ground).Select(i => i.Id).ToHashSet();
        var taken = lay.Where(i => carried.Contains(i.Id)).ToList();
        var left = lay.Count - taken.Count;
        var things = taken.Count == 1 ? "1 thing" : $"{taken.Count} things";
        Log($"Looted {drop.From}: " + (lay.Count == 0 ? "nothing lay there."
            : taken.Count == 0 ? $"nothing worth taking among the {left} lying there."
            : $"{things} taken ({string.Join(", ", taken.Select(Named))}), {left} left{(left > 0 ? $" ({string.Join(", ", lay.Where(i => !carried.Contains(i.Id)).Select(Named))})" : "")}."));
        Owed.Settle();
    }

    /// <summary>
    /// With a drop owed in this game: back to it (through her own portal when it leads there, else the way a traveller goes)
    /// and it is picked up. Twice at most; then it is left, with a line.
    /// </summary>
    public Task GoBackAsync(CancellationToken cancellationToken = default) => services.Runner.RunAsync(GoBack(), cancellationToken: cancellationToken);

    /// <summary><see cref="GoBackAsync"/> as a routine: the way back and the pick-up nested.</summary>
    public Routine GoBack() => GoBackCore;

    private async IAsyncEnumerable<RoutineMark> GoBackCore([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        if (Owed.Drop is not { } drop)
            yield break;
        if (Owed.Returns >= MaxReturns)
        {
            Log($"What {drop.From} dropped is left lying: she went back for it {Owed.Returns} times.");
            Owed.Settle();
            yield break;
        }

        Owed.GoingBack();
        Log($"Back for what {drop.From} dropped.");
        if (services.Player().Area != drop.Area)
        {
            yield return new RoutineMark($"back through her town portal for what {drop.From} dropped");
            if (!await services.ReturnThroughPortalAsync(drop.Area, cancellationToken).ConfigureAwait(false))
            {
                await foreach (var mark in services.Travel(drop.Area)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                    yield return mark;
            }
        }

        await foreach (var mark in Take(drop)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
            yield return mark;
    }

    /// <summary>A new game: a drop still owed is gone with the old one, and said to be.</summary>
    public void ForgetGame()
    {
        if (Owed.ForgetGame() is { } lost)
            Log($"What {lost.From} dropped is lost with the old game.");
    }

    private Monster? Body(UnitId boss) => services.ReadMonsters().FirstOrDefault(m => m.Id == boss && m.Mode is Dying or Dead);

    private List<Item> Lying(Point at) =>
        services.ReadItems().Where(i => i.Location == ItemLocation.Ground && i.Position.DistanceTo(at) <= PickUpWithin).ToList();

    private static string Named(Item item) =>
        (item.Quality is ItemQuality.Magic or ItemQuality.Rare or ItemQuality.Set or ItemQuality.Unique or ItemQuality.Crafted ? item.Quality + " " : "") + item.Class;

    private void Log(string line) => QuestSteps.Log(services.Logger, line);
}
