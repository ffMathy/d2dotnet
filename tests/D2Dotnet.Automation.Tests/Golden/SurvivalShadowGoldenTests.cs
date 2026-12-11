using System.Diagnostics;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Game;
using Xunit.Abstractions;

namespace D2Dotnet.Automation.Tests.Golden;

/// <summary>
/// Stage 24 of docs/architecture.md: the survival decision in shadow. Over every recorded moment, with her life and mana
/// set to levels round each threshold and her life steady, falling fast (seen at 90% a moment before) or under a poison
/// and a dangerous curse, the old DrinkIfNeeded tree runs (it acts: its keys and clicks are kept by the test bot) and
/// <see cref="DefaultSurvivalPolicy"/> decides beside it on the same reads: they must agree at every check, and the
/// policy's decisions are pinned in <c>Golden/Survival.txt</c>. (A wait for mana, 25 s of standing in the old tree, is
/// not run: its decision is pinned and the unit tests check it; a drink from the inventory, which opens it, is run with
/// the inventory shown open.)
/// </summary>
public sealed class SurvivalShadowGoldenTests(ITestOutputHelper output)
{
    private static readonly int[] Lives = [100, 55, 33, 18];
    private static readonly int[] Manas = [100, 3];

    private enum Mode { Steady, Falling, Afflicted }

    [GoldenFact]
    public void The_policy_agrees_with_the_old_tree_over_every_moment()
    {
        var lines = new List<string>();
        var disagreements = new List<string>();
        var (run, waits, cutShort) = (0, 0, 0);
        var clock = Stopwatch.StartNew();
        foreach (var moment in GoldenMoments.All)
        {
            if ((moment.Player.GetStat(StatId.Life) ?? 0) == 0)
                continue;
            foreach (var mode in Enum.GetValues<Mode>())
            foreach (var life in Lives)
            foreach (var mana in Manas)
            {
                if (mode == Mode.Falling && life > 70)
                    continue;
                var test = TestBot.At(moment);
                var bot = test.Bot;
                if (mode == Mode.Falling)
                {
                    // Seen at 90% a moment before (what that check did is the old tree's and the policy's alike).
                    test.Source.Player = With(moment.Player, 90, mana, mode);
                    Run(bot, test.Source.Player);
                }

                var player = With(moment.Player, life, mana, mode);
                test.Source.Player = player;
                var predicted = bot.SurvivalPolicy.Evaluate(bot.SurvivalContextOf(player));
                var name = $"{moment} life {player.LifePercent}% mana {player.ManaPercent}% {mode}";
                lines.Add($"{name}: {predicted}");
                if (predicted.Action is SurvivalAction.WaitForMana)
                {
                    waits++;
                    continue;
                }

                if (predicted is { BeltPotion: null, Action: SurvivalAction.DrinkHealing or SurvivalAction.DrinkMana or SurvivalAction.DrinkRejuvenation or SurvivalAction.DrinkAntidote or SurvivalAction.DrinkThawing })
                    test.Source.Menus = moment.Snapshot.Menus with { Inventory = true };
                var before = bot.ShadowSurvivalDisagreements;
                var shadowSet = Run(bot, player);
                run++;
                if (!shadowSet)
                {
                    cutShort++;
                    continue;
                }

                var (old, now) = bot.LastShadowSurvival;
                if (bot.ShadowSurvivalDisagreements != before || old is null || now is null || Bot.ShadowKey(old) != Bot.ShadowKey(now))
                    disagreements.Add($"{name}: old={old}, new={now}");
            }
        }

        output.WriteLine($"{lines.Count} checks, {run} run through the old tree ({cutShort} cut short before it: a repair), {waits} waits for mana not run; {clock.Elapsed.TotalSeconds:F0} s.");
        Assert.True(disagreements.Count == 0, $"{disagreements.Count} disagreements:\n{string.Join('\n', disagreements.Take(20))}");
        GoldenFile.Verify("Survival", lines);
    }

    // Runs the old tree with the policy beside it; false when it did not get to the tree (a repair trip thrown first).
    private static bool Run(Bot bot, MainPlayer player)
    {
        var before = bot.ShadowSurvivalChecks;
        try
        {
            bot.DrinkIfNeeded(player);
        }
        catch (LowLife)
        {
        }
        catch (NeedTown)
        {
        }

        return bot.ShadowSurvivalChecks > before;
    }

    // The player with her life and mana at these percents (of her max), and poisoned and cursed when afflicted.
    private static MainPlayer With(MainPlayer player, int life, int mana, Mode mode)
    {
        var maxLife = player.GetStat(StatId.MaxLife) ?? 100;
        var maxMana = player.GetStat(StatId.MaxMana) ?? 100;
        StatList Set(StatList stats) => new(stats.Select(s =>
            s.Layer != 0 ? s
            : s.Id == StatId.Life ? s with { Value = (maxLife * life + 99) / 100 }
            : s.Id == StatId.Mana ? s with { Value = (maxMana * mana + 99) / 100 }
            : s));
        return player with
        {
            Stats = Set(player.Stats),
            BaseStats = Set(player.BaseStats),
            States = mode == Mode.Afflicted ? [.. player.States.Union([StateId.Poison, StateId.AmplifyDamage]).Order()] : player.States,
        };
    }
}
