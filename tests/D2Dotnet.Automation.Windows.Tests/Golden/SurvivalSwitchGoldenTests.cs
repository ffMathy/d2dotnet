using System.Diagnostics;
using System.Text.RegularExpressions;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using Xunit.Abstractions;

namespace D2Dotnet.Automation.Tests.Golden;

/// <summary>
/// Stage 25 of the architecture's migration: the survival switch. Over every recorded moment, with their life and mana set to
/// levels round each threshold and their life steady, falling fast (seen at 90% a moment before) or under a poison and a
/// dangerous curse, the policy's decisions are the ones pinned in <c>Golden/Survival.txt</c> (pinned anew on 2026-12-14 for the
/// potion controllers; the points lost and needed a second are left out of it, as they go with the milliseconds from one check
/// to the next), and the bot's DrinkIfNeeded acts on exactly that decision: the potion's belt key or, for an antidote or a
/// thawing potion, a right click in the inventory, <see cref="LowLifeException"/> or <see cref="NeedTownException"/> with the
/// decision's reason, nothing for a plain go-on (stage 69, step 5: run through the library's FieldUpkeep). (A wait for mana, 25 s of standing, is not run: its decision is pinned
/// and the unit tests check it; a drink from the inventory, which opens it, is run with the inventory shown open.)
/// </summary>
public sealed class SurvivalSwitchGoldenTests(ITestOutputHelper output)
{
    private static readonly int[] Lives = [100, 55, 33, 18];
    private static readonly int[] Manas = [100, 3];

    private enum Mode { Steady, Falling, Afflicted }

    // The life is seen to fall by the real clock (the rate's filter is 1.2 s): a moment that took longer than this between its two readings is another one, and
    // is run anew, so often in all.
    // (Beside a build and two test runs one of 1,496 lost its "losing 250 a second" on the way and drank instead of hopping away; alone all agreed, 29 December 2026.)
    private static readonly TimeSpan OneMoment = TimeSpan.FromSeconds(1);
    private const int MostAnew = 100;

    [GoldenFact]
    public async Task The_check_acts_on_the_pinned_decisions_over_every_moment()
    {
        var lines = new List<string>();
        var wrong = new List<string>();
        var (run, waits, cutShort, anew) = (0, 0, 0, 0);
        var clock = Stopwatch.StartNew();
        foreach (var moment in GoldenMoments.All)
        {
            if ((moment.Player.GetStat(StatId.Life) ?? 0) == 0)
                continue;
            foreach (var mode in Enum.GetValues<Mode>())
            foreach (var life in Lives)
            for (var left = new Stack<int>(Manas.AsEnumerable().Reverse()); left.TryPop(out var mana);)
            {
                if (mode == Mode.Falling && life > 70)
                    continue;
                var test = GoldenServices.At(moment);
                var bot = test;
                test.Get<SurvivalCheck>().ChecksAtBeats = false; // (the step's own check, not the heartbeat's before it)
                if (mode == Mode.Falling)
                {
                    // Seen at 90% a moment before (what that check did is not looked at).
                    test.Source.Player = With(moment.Player, 90, mana, mode);
                    await RunAsync(bot, test.Source.Player);
                }

                var since = Stopwatch.StartNew();
                bool TookTooLong() => mode == Mode.Falling && since.Elapsed > OneMoment && anew < MostAnew;

                var player = With(moment.Player, life, mana, mode);
                test.Source.Player = player;
                var context = bot.Get<SurvivalCheck>().ContextOf(player);
                var predicted = bot.Get<ISurvivalPolicy>().Evaluate(context);
                var name = $"{moment} life {player.LifePercent}% mana {player.ManaPercent}% {mode}";
                if (TookTooLong())
                {
                    anew++;
                    left.Push(mana);
                    continue;
                }

                lines.Add($"{name}: {WithoutRates(predicted.ToString())}");
                if (predicted.Action is SurvivalAction.WaitForMana)
                {
                    waits++;
                    continue;
                }

                if (predicted is { BeltPotion: null } && IsDrink(predicted.Action))
                    test.Source.Menus = moment.Snapshot.Menus with { Inventory = true };
                var checks = bot.Get<SurvivalCheck>().Checks;
                var sent = test.Input.Sent.Count;
                var thrown = await RunAsync(bot, player);
                if (bot.Get<SurvivalCheck>().Checks == checks)
                {
                    cutShort++;
                    continue;
                }

                run++;
                var acted = bot.Get<SurvivalCheck>().LastDecision;
                // (A hop away that could not go, as in a replay where no blink moves them, is decided again without it, and acted
                // on so, or leaves the game when the hop is all there is: SurvivalCheck.ActAsync, since 58443868.)
                if (predicted.Action == SurvivalAction.HopAway && acted is { } instead
                    && (instead.Reason?.EndsWith("(the hop did not go)", StringComparison.Ordinal) == true
                        || instead is { Action: SurvivalAction.LeaveGame } && instead.Reason?.EndsWith("The hop did not go.", StringComparison.Ordinal) == true))
                    predicted = instead;
                if (acted is null || Key(acted) != Key(predicted))
                {
                    // (Only then: many a check waits a second for a panel after it has decided.)
                    if (TookTooLong())
                    {
                        (anew, run) = (anew + 1, run - 1);
                        left.Push(mana);
                        lines.RemoveAt(lines.Count - 1);
                        continue;
                    }

                    wrong.Add($"{name}: decided {predicted}, acted on {acted?.ToString() ?? "nothing"}");
                    continue;
                }

                var expected = predicted.Action switch
                {
                    SurvivalAction.LeaveGame => typeof(LowLifeException),
                    SurvivalAction.Retreat => typeof(NeedTownException),
                    _ => null,
                };
                if (thrown?.GetType() != expected || (expected is not null && WithoutRates(thrown!.Message) != WithoutRates(predicted.Reason!)))
                    wrong.Add($"{name}: {predicted}, thrown {thrown?.GetType().Name ?? "nothing"} \"{thrown?.Message}\"");
                if (IsDrink(predicted.Action) && !Drunk(test, context, predicted, sent))
                    wrong.Add($"{name}: {predicted}, sent [{string.Join(", ", test.Input.Sent.Skip(sent))}]");
            }
        }

        output.WriteLine($"{lines.Count} checks, {run} run through the check ({cutShort} cut short before it: a repair), {waits} waits for mana not run, {anew} run anew as they took too long; {clock.Elapsed.TotalSeconds:F0} s.");
        Assert.True(wrong.Count == 0, $"{wrong.Count} wrong:\n{string.Join('\n', wrong.Take(20))}");
        GoldenFile.Verify("Survival", lines);
    }

    // What is compared of a decision: what it does, why, the potion asked for, whether it is a way out or a flight, and
    // the belt column of the potion it drinks (the inventory: none).
    private static string Key(SurvivalDecision decision) =>
        $"{decision.Action}|{WithoutRates(decision.Reason ?? "")}|{decision.Need}|{decision.Emergency}|{decision.FleeToTown}|{decision.BeltPotion?.Position.X}";

    private static string WithoutRates(string text) => Regex.Replace(text, @"(losing|needs) \d+", "$1 N");

    private static bool IsDrink(SurvivalAction action) =>
        action is SurvivalAction.DrinkHealing or SurvivalAction.DrinkMana or SurvivalAction.DrinkRejuvenation or SurvivalAction.DrinkAntidote or SurvivalAction.DrinkThawing;

    // Whether the drink went as decided: the belt potion's key, an antidote or thawing potion from its belt column else
    // the inventory (a right click).
    private static bool Drunk(GoldenServices test, SurvivalContext context, SurvivalDecision decision, int sentBefore)
    {
        var sent = test.Input.Sent.Skip(sentBefore).ToList();
        var special = decision.Action is SurvivalAction.DrinkAntidote or SurvivalAction.DrinkThawing;
        var kind = decision.Action switch
        {
            SurvivalAction.DrinkRejuvenation => PotionType.Rejuvenation,
            SurvivalAction.DrinkAntidote => PotionType.Antidote,
            SurvivalAction.DrinkThawing => PotionType.Thawing,
            SurvivalAction.DrinkMana => PotionType.Mana,
            _ => PotionType.Healing,
        };
        var fromBelt = special ? context.Belt.FindPotion(kind) : decision.BeltPotion;
        if (fromBelt is null)
            return sent.Any(i => i.Input == nameof(RecordingGameInput.RightClick));
        var key = test.Get<KeyBindingsCache>().Keys.UseBelt[fromBelt.Position.X].VirtualKey();
        return sent.Any(i => i.Input == nameof(RecordingGameInput.PressKey) && i.Key == key);
    }

    // Runs the check; the interrupt it threw, or null.
    private static async Task<Exception?> RunAsync(GoldenServices bot, MainPlayer player)
    {
        try
        {
            // (Stage 69, step 5: the library's FieldUpkeep, which the bot's DrinkIfNeededAsync forwards to.)
            await bot.Get<FieldUpkeep>().DrinkIfNeededAsync(player);
            return null;
        }
        catch (LowLifeException e)
        {
            return e;
        }
        catch (NeedTownException e)
        {
            return e;
        }
    }

    // The player with their life and mana at these percents (of their max), and poisoned and cursed when afflicted.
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
