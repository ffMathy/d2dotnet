using D2Dotnet;
using D2Dotnet.Game;

/// <summary>
/// Surplus low runes upgraded in the Horadric Cube (cubemain.txt: 3 of a rune into the next one, El to Ort, with no gem;
/// from Thul on a gem is wanted as well), <see cref="Reserve"/> of each kept for runewords. The stash filled up with
/// them (19 Nef, 17 Eth, 14 Tal, 11 Ith, 11 Tir, 10 El among 85 items): nothing more could be stashed, the inventory
/// filled with what was carried on, and nothing was picked up any more.
/// </summary>
internal static class RuneUpgrades
{
    /// <summary>Of each rune, kept as it is (runewords take one or two of a kind).</summary>
    public const int Reserve = 2;

    // The most transmutes in a town visit (each a few seconds; the first visit has the most to do).
    private const int MaxTransmutes = 60;

    /// <summary>The runes upgraded with no gem: El to Ort (into Eld to Thul).</summary>
    public static bool IsUpgradable(ItemId rune) => rune is >= ItemId.ElRune and <= ItemId.OrtRune;

    /// <summary>
    /// Upgrades the surplus runes, carried and stashed, the lowest first (what each makes may round out the next kind).
    /// The cube must be carried; three runes go in at a time, taken from the stash when fewer are carried.
    /// </summary>
    public static void Run(Bot bot)
    {
        if (!bot.HasItem(ItemId.HoradricCube))
            return;
        var made = 0;
        // Passes over the kinds until none is upgraded: with a full inventory, a kind whose runes are in the stash
        // waits for the cells the carried ones free.
        for (var progress = true; progress && made < MaxTransmutes;)
        {
            progress = false;
            for (var rune = ItemId.ElRune; rune <= ItemId.OrtRune && made < MaxTransmutes; rune++)
            {
                while (made < MaxTransmutes)
                {
                    var items = bot.Reader.ReadInventory().Items;
                    var carried = items.Count(i => i.Location == ItemLocation.Inventory && i.Class == rune);
                    var stashed = items.Where(i => i.Location == ItemLocation.Stash && i.Class == rune).ToList();
                    if (carried + stashed.Count < Reserve + 3)
                        break;
                    if (carried < 3)
                    {
                        StashPanel.Take(bot, stashed.Take(3 - carried).ToList(), "for the cube");
                        bot.ClosePanels();
                        carried = bot.Reader.ReadInventory().Items.Count(i => i.Location == ItemLocation.Inventory && i.Class == rune);
                        if (carried < 3)
                            break;
                    }

                    Bot.Log($"The Horadric Cube: 3 {rune} into a {rune + 1} ({carried + stashed.Count} owned, {Reserve} kept).");
                    try
                    {
                        HoradricCube.Transmute(bot, [rune, rune, rune], rune + 1, makeRoom: false);
                    }
                    catch (Stuck stuck)
                    {
                        bot.Failure($"Upgrading the {rune}s in the cube failed: {stuck.Message}");
                        return;
                    }

                    made++;
                    progress = true;
                }
            }
        }

        if (made > 0)
        {
            bot.Proof("runes upgraded");
            Bot.Log($"Upgraded runes in the cube {made} times.");
        }
    }
}
