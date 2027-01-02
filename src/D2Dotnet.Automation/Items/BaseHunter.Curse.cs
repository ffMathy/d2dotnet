using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Items;

// The round of the towns for a wand of the curse their build wants on the weapon swap.
public sealed partial class BaseHunter
{
    /// <summary>
    /// What a wand of Lower Resistance costs, at most: the skill alone adds 64,000 (skills.txt, "cost add"), the wand itself a few thousand.
    /// </summary>
    internal const int CurseWandCosts = 72_000;

    /// <summary>How many rounds for it before an hour without, one after the other in a new game when the shops have none that are new. (About 40 magic wands in the five shops that have them, one in 118 with it: three rounds, on the average.)</summary>
    internal const int CurseRounds = 10;

    private bool _askedForCurse;

    // What a round looks for is paid out of what nothing else may take.
    private int _heldForCurse;

    // What each vendor showed at the last look, told in the log.
    private readonly Dictionary<MonsterId, string> _shown = [];

    /// <summary>Starts a new game, whose shops have new goods; null: a round is made again in the next game they get to.</summary>
    public Func<CancellationToken, Task>? NewGame { get; init; }

    /// <summary>Whether this game has something a new one would lose (a portal at a boss, a boss hurt); null: no.</summary>
    public Func<bool>? KeepsGame { get; init; }

    private void Showed(MonsterId vendor, IReadOnlyList<Item> goods)
    {
        var now = string.Join(' ', goods.Select(g => $"{g.Class}@{g.Position.X},{g.Position.Y}/{g.Quality}").Order(StringComparer.Ordinal));
        var fresh = _shown.GetValueOrDefault(vendor) != now;
        _shown[vendor] = now;
        if (_heldForCurse > 0)
            Log(_logger, $"{vendor} shows {Magic("staf")} magic staves and {Magic("wand")} magic wands, {(fresh ? "other goods than" : "the same as")} at the last look.");

        int Magic(string type) => goods.Count(g => g.Quality == ItemQuality.Magic && g.TypeCode is { } code && _data.IsItemType(code, type));
    }

    private readonly Dictionary<(string Character, Difficulty Difficulty), (int Rounds, DateTime Next)> _curseRounds = [];

    // (Only in Hell: before it the shops are looked over with what gold there is, and one they have by chance is bought.)
    private async Task<bool> HuntCurseWandAsync(GameUi ui, int gold, CancellationToken cancellationToken)
    {
        // (Not with their portal standing: what it leads to is lost by a round or a hunt for gold, the Arreat Summit before the Ancients; run4540 20:05:12, 30 December 2026.)
        if (_askedForCurse || _roles.Field.Farming || PortalStands?.Invoke() == true || _rules.Difficulty != Difficulty.Hell || MissingCurse() is not { } curse)
            return false;
        var why = $"a wand of {Combat.SkillWords.Of(curse)} for their weapon swap";
        if (gold < CurseWandCosts + Kept)
        {
            Funds?.Request(CurseWandCosts + Kept, why);
            return false;
        }

        var key = HuntKey();
        var (rounds, next) = _curseRounds.GetValueOrDefault(key);
        if (UtcNow < next)
            return false;
        _askedForCurse = true;
        var home = _roles.Town;
        var bought = false;
        do
        {
            rounds++;
            _curseRounds[key] = rounds >= CurseRounds ? (0, UtcNow.AddHours(1)) : (rounds, default);
            bought |= await GoRoundAsync(ui, curse, why, rounds, home, cancellationToken).ConfigureAwait(false);
        }
        while (MissingCurse() == curse && rounds < CurseRounds && _shops.Purse() >= CurseWandCosts + Kept && PortalStands?.Invoke() != true
            && await NewGoodsAsync(why, rounds, cancellationToken).ConfigureAwait(false));
        if (MissingCurse() == curse)
            Log(_logger, $"After round {rounds} still without {why}.");
        if (_roles.Town != home && PortalStands?.Invoke() != false)
            await _roles.Bus.InvokeAsync(new Navigation.TravelTo(home), cancellationToken).ConfigureAwait(false);
        return bought;
    }

    // Other goods for another round: in a new game, as a shop shows the same all through one.
    // (Four towns away and back, and the same at Akara's, Drognan's, Ormus's and Malah's: 80 s for nothing at each start of the bot, which first had to see it; run4650 03:41:02-03:41:22
    // and run4661 09:24:28-09:25:48, 2 January 2027.)
    private async Task<bool> NewGoodsAsync(string why, int round, CancellationToken cancellationToken)
    {
        if (NewGame is not { } begin || KeepsGame?.Invoke() == true)
            return false;
        Log(_logger, $"Not {why} in round {round}: the shops have other goods in a new game.");
        await begin(cancellationToken).ConfigureAwait(false);
        _askedForCurse = true;
        return true;
    }

    // Every town once whose vendors can have it, this one first.
    private async Task<bool> GoRoundAsync(GameUi ui, SkillId curse, string why, int round, AreaId home, CancellationToken cancellationToken)
    {
        var here = _roles.Town;
        var towns = TownNpcs.All.Where(t => (t.Town != here || LookedOverIn != _roles.Act.Act.Seed) && (t.Town == home || _waypoints.HasBeenInAct(t.Act, _roles.Act.Act.Act)))
            .Select(t => (t.Town, Vendors: t.GearShops.Where(Trades).Where(SellsWands).ToList())).Where(t => t.Vendors.Count > 0).OrderByDescending(t => t.Town == here).ToList();
        Log(_logger, $"Round {round} for {why}: {string.Join(", ", towns.SelectMany(t => t.Vendors))}.");
        var bought = false;
        foreach (var (town, vendors) in towns)
        {
            if (_roles.Town != town)
                await _roles.Bus.InvokeAsync(new Navigation.TravelTo(town), cancellationToken).ConfigureAwait(false);
            await Steps.MarkAsync($"looking for {why} in {string.Join(", ", vendors)}'s shop{(vendors.Count > 1 ? "s" : "")}", cancellationToken).ConfigureAwait(false);
            _heldForCurse = CurseWandCosts;
            try
            {
                bought |= await InspectAsync(ui, now: true, vendors, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                _heldForCurse = 0;
            }

            if (MissingCurse() is null)
            {
                Funds?.Bought(why);
                break;
            }
        }

        return bought;
    }

    // The curse wanted on the swap that nothing they own has charges of, gone round the towns for.
    // (Not a staff of Teleport, which is bought when a shop looked over for other things has one: one magic staff in some 270 has it, staves cannot be gambled, and a round of five towns
    // shows 35 in two minutes. 14 rounds found none, where the last one's charges were used at some fifteen places in five hours; run4652 04:07:29 to run4662 09:48:47, 2 January 2027.)
    private SkillId? MissingCurse()
    {
        if (_profiles is not { } profiles)
            return null;
        var player = _roles.Player.Player();
        return SwapCurses.Missing(profiles.For(player), player, _rules.Difficulty, _reader.ReadInventory().Items)
            .Where(c => c != SkillId.Teleport).Select(c => (SkillId?)c).FirstOrDefault();
    }

    private bool SellsWands(MonsterId vendor) => _data.ShopSupply.SoldBy(vendor, _rules.Difficulty).Any(k => _data.IsItemType(k.Type, "wand"));
}
