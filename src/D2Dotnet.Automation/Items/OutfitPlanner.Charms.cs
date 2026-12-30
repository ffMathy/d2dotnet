using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Items;

// The charms whose Strength and Dexterity let the character wear what they could not without them.
public sealed partial class OutfitPlanner
{
    private (Question Of, IReadOnlyList<Item> Charms)? _holding;

    /// <summary>
    /// The charms of <paramref name="items"/>, carried or stashed, whose Strength or Dexterity a clearly better outfit stands on: carried while it is worn, and before it can be. As few as do it, those carried
    /// already first; empty when no piece needs them.
    /// </summary>
    /// <param name="player">Them.</param>
    /// <param name="items">What the character owns.</param>
    // (A Spirit in a Battle Sword, +2 to all skills, lay in the stash four Dexterity short, "in a few levels", with a Grand Charm of 3 and a Small Charm of 1 beside it, while Kessra lost to the Ancients
    // of Hell with a wand of nothing in hand and level 82 was 97 million experience off; run4526 to run4536, 30 December 2026.)
    public IReadOnlyList<Item> CharmsHoldingUp(MainPlayer player, IReadOnlyList<Item> items)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(items);
        var asked = new Question(player, items, _gear.Needs(player), 0);
        lock (_lock)
        {
            if (_holding is { } before && before.Of.Same(asked))
                return before.Charms;
        }

        IReadOnlyList<Item> held = [.. items.Where(i => i.Location is ItemLocation.Inventory or ItemLocation.Stash or ItemLocation.SharedStash && i.IsIdentified && CharmRules.IsCharm(_data, i)
            && Gives(i) > 0 && _gear.RequiredLevel(i, player.Class) <= player.Level)];
        if (held.Count > 0)
        {
            double Worth(IReadOnlyList<Item> with) => Solve(CharacterWearer(player, items, 0, 0, with)).Worth;
            var whole = Worth(held);
            if (whole - Worth([]) < WorthWaiting)
                held = [];
            foreach (var charm in held.OrderBy(c => c.Location == ItemLocation.Inventory).ThenByDescending(c => ItemGrid.SizeOf(c).Height).ThenBy(Gives).ToList())
            {
                IReadOnlyList<Item> without = [.. held.Where(c => c.Id != charm.Id)];
                if (whole - Worth(without) < WorthWaiting)
                    held = without;
            }
        }

        lock (_lock)
            _holding = (asked, held);
        return held;

        static int Gives(Item charm) => (charm.GetStat(StatId.Strength) ?? 0) + (charm.GetStat(StatId.Dexterity) ?? 0);
    }
}
