using D2Dotnet.Automation.Items;
using D2Dotnet.Game;
using System.Diagnostics;
using Xunit.Abstractions;

namespace D2Dotnet.Automation.Tests.Golden;

/// <summary>
/// How long the wish list and the outfits keep their standing, on a full stash of their own finds. (Run 2707, 17:51:05, 164 items:
/// 5.5 s in Kurast Docks, five of them the resistances' worth: their inventory read anew at each of some thousand packs weighed.)
/// </summary>
[Collection(nameof(WishTimeTests))]
[CollectionDefinition(nameof(WishTimeTests), DisableParallelization = true)]
public sealed class WishTimeTests(ITestOutputHelper output)
{
    // All the character was seen with in any moment, and the number the run had.
    private const int Owned = 164;

    private static (GoldenServices Bot, Inventory Full) FullStash(CharacterClass? characterClass = null)
    {
        var moment = GoldenMoments.All.Where(m => m.Snapshot.Map is not null).MaxBy(m => m.Snapshot.Inventory?.Items.Count ?? 0)!;
        var inventory = moment.Snapshot.Inventory!;
        var all = inventory.Items.ToList();
        var more = GoldenMoments.All.SelectMany(m => m.Snapshot.Inventory?.Items ?? []).Where(i => i.Location is not (ItemLocation.Equipped or ItemLocation.Mercenary or ItemLocation.Belt))
            .DistinctBy(i => (i.Class, i.Quality, i.Stats.Count, i.Stats.Sum(s => (long)s.Value * (int)s.Id)));
        foreach (var item in more.Concat(more).Take(Owned - Math.Min(Owned, all.Count)))
            all.Add(item with { Id = new UnitId(0x10000u + (uint)all.Count), Location = ItemLocation.Stash, IsIdentified = true });
        var bot = GoldenServices.At(moment);
        var full = inventory with { Items = all };
        bot.Source.Inventory = full;
        if (characterClass is { } other)
            bot.Source.Player = moment.Player with { Class = other, Skills = new Dictionary<SkillId, SkillPoints>() };
        return (bot, full);
    }

    [GoldenTheory]
    [InlineData(null)]
    [InlineData(CharacterClass.Barbarian)]
    public void The_wishes_over_a_full_stash_do_not_hold_them_up(CharacterClass? characterClass)
    {
        // (The quickest of some: the first reads the tables, and the machine has other work too, the suites beside this one and
        // the game: some 30 ms on its own.)
        var quickest = Enumerable.Range(0, 5).Select(_ => Once(characterClass)).Min();
        Assert.True(quickest < 200, $"{quickest:F0} ms");
    }

    private double Once(CharacterClass? characterClass)
    {
        var (bot, full) = FullStash(characterClass);
        bot.Get<D2Dotnet.Automation.Survival.SurvivalCheck>().ChecksAtBeats = false; // (it reads the belt: not what is counted here)
        var wishes = bot.Get<IWishList>();
        (double Ms, int Reads) Timed(Action act)
        {
            var before = bot.Source.Reads.GetValueOrDefault("Inventory");
            var watch = Stopwatch.StartNew();
            act();
            return (Math.Round(watch.Elapsed.TotalMilliseconds, 1), bot.Source.Reads.GetValueOrDefault("Inventory") - before);
        }

        // (Beside their play in the bot, where it is asked in a test.)
        var needs = Timed(() => bot.Get<GearEvaluator>().Gain(full.Items.First(i => i.Location == ItemLocation.Equipped), bot.Player(), []));
        // (So are the crafts: what is in front of it is the asking.)
        bot.Beside.Held = true;
        var best = Timed(() => bot.Get<IOutfits>().Best());
        var runewords = Timed(() => bot.Get<RunewordPlanner>().Wanted());
        var first = Timed(wishes.Refresh);
        var again = Timed(wishes.Refresh);
        var kept = full.Items.Select(i => wishes.For(i)?.Kind).ToList();
        var moved = full.Items.First(i => i.Location == ItemLocation.Stash && bot.Get<GearEvaluator>().SlotOf(i) != GearSlot.None && !RunewordPlanner.IsPlain(i));
        Inventory after = full with { Items = [.. full.Items.Reverse().Select(i => i.Id == moved.Id ? i with { Location = ItemLocation.Inventory } : i with { })] };
        bot.Source.Inventory = after;
        Thread.Sleep(250); // (past the fifth of a second one read is good for)
        var carried = Timed(() => Assert.Equal(kept, full.Items.Select(i => wishes.For(after.Items.First(a => a.Id == i.Id))?.Kind)));
        output.WriteLine($"{characterClass?.ToString() ?? "as recorded"}, {full.Items.Count} items, in ms (reads of the inventory): the resistances' worth {needs}, the best outfit {best}, the runewords {runewords}, the wishes {first}, again {again}, one carried out of the stash {carried}.");
        Assert.True(carried.Reads <= 2, $"{carried.Reads} reads: all judged anew for one item carried out of the stash");
        // (Each read of theirs takes some 7 ms of the game's memory, which a test does not show: 851 of them were the five seconds.)
        Assert.True(needs.Reads <= 1 + needs.Ms / 1000, $"{needs.Reads} reads of the inventory for the resistances");
        // (One read is good for a fifth of a second: an asking slowed by the machine's other work reads again for it, as the
        // resistances' above. 52eae18 read 14 to 23 times with the bot and a build beside it, 11 alone.)
        Assert.True(best.Reads + runewords.Reads + first.Reads <= 16 + ((best.Ms + runewords.Ms + first.Ms) / 200), $"{best.Reads} + {runewords.Reads} + {first.Reads} reads of the inventory for the wishes");
        Assert.True(bot.Beside.Waiting <= 1, $"the crafts asked to be weighed {bot.Beside.Waiting} times for the same gear");
        return best.Ms + runewords.Ms + first.Ms;
    }
}
