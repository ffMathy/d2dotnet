using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Items;

// The runewords already made, which are not wanted again, and whether the Countess's runes are worth the time they take.
public sealed partial class RunewordPlanner
{
    /// <summary>
    /// What an hour of Countess runs must add for them to go: less is had sooner by going on. (Learned from 2026-12-14: an Io
    /// for +50 in about 16 runs, 63 an hour, is not worth it whoever wears it; a Spirit of +298 in as many as 30 runs, 199 an
    /// hour, is.)
    /// </summary>
    public const double WorthAnHour = 150;

    // A runeword made: where it is worn, and whether it takes both hands.
    private sealed record MadeRuneword(RunewordInfo Runeword, GearSlot Slot, bool TwoHanded);

    // The targets passed over for their time, logged once each.
    private readonly HashSet<string> _notWorthTheRuns = new(StringComparer.Ordinal);

    // In the bag or on any page of the stash. (A broken one is repaired, not made again; an ethereal one cannot be.)
    private static bool LiesReady(Item item) => item.Location is ItemLocation.Inventory or ItemLocation.Stash or ItemLocation.SharedStash or ItemLocation.Cube;

    private List<MadeRuneword> MadeFor(IEnumerable<Item> items, Func<Item, GearSlot> slotOf, Func<Item, bool> takesBoth) =>
        [.. items.Where(i => i.IsRuneword && !(i.IsEthereal && KeepPolicy.IsBroken(i)))
            .Select(i => _data.RunewordCatalog.MadeIn(i) is { } made ? new MadeRuneword(made, slotOf(i), takesBoth(i)) : null)
            .OfType<MadeRuneword>().Where(m => m.Slot != GearSlot.None)];

    // Whether the character wants the runeword in the base: not when the character has it for that slot already, but when the one the character has takes both
    // hands and this one would leave a hand for a shield: another goal, told as such.
    private (bool Wanted, bool FreesHand) WantedByCharacter(RunewordInfo runeword, Item socketed, Worn worn)
    {
        var made = worn.Character.Where(m => m.Runeword == runeword && m.Slot == _gear.SlotOf(socketed)).ToList();
        if (made.Count == 0)
            return (true, false);
        var frees = !_gear.TakesBoth(worn.Player, socketed) && made.TrueForAll(m => m.TwoHanded);
        return (frees, frees);
    }

    // Whether the levels and points the outfits count on (OutfitPlanner.LevelsAhead) let the character wear it.
    private bool WornSoon(MainPlayer player, Item item) =>
        _gear.IsForClass(item, player.Class) && _gear.RequiredLevel(item, player.Class) is { } level && level <= player.Level + OutfitPlanner.LevelsAhead
        && Math.Max(0, GearEvaluator.RequiredStrength(item) - (player.GetStat(StatId.Strength) ?? 0))
            + Math.Max(0, GearEvaluator.RequiredDexterity(item) - (player.GetStat(StatId.Dexterity) ?? 0)) <= GearEvaluator.PointsToCome(player, OutfitPlanner.LevelsAhead);

    // Whether the runeword already lies made for the same place, to be worn in a few levels: no runs for a second one until then.
    // (Spirit made in a Long Sword, 7 points of Dexterity short, and off to the Countess four minutes later for an Amn and a second
    // Spirit in a Broad Sword; run4024 20:19:30 and 20:25:09, 24 December 2026.)
    private bool WaitsReady(RunewordPlan plan, Worn worn) =>
        worn.Soon.Any(m => m.Runeword == plan.Runeword && m.Slot == _gear.SlotOf(plan.Base) && (!m.TwoHanded || _gear.TakesBoth(worn.Player, plan.Base)));

    private void LogNotWorthTheRuns(CountessRunewordPlan target)
    {
        if (_notWorthTheRuns.Add($"{target.Plan.Runeword.Key} {target.Plan.ForMercenary}"))
            Log(_logger, $"No Countess runs for {target.Plan}: about {target.Runs:F0} runs for it, {target.GainPerHour:F0} an hour, less than the {WorthAnHour:F0} worth going for.");
    }
}
