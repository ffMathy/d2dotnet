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

    /// <summary>Whether a runeword better than what the mercenary wears lies ready for them, also while they are dead.</summary>
    public bool RunewordWaitsForMercenary()
    {
        var items = _reader.ReadInventory().Items;
        var (mercenary, wears) = MercenaryOf(_reader.ReadMainPlayer()?.Name, items);
        return mercenary is not null && items.Any(i => i.IsRuneword && !KeepPolicy.IsBroken(i) && LiesReady(i) && _gear.IsMercenaryUpgrade(i, mercenary, wears));
    }

    private List<MadeRuneword> MadeFor(IEnumerable<Item> items, Func<Item, GearSlot> slotOf, Func<Item, bool> takesBoth) =>
        [.. items.Where(i => i.IsRuneword && !(i.IsEthereal && KeepPolicy.IsBroken(i)))
            .Select(i => _data.RunewordCatalog.MadeIn(i) is { } made ? new MadeRuneword(made, slotOf(i), takesBoth(i)) : null)
            .OfType<MadeRuneword>().Where(m => m.Slot != GearSlot.None)];

    // Whether the character wants the runeword in the base: when the character has it for that slot already, only when the one the character has takes both
    // hands and this one would leave a hand for a shield (another goal, told as such), or to make the one worn again in a clearly better base.
    private (bool Wanted, bool FreesHand, bool Again) WantedByCharacter(RunewordInfo runeword, Item socketed, Worn worn)
    {
        // (Nor in a weapon their attack is not cast with, whatever they hold just now: with their last javelin thrown an Amazon's hands were empty, any
        // weapon was more than none, and off they went to the Countess for White in a wand; run4177 14:55:38, 26 December 2026.)
        if (!_gear.CastsTheirAttack(worn.Player, socketed))
            return (false, false, false);
        for (var had = 0; had < worn.Character.Count; had++)
        {
            if (worn.Character[had].Runeword == runeword && worn.Character[had].Slot == _gear.SlotOf(socketed))
                return WantedOnceMore(runeword, socketed, worn);
        }

        return (true, false, false);
    }

    // (Asked for every runeword and base: no closure made for it.)
    private static bool MercenaryHas(RunewordInfo runeword, GearSlot slot, Worn worn)
    {
        for (var had = 0; had < worn.OfMercenary.Count; had++)
        {
            if (worn.OfMercenary[had].Runeword == runeword && worn.OfMercenary[had].Slot == slot)
                return true;
        }

        return false;
    }

    private (bool Wanted, bool FreesHand, bool Again) WantedOnceMore(RunewordInfo runeword, Item socketed, Worn worn)
    {
        var made = worn.Character.Where(m => m.Runeword == runeword && m.Slot == _gear.SlotOf(socketed)).ToList();
        var frees = !_gear.TakesBoth(worn.Player, socketed) && made.TrueForAll(m => m.TwoHanded);
        var again = !frees && made.Count == 1 && worn.Equipped.Any(w => w.IsRuneword && _gear.SlotOf(w) == made[0].Slot && IsStronger(socketed, w) && _data.RunewordCatalog.MadeIn(w) == runeword);
        return (frees || again, frees, again);
    }

    /// <summary>What a runeword worn must add in a better base to be made there again: its runes are spent a second time.</summary>
    internal const double WorthMakingAgain = 30;

    // Whether the mercenary's runeword may be made once more: when they wear the one they have and no second lies ready. (The user, 2 January 2027: "It should
    // recreate or upgrade the runewords when better bases are found and the runes are there." Until then only a weapon's was, and of the character's none: Smoke
    // in a Chain Mail and in a Studded Leather at level 79 in Hell, and every Ornate Armor left on the ground.) (An Insight made in a Voulge of 27 to 63 at level 60 was all their mercenary had to strike and
    // heal with in Hell, 80 of its runes in the stash; the Ancients had them dead in 47 s, run4257 13:55:36, 27 December 2026.)
    private bool MayBeMadeAgain(RunewordInfo runeword, Item socketed, Worn worn) =>
        worn.Mercenary is { } mercenary && _gear.MercenarySlotOf(socketed, mercenary.Class) is var slot
        && worn.Wears.Any(w => w.IsRuneword && IsStronger(socketed, w) && _gear.MercenarySlotOf(w, mercenary.Class) == slot && _data.RunewordCatalog.MadeIn(w) == runeword)
        && worn.OfMercenary.Count(m => m.Runeword == runeword && m.Slot == slot) == 1;

    // Whether the base can strike harder or guard better than the one worn: only then is the same runeword weighed in it.
    private static bool IsStronger(Item @base, Item worn) => @base.Info is { } could && worn.Info is { } has
        && (could.Id == has.Id ? @base.IsEthereal && !worn.IsEthereal
            : could.MaxDefense > has.MaxDefense || could.MinDamage + could.MaxDamage > has.MinDamage + has.MaxDamage
              || could.TwoHandedMinDamage + could.TwoHandedMaxDamage > has.TwoHandedMinDamage + has.TwoHandedMaxDamage);

    // Whether whom it is planned for has the runeword already: made again of runes at hand, never farmed for.
    private bool HasMade(RunewordPlan plan, Worn worn) => !plan.ForMercenary
        ? !plan.FreesHand && worn.Character.Any(m => m.Runeword == plan.Runeword && m.Slot == _gear.SlotOf(plan.Base))
        : worn.Mercenary is { } mercenary && worn.OfMercenary.Any(m => m.Runeword == plan.Runeword && m.Slot == _gear.MercenarySlotOf(plan.Base, mercenary.Class));

    // Whether the levels and points the outfits count on (OutfitPlanner.LevelsAhead) let the character wear it.
    private bool WornSoon(MainPlayer player, Item item) =>
        _gear.IsForClass(item, player.Class) && _gear.RequiredLevel(item, player.Class) is { } level && level <= player.Level + OutfitPlanner.LevelsAhead
        && Math.Max(0, GearEvaluator.RequiredStrength(item) - (player.GetStat(StatId.Strength) ?? 0))
            + Math.Max(0, GearEvaluator.RequiredDexterity(item) - (player.GetStat(StatId.Dexterity) ?? 0)) <= GearEvaluator.PointsToCome(player, OutfitPlanner.LevelsAhead);

    // Whether a runeword already lies made for the same place, to be worn in a few levels: the same one, or one that itself is clearly
    // better than what is worn. No runs for another until it is worn and the next is weighed against it.
    // (Spirit made in a Long Sword, 7 points of Dexterity short, and off to the Countess six minutes later for an Amn and a second
    // Spirit in a Broad Sword; run4024 20:19:30 and 20:25:09. With that one ruled out, for Honor in a War Scepter: run4025 20:33:35,
    // 24 December 2026.)
    private bool WaitsReady(RunewordPlan plan, Worn worn, double minGain) =>
        worn.Soon.Any(i => _gear.SlotOf(i) == _gear.SlotOf(plan.Base) && (!_gear.TakesBoth(worn.Player, i) || _gear.TakesBoth(worn.Player, plan.Base))
            && (_data.RunewordCatalog.MadeIn(i) == plan.Runeword || _gear.Gain(i, worn.Player, worn.Equipped) >= minGain));

    private void LogNotWorthTheRuns(CountessRunewordPlan target)
    {
        if (_notWorthTheRuns.Add($"{target.Plan.Runeword.Key} {target.Plan.ForMercenary}"))
            Log(_logger, $"No Countess runs for {target.Plan}: about {target.Runs:F0} runs for it, {target.GainPerHour:F0} an hour, less than the {WorthAnHour:F0} worth going for.");
    }
}
