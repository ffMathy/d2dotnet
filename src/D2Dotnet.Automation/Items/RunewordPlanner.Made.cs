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

    private void LogNotWorthTheRuns(CountessRunewordPlan target)
    {
        if (_notWorthTheRuns.Add($"{target.Plan.Runeword.Key} {target.Plan.ForMercenary}"))
            Log(_logger, $"No Countess runs for {target.Plan}: about {target.Runs:F0} runs for it, {target.GainPerHour:F0} an hour, less than the {WorthAnHour:F0} worth going for.");
    }
}
