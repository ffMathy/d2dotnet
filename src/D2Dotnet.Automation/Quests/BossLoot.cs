using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Quests;

/// <summary>What a fallen quest boss (or the Hellforge) dropped and where, until it is picked up.</summary>
/// <param name="From">Who dropped it, as a player says it ("Izual", "the Hellforge").</param>
/// <param name="Area">The level it lies in.</param>
/// <param name="At">Where it lies.</param>
public sealed record OwedDrop(string From, AreaId Area, Point At);

/// <summary>
/// The drop still to be picked up in this game: kept over a trip to town, so the character goes back for it before anything else, and
/// forgotten with the game, whose items are gone.
/// </summary>
public sealed class OwedLoot
{
    /// <summary>The drop still lying; null: nothing is owed.</summary>
    public OwedDrop? Drop { get; private set; }

    /// <summary>How many times the character went back for it.</summary>
    public int Returns { get; private set; }

    // A boss the character had to leave alive: where they stood, the quests whose goal was met then, their life in percent and the time.
    internal (OwedDrop Where, IReadOnlySet<QuestId> Met, double Life, DateTime At)? LeftAlive { get; set; }

    /// <summary>True while a boss the character had to leave has lost half of their life or more and not yet got it back: they are finished before anything else, and the game is not left.</summary>
    /// <param name="now">The time now (UTC).</param>
    // (Radament left at 25 % for a potion, 11,632 gold after the shopping, and the character off to the Jail for gold and into a new game, where they stood with
    // all of their life again; run4199 00:30:58-00:36:48, 27 December 2026.)
    // (Not an Ancient, whole again as the character leaves: Korlic left at 37 %, and with 8,965 gold, no mana potion and the mercenary dead the character went
    // back up at once, a gold hunt put off for a boss who was not hurt any more; run4266 16:31:58-16:36:21, the same day.)
    public bool HurtBossWaits(DateTime now) => LeftAlive is { Life: <= 50 } left && !left.Where.Area.BeginsAnew() && now - left.At < Act4.ChaosSanctuaryProgress.LifeKeptFor;

    /// <summary><paramref name="drop"/> lies there, or is about to.</summary>
    public void Owe(OwedDrop drop)
    {
        ArgumentNullException.ThrowIfNull(drop);
        if (drop != Drop)
            (Drop, Returns) = (drop, 0);
    }

    /// <summary>The rare rune (from Fal up) the character has to leave lying in <paramref name="area"/>, if there is one: they come back for it. Returns it, to be told; a drop owed already stays the one.</summary>
    /// <param name="area">The level left.</param>
    /// <param name="items">All that is seen, on the ground too.</param>
    public Item? OweRune(AreaId area, IEnumerable<Item> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        if (Drop is not null || items.FirstOrDefault(i => i.Location == ItemLocation.Ground && Items.KeepPolicy.IsPrized(i)) is not { } rune)
            return null;
        Owe(new OwedDrop("a monster", area, rune.Position));
        return rune;
    }

    /// <summary>The character sets out for it again.</summary>
    public void GoingBack() => Returns++;

    /// <summary>It is picked up, or given up.</summary>
    public void Settle() => (Drop, Returns) = (null, 0);

    /// <summary>A new game: what lay in the old one is lost. Returns it, to be told.</summary>
    public OwedDrop? ForgetGame()
    {
        var lost = Drop;
        Settle();
        LeftAlive = null;
        return lost;
    }
}

/// <summary>
/// A quest boss killed and their drop picked up where they fell before the character goes anywhere: once their body is down, with the
/// monsters about them fought first. An interrupt leaves it owed (<see cref="OwedLoot"/>), and <see cref="GoBackAsync"/>
/// fetches it in the same game.
/// </summary>
/// <param name="services">What the quests' steps are taken with.</param>
public sealed class BossLoot(QuestServices services)
{
    private readonly StepScope _steps = new();

    private const int FightWithin = 20, PickUpWithin = 30, MaxReturns = 2, Rounds = 3, InSight = 25, Bouts = 5;

    // The modes of a monster dying and dead (monmode.txt: DT 0, DD 12).
    internal const uint Dying = 0, Dead = 12;

    // (The longest deaths, Diablo's and Baal's, take some seconds; what they drop lies once the body is down.)
    private static readonly TimeSpan DownWithin = TimeSpan.FromSeconds(10);

    private OwedLoot Owed => services.Acts.Owed;

    /// <summary>
    /// Fights the boss <paramref name="isBoss"/> picks (<paramref name="name"/>) by <paramref name="fight"/>, then picks up
    /// their drop; what <paramref name="fight"/> says (true: they are dead).
    /// </summary>
    public async Task<bool> KillAsync(Func<Monster, bool> isBoss, string name, Func<Func<Monster, bool>, Task<bool>> fight, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(isBoss);
        ArgumentNullException.ThrowIfNull(fight);
        var area = services.Player().Area;
        // (Where they fell: where the fight last saw them alive, as the character stands a screen off.)
        Monster? last = services.ReadMonsters().FirstOrDefault(isBoss);
        bool Watched(Monster m)
        {
            if (!isBoss(m))
                return false;
            last = m;
            return true;
        }

        var ended = false;
        var met = GoalsMet();
        Owed.LeftAlive = null;
        try
        {
            var dead = await fight(Watched).ConfigureAwait(false);
            for (var bout = 1; dead && bout < Bouts && last is { } seen && services.Player().Area == area && await StillStandsAsync(isBoss, seen, name, met, cancellationToken).ConfigureAwait(false); bout++)
                dead = await fight(Watched).ConfigureAwait(false);
            ended = true;
            if (!dead)
                return false;
        }
        finally
        {
            // (Interrupted at the moment they fell: their drop lies there all the same.)
            if (!ended && last is { } hurt)
            {
                if (Body(hurt.Id) is { } down)
                    Owed.Owe(new OwedDrop(name, area, down.Position));
                else
                    Owed.LeftAlive = (new OwedDrop(name, area, hurt.Position), GoalsMet(), hurt.LifePercent ?? 100, services.Clock.Time.GetUtcNow().UtcDateTime);
            }
        }

        Log($"{char.ToUpperInvariant(name[0])}{name[1..]} killed.");
        services.Proof($"{name} killed");
        if (last is { } fell && services.Player().Area == area)
            await TakeAsync(new OwedDrop(name, area, Body(fell.Id)?.Position ?? fell.Position), fell.Id, cancellationToken).ConfigureAwait(false);
        return true;
    }

    // Out of sight is not dead: with no body and no goal met, where the boss was last seen is looked at first, from as far off as it is in sight.
    // (Back through the portal with potions, Mephisto, at 71 % and 35 off, was not read yet and "killed": the character hopped beside them for the drop, and lost 40 % of
    // their life there; run4240 09:31:41-09:31:46, 27 December 2026.)
    private async Task<bool> StillStandsAsync(Func<Monster, bool> isBoss, Monster seen, string name, HashSet<QuestId> met, CancellationToken cancellationToken)
    {
        bool Stands() => services.ReadMonsters().Any(m => isBoss(m) && m.LifePercent != 0);
        bool Fell() => Body(seen.Id) is not null || !GoalsMet().IsSubsetOf(met);
        if (Fell())
            return false;
        if (!Stands() && services.Player().Position.DistanceTo(seen.Position) > InSight)
            await services.WalkAsync(seen.Position, InSight, () => Stands() || Fell(), $"where {name} was last seen", cancellationToken).ConfigureAwait(false);
        if (!Stands() || Fell())
            return false;
        Log($"{char.ToUpperInvariant(name[0])}{name[1..]} still stands: the fight goes on.");
        return true;
    }

    /// <summary>Picks up <paramref name="drop"/>, owed until done; with the body of <paramref name="body"/> waited for first.</summary>
    // (The walk to the drop, the fights and the pick-ups nested.)
    public async Task TakeAsync(OwedDrop drop, UnitId? body = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(drop);
        Owed.Owe(drop);
        var clock = services.Clock;
        var since = clock.Time.GetUtcNow();
        // (The panel said "Waiting for Diablo at the star" for the 8 seconds the dead Diablo took to fall; run4114 21:20:45, 25 December 2026.)
        // (With no life left and not among the bodies yet, they are about to fall.)
        bool Falling() => body is { } id && (services.ReadCorpses().Any(m => m.Id == id && m.Mode == Dying) || services.ReadMonsters().Any(m => m.Id == id && m.LifePercent == 0));
        if (Falling())
            await services.Steps.MarkAsync($"waiting for what {drop.From} drops", cancellationToken).ConfigureAwait(false);
        while (Falling() && clock.Time.GetUtcNow() - since < DownWithin)
        {
            if (services.Enemies(services.Player().Position, FightWithin).Any())
                await services.FightRoundObjectAsync(FightWithin, cancellationToken).ConfigureAwait(false);
            await clock.DelayAsync(TimeSpan.FromMilliseconds(50), "BossLoot.BodyDown", cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        // (What is picked up on the way there counts: three runes of the Countess's taken so, and "nothing worth taking" said; run4180 16:24:58.)
        var before = Lying(drop.At);
        var had = services.ReadItems().Where(i => i.Location != ItemLocation.Ground).Select(i => i.Id).ToHashSet();
        if (services.Player().Position.DistanceTo(drop.At) > 8)
            await services.WalkAsync(drop.At, arriveWithin: 6, what: $"what {drop.From} dropped", cancellationToken: cancellationToken).ConfigureAwait(false);
        // (Each has another id once the character has been to town and back: what was taken after a trip to sell was told as left, and what was
        // left was told twice; run4183 17:52:23, 26 December 2026.)
        static bool Same(Item one, Item other) => one.Id == other.Id || (one.Class, one.Quality, one.Position) == (other.Class, other.Quality, other.Position);
        var lay = before.Concat(Lying(drop.At).Where(i => !before.Any(b => Same(b, i)))).ToList();
        for (var round = 0; round < Rounds; round++)
        {
            await services.FightRoundObjectAsync(FightWithin, cancellationToken).ConfigureAwait(false);
            await services.PickUpAsync(PickUpWithin, cancellationToken: cancellationToken).ConfigureAwait(false);
            // (The pick-up leaves off when a monster comes near: that one fought, then the rest.)
            if (!services.Enemies(services.Player().Position, 10).Any())
                break;
        }

        // Taken: what the character carries now (in their bag, belt or cube), not what is no longer seen lying there: after a trip to
        // town for room, unique Greaves out of sight were counted as taken while they lay on (17 December 2026).
        var carried = services.ReadItems().Where(i => i.Location != ItemLocation.Ground).ToList();
        var still = Lying(drop.At);
        var come = carried.Where(i => !had.Contains(i.Id) && !lay.Any(l => l.Id == i.Id)).ToList();
        // (Gold goes into the purse and is never seen among what is carried: every heap picked up at Mephisto was told as left; run4373 19:39:35, 28 December 2026.)
        bool Taken(Item i) => carried.Any(c => c.Id == i.Id) || i.Class == ItemId.Gold && !still.Any(s => Same(s, i))
            || !still.Any(s => Same(s, i)) && come.FirstOrDefault(c => (c.Class, c.Quality) == (i.Class, i.Quality)) is { } under && come.Remove(under);
        var taken = lay.Where(Taken).ToList();
        var left = lay.Count - taken.Count;
        var things = taken.Count == 1 ? "1 thing" : $"{taken.Count} things";
        Log($"Looted {drop.From}: " + (lay.Count == 0 ? "nothing lay there."
            : taken.Count == 0 ? $"nothing worth taking among the {left} lying there ({string.Join(", ", lay.Select(Named))})."
            : $"{things} taken ({string.Join(", ", taken.Select(Named))}), {left} left{(left > 0 ? $" ({string.Join(", ", lay.Except(taken).Select(Named))})" : "")}."));
        // (Why a potion no vendor sells was left cannot be read from the rest: two Full Rejuvenation Potions lay on at the Hellforge, 4 cells free in the bag and none in the
        // belt; run4245 10:44:13, 27 December 2026.)
        if (still.Where(i => i.IsRejuvenationPotion).ToList() is { Count: > 0 } potions)
        {
            var (me, belt) = (services.Player().Position, services.ReadItems().Where(i => i.Location == ItemLocation.Belt).ToList());
            Log($"Rejuvenations left by {drop.From}: " + string.Join("; ", potions.Select(p => $"{p.Class} {p.Position.DistanceTo(me):F0} from them, {services.Enemies(p.Position, 10).Count} monsters within 10 of it"))
                + $". {services.Enemies(me, 10).Count} within 10 of them, {belt.Count} potions in the belt, {carried.Count(i => i.Location == ItemLocation.Inventory)} things in the bag.");
        }

        Owed.Settle();
    }

    /// <summary>
    /// With a drop owed in this game: back to it (through their own portal when it leads there, else the way a traveller goes)
    /// and it is picked up. Twice at most; then it is left, with a line.
    /// </summary>
    // (The way back and the pick-up nested.)
    public async Task GoBackAsync(CancellationToken cancellationToken = default)
    {
        // (Dead of what burnt or fell on them after the character had left: the quest log tells. Radament, left at 1 % of their life in a Meteor's fire, fell a
        // second later; Atma was told, the quest taken for done, and the Book of Skill lay on; run4195 23:52:36-23:53:20, 26 December 2026.)
        if (Owed.Drop is null && Owed.LeftAlive is { } left && !GoalsMet().IsSubsetOf(left.Met))
        {
            Log($"{char.ToUpperInvariant(left.Where.From[0])}{left.Where.From[1..]} died after the character had left.");
            Owed.LeftAlive = null;
            Owed.Owe(left.Where);
        }

        if (Owed.Drop is not { } drop)
            return;
        if (Owed.Returns >= MaxReturns)
        {
            Log($"What {drop.From} dropped is left lying: the character went back for it {Owed.Returns} times.");
            Owed.Settle();
            return;
        }

        Owed.GoingBack();
        Log($"Back for what {drop.From} dropped.");
        if (services.Player().Area != drop.Area)
        {
            await _steps.MarkAsync($"back through their town portal for what {drop.From} dropped", cancellationToken).ConfigureAwait(false);
            if (!await services.ReturnThroughPortalAsync(drop.Area, cancellationToken).ConfigureAwait(false))
            {
                await services.TravelAsync(drop.Area, cancellationToken).ConfigureAwait(false);
            }
        }

        await TakeAsync(drop, cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    /// <summary>A new game: a drop still owed is gone with the old one, and said to be.</summary>
    public void ForgetGame()
    {
        if (Owed.ForgetGame() is { } lost)
            Log($"What {lost.From} dropped is lost with the old game.");
    }

    // (Among the bodies: the monsters read are the living only, so no boss's drop was ever owed after an interrupt. Radament fell at the last
    // of the character's mana, off to town at once, and the Book of Skill was left lying; run4019 19:13:29-33, 24 December 2026.)
    private Monster? Body(UnitId boss) => services.ReadCorpses().FirstOrDefault(m => m.Id == boss);

    private HashSet<QuestId> GoalsMet() => [.. Enum.GetValues<QuestId>().Where(q => services.QuestState(q).IsGoalMet())];

    private List<Item> Lying(Point at) =>
        services.ReadItems().Where(i => i.Location == ItemLocation.Ground && i.Position.DistanceTo(at) <= PickUpWithin).ToList();

    private static string Named(Item item) =>
        (item.Quality is ItemQuality.Magic or ItemQuality.Rare or ItemQuality.Set or ItemQuality.Unique or ItemQuality.Crafted ? item.Quality + " " : "") + item.Class;

    private void Log(string line) => QuestSteps.Log(services.Logger, line);
}
