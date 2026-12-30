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

    /// <summary>How many rounds for it, one a game, before an hour without. (About 40 magic wands in the five shops that have them, one in 118 with it: three rounds, on the average.)</summary>
    internal const int CurseRounds = 10;

    private bool _askedForCurse;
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
        rounds++;
        _curseRounds[key] = rounds >= CurseRounds ? (0, UtcNow.AddHours(1)) : (rounds, default);
        var home = _roles.Town;
        var towns = TownNpcs.All.Where(t => (t.Town != home || LookedOverIn != _roles.Act.Act.Seed) && (t.Town == home || _waypoints.HasBeenInAct(t.Act, _roles.Act.Act.Act)))
            .Select(t => (t.Town, Vendors: t.GearShops.Where(Trades).Where(SellsWands).ToList())).Where(t => t.Vendors.Count > 0).OrderByDescending(t => t.Town == home).ToList();
        Log(_logger, $"Round {rounds} for {why}: {string.Join(", ", towns.SelectMany(t => t.Vendors))}.");
        var bought = false;
        foreach (var (town, vendors) in towns)
        {
            if (_roles.Town != town)
                await _roles.Bus.InvokeAsync(new Navigation.TravelTo(town), cancellationToken).ConfigureAwait(false);
            await Steps.MarkAsync($"looking for {why} in {string.Join(", ", vendors)}'s shop{(vendors.Count > 1 ? "s" : "")}", cancellationToken).ConfigureAwait(false);
            bought |= await InspectAsync(ui, now: true, vendors, cancellationToken).ConfigureAwait(false);
            if (MissingCurse() is null)
            {
                Funds?.Bought(why);
                break;
            }
        }

        if (_roles.Town != home && PortalStands?.Invoke() != false)
            await _roles.Bus.InvokeAsync(new Navigation.TravelTo(home), cancellationToken).ConfigureAwait(false);
        return bought;
    }

    // The curse wanted on the swap that nothing they own has charges of.
    private SkillId? MissingCurse()
    {
        if (_profiles is not { } profiles)
            return null;
        var player = _roles.Player.Player();
        return SwapCurses.Missing(profiles.For(player), player, _rules.Difficulty, _reader.ReadInventory().Items).Select(c => (SkillId?)c).FirstOrDefault();
    }

    private bool SellsWands(MonsterId vendor) => _data.ShopSupply.SoldBy(vendor, _rules.Difficulty).Any(k => _data.IsItemType(k.Type, "wand"));
}
