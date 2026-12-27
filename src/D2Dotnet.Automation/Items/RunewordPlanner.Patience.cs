using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Items;

// A runeword is for good: the cube's recipe that empties sockets (Hel, a Scroll of Town Portal and the item) gives the base
// back but destroys the runes in it (maxroll.gg, "Horadric Cube Recipes"; Blizzard's forum, "How do I remove the runes from a
// socketed runeword?"; PC Gamer's recipe list). So a runeword their runes make only once is not put in a poor base when a far
// better one can be bought here; with runes for another, it is made now and made again in the better base when one comes.
public sealed partial class RunewordPlanner
{
    /// <summary>How much more the best base a shop sells here must add before a runeword waits for it.</summary>
    public const double WaitWhenBetterBy = 1.5;

    /// <summary>The longest a runeword waits for a better base (in this run of the bot) before it is made in what the character has.</summary>
    public static readonly TimeSpan LongestWait = TimeSpan.FromHours(1);

    private readonly Dictionary<string, DateTime> _waitingSince = new(StringComparer.Ordinal);

    /// <summary>How many times the <paramref name="owned"/> runes make <paramref name="runeword"/>.</summary>
    public static int Copies(RunewordInfo runeword, IReadOnlyDictionary<ItemId, int> owned)
    {
        ArgumentNullException.ThrowIfNull(runeword);
        ArgumentNullException.ThrowIfNull(owned);
        return runeword.Runes.GroupBy(r => r).Select(g => owned.GetValueOrDefault(g.Key) / g.Count()).DefaultIfEmpty(0).Min();
    }

    /// <summary>
    /// Whether <paramref name="plan"/> should wait for <paramref name="better"/> (the same runeword in a base a shop sells here):
    /// the runes make it only once (<paramref name="copies"/>), and the better base adds <see cref="WaitWhenBetterBy"/> times as
    /// much and a runeword's worth (<see cref="WorthMaking"/>) more.
    /// </summary>
    public static bool WaitsFor(RunewordPlan plan, RunewordPlan? better, int copies)
    {
        ArgumentNullException.ThrowIfNull(plan);
        return copies < 2 && better is not null && better.Runeword.Name == plan.Runeword.Name && better.ForMercenary == plan.ForMercenary
               && better.Gain >= plan.Gain * WaitWhenBetterBy && better.Gain - plan.Gain >= WorthMaking;
    }

    /// <summary>
    /// The base a shop of any town sells at this difficulty that makes <paramref name="plan"/>'s runeword, for the same one, when
    /// it is clearly better and the runes make it only once (see <see cref="WaitsFor"/>), and the runeword has not waited
    /// <see cref="LongestWait"/> already; null to make it now.
    /// </summary>
    public RunewordPlan? BetterBaseToWaitFor(RunewordPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var key = $"{plan.Runeword.Name}|{plan.ForMercenary}";
        if (_waitingSince.TryGetValue(key, out var since) && UtcNow - since >= LongestWait)
            return null;
        var copies = Copies(plan.Runeword, OwnedRunes());
        if (copies >= 2 || HadAgain(plan.Runeword))
            return null;
        var kinds = TownNpcs.All.SelectMany(t => t.GearShops).Distinct().SelectMany(v => _data.ShopSupply.SoldBy(v, _gear.Difficulty));
        var better = WantedAmong(kinds).Where(p => p.Runeword.Name == plan.Runeword.Name && p.ForMercenary == plan.ForMercenary).MaxBy(p => p.Gain);
        if (!WaitsFor(plan, better, copies))
            return null;
        _waitingSince.TryAdd(key, UtcNow);
        return better;
    }

    // One in so many runs to the Countess drops a rune that is had again soon enough.
    private const double HadAgainWithinRuns = 30;

    /// <summary>Whether each of the runeword's runes is one the Countess of this difficulty drops often enough to have it again for a better base later.</summary>
    // (Insight for the mercenary, the mana of a Sorceress of Hell, was kept out of a Voulge with four sockets for a Poleaxe not yet found, its dearest rune
    // Sol; run4211 03:07:27, 27 December 2026. Up to Ral in Normal, Io in Nightmare and Ist in Hell: treasureclassex.txt, maxroll.gg "Countess Farming
    // Guide" and diablo2.wiki.fextralife.com "The Countess".)
    internal bool HadAgain(RunewordInfo runeword) => runeword.Runes.All(r => CountessChance(r, _gear.Difficulty) * HadAgainWithinRuns >= 1);

    // True while a wait named by key has lasted less than LongestWait; its first ask starts it. (Runes kept for a better
    // runeword whose base never came kept Malice out of a Barbarian's hands for good: Steel waited for a Bastard Sword with
    // two sockets through all of Act 2 and into Act 3, while they swung a Grand Scepter of 8 to 18 and missed, run3700.)
    private bool KeepsWaiting(string key)
    {
        _waitingSince.TryAdd(key, UtcNow);
        return UtcNow - _waitingSince[key] < LongestWait;
    }
}
