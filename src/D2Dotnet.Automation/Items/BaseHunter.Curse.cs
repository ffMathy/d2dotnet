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

    // A Staff of Teleportation: the skill alone adds 16,000, the rest goes by its level and the staff.
    private const int TeleportStaffCosts = 26_000;

    private static int CostsOf(SkillId skill) => skill == SkillId.Teleport ? TeleportStaffCosts : CurseWandCosts;

    private static string WeaponWith(SkillId skill) => skill == SkillId.Teleport ? "staff" : "wand";

    /// <summary>How many rounds for it before an hour without, one after the other as long as the shops have new goods. (About 40 magic wands in the five shops that have them, one in 118 with it: three rounds, on the average.)</summary>
    internal const int CurseRounds = 10;

    // (One magic staff in 270 has it, and Akara and Drognan show about 18 between them: with two towns to go to, each round after the first is one of them.)
    private const int TeleportRounds = 30;

    private static int RoundsFor(SkillId skill) => skill == SkillId.Teleport ? TeleportRounds : CurseRounds;

    private bool _askedForCurse;

    // What a round looks for is paid out of what nothing else may take.
    private int _heldForCurse;

    // What each vendor showed at the last look: the same again, and there is nothing new to go round for.
    private readonly Dictionary<MonsterId, string> _shown = [];
    private bool _newGoods;

    private void Showed(MonsterId vendor, IEnumerable<Item> goods)
    {
        var now = string.Join(' ', goods.Select(g => $"{g.Class}@{g.Position.X},{g.Position.Y}/{g.Quality}").Order(StringComparer.Ordinal));
        _newGoods |= _shown.GetValueOrDefault(vendor) != now;
        _shown[vendor] = now;
    }

    private readonly Dictionary<(string Character, Difficulty Difficulty), (int Rounds, DateTime Next)> _curseRounds = [];

    // (Only in Hell: before it the shops are looked over with what gold there is, and one they have by chance is bought.)
    private async Task<bool> HuntCurseWandAsync(GameUi ui, int gold, CancellationToken cancellationToken)
    {
        // (Not with their portal standing: what it leads to is lost by a round or a hunt for gold, the Arreat Summit before the Ancients; run4540 20:05:12, 30 December 2026.)
        if (_askedForCurse || _roles.Field.Farming || PortalStands?.Invoke() == true || _rules.Difficulty != Difficulty.Hell || MissingCurse() is not { } curse)
            return false;
        var why = $"a {WeaponWith(curse)} of {Combat.SkillWords.Of(curse)} for their weapon swap";
        if (gold < CostsOf(curse) + Kept)
        {
            Funds?.Request(CostsOf(curse) + Kept, why);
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
            _curseRounds[key] = rounds >= RoundsFor(curse) ? (0, UtcNow.AddHours(1)) : (rounds, default);
            _newGoods = false;
            bought |= await GoRoundAsync(ui, curse, why, rounds, home, cancellationToken).ConfigureAwait(false);
        }
        while (MissingCurse() == curse && _newGoods && rounds < RoundsFor(curse) && _shops.Purse() >= CostsOf(curse) + Kept && PortalStands?.Invoke() != true);
        if (MissingCurse() == curse)
            Log(_logger, $"No {why} after round {rounds}: {(_newGoods ? "enough for now" : "the shops show what they did, so not again in this game")}.");
        if (_roles.Town != home && PortalStands?.Invoke() != false)
            await _roles.Bus.InvokeAsync(new Navigation.TravelTo(home), cancellationToken).ConfigureAwait(false);
        return bought;
    }

    // Every town once whose vendors can have it, this one first.
    private async Task<bool> GoRoundAsync(GameUi ui, SkillId curse, string why, int round, AreaId home, CancellationToken cancellationToken)
    {
        var here = _roles.Town;
        var towns = TownNpcs.All.Where(t => (t.Town != here || LookedOverIn != _roles.Act.Act.Seed) && (t.Town == home || _waypoints.HasBeenInAct(t.Act, _roles.Act.Act.Act)))
            .Select(t => (t.Town, Vendors: t.GearShops.Where(Trades).Where(v => SellsFor(v, curse)).ToList())).Where(t => t.Vendors.Count > 0).OrderByDescending(t => t.Town == here).ToList();
        Log(_logger, $"Round {round} for {why}: {string.Join(", ", towns.SelectMany(t => t.Vendors))}.");
        var bought = false;
        foreach (var (town, vendors) in towns)
        {
            if (_roles.Town != town)
                await _roles.Bus.InvokeAsync(new Navigation.TravelTo(town), cancellationToken).ConfigureAwait(false);
            await Steps.MarkAsync($"looking for {why} in {string.Join(", ", vendors)}'s shop{(vendors.Count > 1 ? "s" : "")}", cancellationToken).ConfigureAwait(false);
            _heldForCurse = CostsOf(curse);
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

    // The curse wanted on the swap that nothing they own has charges of.
    private SkillId? MissingCurse()
    {
        if (_profiles is not { } profiles)
            return null;
        var player = _roles.Player.Player();
        return SwapCurses.Missing(profiles.For(player), player, _rules.Difficulty, _reader.ReadInventory().Items).Select(c => (SkillId?)c).FirstOrDefault();
    }

    private bool SellsFor(MonsterId vendor, SkillId skill) => _data.ShopSupply.SoldBy(vendor, _rules.Difficulty).Any(k => _data.IsItemType(k.Type, skill == SkillId.Teleport ? "staf" : "wand"));
}
