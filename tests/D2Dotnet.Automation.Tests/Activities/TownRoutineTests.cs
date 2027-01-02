using D2Dotnet.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection;
using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Town;
using D2Dotnet.Automation.Diagnostics;

namespace D2Dotnet.Automation.Tests.Activities;

/// <summary>
/// Stage 37 of the architecture's migration: the town visit's pipeline (<see cref="TownRoutine"/>, TownChores.Run and SellingVisit
/// moved): the steps of a profile in order, each within its reason, the follow-ups of one that changed something, the
/// quick visit made full with their corpse in town, nothing out of town (but the selling visit), the close of the visit
/// whatever happened, and the three default profiles in exactly the old order.
/// </summary>
public sealed class TownRoutineTests
{
    private sealed class FakeTown : IVisitedTown
    {
        public bool InTown { get; set; } = true;

        public bool CorpseInTown { get; set; }

        public int Ended { get; private set; }

        public Task EndVisitAsync(CancellationToken cancellationToken = default)
        {
            EndVisit();
            return Task.CompletedTask;
        }

        public void EndVisit() => Ended++;
    }

    private sealed class FakeTask(string name, List<string> log, IActivityReporter reporter) : ITownTask
    {
        public string Name => name;

        public bool Runs { get; set; } = true;

        public TownTaskResult Result { get; set; } = TownTaskResult.Done;

        public Exception? Throws { get; set; }

        public Action? OnRun { get; set; }

        public List<bool> Visit { get; } = [];

        public bool ShouldRun(TownContext context, out string reason)
        {
            reason = Runs ? "wanted" : "not wanted";
            return Runs;
        }

        public Task<TownTaskResult> RunAsync(TownContext context, CancellationToken cancellationToken = default) => Task.FromResult(Run(context));

        public TownTaskResult Run(TownContext context)
        {
            // (The step's own reason: the visit's task, "the town chores", stands above every step: The_visit_is_the_task_the_town_chores.)
            var inVisit = reporter.Reasons.Count > 0 && reporter.Reasons[0] == "the town chores";
            Visit.Add(inVisit);
            var own = reporter.Reasons.Skip(inVisit ? 1 : 0).ToList();
            log.Add(own.Count > 0 ? $"{name} [{own[^1]}]" : name);
            OnRun?.Invoke();
            if (Throws is not null)
                throw Throws;
            return Result;
        }
    }

    private sealed class Harness
    {
        public List<string> Log { get; } = [];

        public ActivityReporter Reporter { get; } = new();

        public FakeTown Town { get; } = new();

        public Dictionary<string, FakeTask> Tasks { get; } = new(StringComparer.Ordinal);

        public Harness(params string[] names)
        {
            foreach (var name in names)
                Tasks[name] = new FakeTask(name, Log, Reporter);
        }

        // Every task of the default profiles, when none are named.
        public static Harness ForDefaults() =>
            new(typeof(TownTaskNames).GetFields().Select(f => (string)f.GetRawConstantValue()!).ToArray());

        public TownRoutine Routine() => new(Tasks.Values, Town, Reporter);
    }

    [Fact]
    public async Task The_visit_is_the_task_the_town_chores()
    {
        var h = new Harness("A", "B");

        await h.Routine().RunAsync(new TownVisitProfile("test", [new("A", "first"), new("B")]));

        Assert.Equal([true], h.Tasks["A"].Visit);
        Assert.Equal([true], h.Tasks["B"].Visit);
        Assert.Empty(h.Reporter.Reasons);
    }

    [Fact]
    public async Task The_steps_run_in_order_each_within_its_reason()
    {
        var h = new Harness("A", "B", "C");
        var profile = new TownVisitProfile("test", [new("A", "first"), new("B"), new("C", "third")]);

        var visit = await h.Routine().RunAsync(profile);

        Assert.Equal(["A [first]", "B", "C [third]"], h.Log);
        Assert.Equal(["A", "B", "C"], visit.Ran.Select(r => r.Task));
        Assert.All(visit.Ran, r => Assert.Equal(TownTaskResult.Done, r.Result));
        Assert.Empty(h.Reporter.Reasons);
        Assert.Equal(1, h.Town.Ended);
    }

    [Fact]
    public async Task The_visit_as_a_chore_stops_between_two_tasks_and_still_ends_the_visit()
    {
        var h = new Harness("A", "B", "C");
        var profile = new TownVisitProfile("test", [new("A", "first"), new("B"), new("C")]);
        var context = new TownContext(profile, new TownVisitState());

        var ran = await new D2Dotnet.Automation.Steps.Routines.StepScope().RunAsync(ct => h.Routine().VisitAsync(context, ct), () => h.Log.Count >= 2 ? "a higher wish" : null);

        Assert.True(ran.BrokenOff);
        Assert.Equal(["A [first]", "B"], h.Log);
        Assert.Empty(h.Reporter.Reasons);
        Assert.Equal(1, h.Town.Ended);
    }

    [Fact]
    public async Task The_panel_says_what_the_character_does_at_each_step_and_then_what_the_character_did_before()
    {
        var h = Harness.ForDefaults();
        h.Reporter.Step = "back in town";
        var steps = new List<string>();
        foreach (var task in h.Tasks.Values)
            task.OnRun = () => steps.Add(h.Reporter.Step);

        await h.Routine().RunAsync(TownVisitProfile.Selling);

        Assert.Equal(["having their finds identified", "putting on better gear", "seeing to their mercenary", "giving their mercenary better gear", "putting rare finds in the stash", "selling what the character has no use for", "buying the potions the character is short of", "having their mercenary brought back to life", "ending the talk", "making rejuvenation potions in the Horadric Cube", "putting their keys together",
            "packing their bag", "putting their gold in the stash"], steps);
        Assert.Equal("back in town", h.Reporter.Step);
    }

    [Fact]
    public void Every_step_of_the_visits_that_is_seen_has_its_words()
    {
        string[] unseen = [TownTaskNames.LogCarried, TownTaskNames.LogMakeableRunewords, TownTaskNames.RememberGear, TownTaskNames.AnnounceQuickVisit];
        foreach (var step in new[] { TownVisitProfile.Full, TownVisitProfile.Quick, TownVisitProfile.Selling }.SelectMany(p => p.Steps))
            Assert.Equal(unseen.Contains(step.Task), step.Doing is null);
    }

    [Fact]
    public async Task A_task_that_should_not_run_is_skipped_with_its_reason()
    {
        var h = new Harness("A", "B");
        h.Tasks["A"].Runs = false;

        var visit = await h.Routine().RunAsync(new TownVisitProfile("test", [new("A"), new("B")]));

        Assert.Equal(["B"], h.Log);
        Assert.Equal(new TownStepRun("A", TownTaskResult.Skipped, "not wanted", 0), visit.Ran[0]);
        Assert.Equal(new TownStepRun("B", TownTaskResult.Done, "wanted", 0), visit.Ran[1]);
    }

    [Fact]
    public async Task A_step_that_changed_something_runs_its_follow_ups_within_its_reason()
    {
        var h = new Harness("Buy", "Wear", "Gear", "Last");
        h.Tasks["Buy"].Result = TownTaskResult.Changed;
        var profile = new TownVisitProfile("test",
            [new("Buy", "gold to spare") { IfChanged = [new("Wear"), new("Gear")] }, new("Last")]);

        var visit = await h.Routine().RunAsync(profile);

        Assert.Equal(["Buy [gold to spare]", "Wear [gold to spare]", "Gear [gold to spare]", "Last"], h.Log);
        Assert.Equal([0, 1, 1, 0], visit.Ran.Select(r => r.Depth));
    }

    [Fact]
    public async Task A_step_that_changed_nothing_runs_no_follow_ups()
    {
        var h = new Harness("Buy", "Wear");
        await h.Routine().RunAsync(new TownVisitProfile("test", [new("Buy") { IfChanged = [new("Wear")] }]));
        Assert.Equal(["Buy"], h.Log);
    }

    [Fact]
    public async Task Out_of_town_a_town_only_visit_does_nothing()
    {
        var h = new Harness("A");
        h.Town.InTown = false;

        var visit = await h.Routine().RunAsync(new TownVisitProfile("test", [new("A")]));

        Assert.Empty(h.Log);
        Assert.Empty(visit.Ran);
        Assert.Equal(0, h.Town.Ended);
    }

    [Fact]
    public async Task The_selling_visit_is_made_wherever_the_character_is()
    {
        var h = Harness.ForDefaults();
        h.Town.InTown = false;

        await h.Routine().RunAsync(TownVisitProfile.Selling);

        Assert.Equal(["Identify", "WearUpgrades [carried items that beat what the character wears]", "HireMercenary [a mercenary wanted at their side: hired again if they are gone]", "GearMercenary [items that beat what the mercenary wears]", "StoreTreasures [unique and set items of no use now: kept in the stash]", "Sell", "TopUpPotions", "HireWithSaleGold [a mercenary wanted at their side: brought back with the sale's gold]", "CloseDialog", "CubeRejuvenations", "MergeKeys", "PackInventory", "StashGold"], h.Log);
        Assert.Equal(1, h.Town.Ended);
    }

    [Fact]
    public async Task The_quick_visit_with_their_corpse_in_town_is_the_full_one()
    {
        var h = Harness.ForDefaults();
        h.Town.CorpseInTown = true;

        var visit = await h.Routine().RunAsync(TownVisitProfile.Quick);

        Assert.Same(TownVisitProfile.Full, visit.Profile);
        Assert.Equal(TownTaskNames.PickUpCorpse, h.Log[0]);
    }

    [Fact]
    public async Task The_visit_ends_even_when_a_step_throws()
    {
        var h = new Harness("A", "B");
        h.Tasks["A"].Throws = new InvalidOperationException("dead");

        await Assert.ThrowsAsync<InvalidOperationException>(async () => await h.Routine().RunAsync(new TownVisitProfile("test", [new("A", "why"), new("B")])));

        Assert.Equal(1, h.Town.Ended);
        Assert.Empty(h.Reporter.Reasons);
        Assert.Equal(["A [why]"], h.Log);
    }

    [Fact]
    public async Task A_step_naming_no_task_fails_before_anything_runs()
    {
        var h = new Harness("A");
        var e = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await h.Routine().RunAsync(new TownVisitProfile("test", [new("A") { IfChanged = [new("Missing")] }])));
        Assert.Contains("Missing", e.Message, StringComparison.Ordinal);
        Assert.Empty(h.Log);
        Assert.Equal(0, h.Town.Ended);
    }

    [Fact]
    public async Task A_later_task_of_the_same_name_replaces_the_earlier()
    {
        var log = new List<string>();
        var reporter = new ActivityReporter();
        var town = new FakeTown();
        var first = new FakeTask("A", log, reporter);
        var second = new FakeTask("A", log, reporter) { Result = TownTaskResult.Changed };
        var visit = await new TownRoutine([first, second], town, reporter).RunAsync(new TownVisitProfile("test", [new("A")]));
        Assert.Equal(TownTaskResult.Changed, visit.Ran.Single().Result);
    }

    [Fact]
    public async Task The_state_is_kept_between_visits()
    {
        var h = new Harness("A");
        var state = new TownVisitState();
        var routine = new TownRoutine(h.Tasks.Values, h.Town, h.Reporter, state);
        state.MercenaryDead = true;
        var visit = await routine.RunAsync(new TownVisitProfile("test", [new("A")]));
        Assert.Same(state, routine.State);
        Assert.Same(state, visit.State);
    }

    // ---- The default profiles: TownChores.Run's order ----

    [Fact]
    public async Task The_full_visit_with_nothing_changing_runs_TownChores_Run_in_order()
    {
        var h = Harness.ForDefaults();
        await h.Routine().RunAsync(TownVisitProfile.Full);
        Assert.Equal(
        [
            "PickUpCorpse", "LogCarried", "RecoverQuestItems [quest items left in the stash or cube, wanted carried]", "LogMakeableRunewords",
            "Identify [unidentified items: to see whether they are worth keeping]", "StoreTreasures [the bag cleared first: room for what the character changes out of]",
            "TakeStashedUpgrades [stashed items that beat what the character wears]",
            "WearOldWeapon", "Repair [worn items lose durability: repairs before gold goes elsewhere]",
            "WearUpgrades [carried items that beat what the character wears]", "WearSetGroup", "GearMercenary [items that beat what the mercenary wears]",
            "CubeUpgrades [runes a runeword lacks, made of the others; surplus low runes: three into the next in the cube]",
            "StoreTreasures [unique and set items of no use now: kept in the stash]", "FreeBeltForHealing [belt rows wanted for healing potions]",
            "Repair [worn items lose durability: repairs before gold goes elsewhere]",
            "HireMercenary [a mercenary wanted at their side: hired again if they are gone]", "TakeStashedUpgrades [stashed items for the mercenary just brought back]", "WearUpgrades [carried items that beat what the character wears]", "GearMercenary [items that beat what the mercenary wears]", "RefillBelt [the belt refilled with potions]",
            "MergeKeys [key stacks put together before selling]", "Sell [loot of no use to them: sold for gold, room made]", "PickUpCorpse [the rest of their gear on the corpse, now that the bag has room]",
            "BuyBetterWeapon [their attack swings the weapon: a better one, before the gold goes on potions]", "BuyPotions",
            "HireWithSaleGold [a mercenary wanted at their side: brought back with the sale's gold]",
            "BuyMissingGear [empty gear slots, their mercenary's hands too: filled from the smith's goods]",
            // (Stage 47.)
            "Ammunition [their bow's arrows: a spare quiver carried, a full one in their other hand]",
            "InspectShops [gold to spare: the shops looked over for something better to wear]", "CloseDialog",
            "HuntBases [a runeword whose runes the character has wants a base: every town's shops looked over]",
            "WearOnSwap [a wand whose curse breaks immunities: put on their weapon swap]", "MakeRunewords", "CraftItems",
            "ClearBag [what the character has just replaced, and all but charms and tools: kept in the stash]", "BuyPotions", "BuyKeys", "Gamble [over a million gold: rings, amulets and circlets gambled at the act's gambler]",
            "IdentifyLeftovers", "HireWithSaleGold [a mercenary wanted at their side: brought back with the sale's gold]", "CubeRejuvenations", "RefillBelt", "MergeKeys", "PackInventory", "KeepReserve", "PickUpCorpse [the rest of their gear on the corpse, now that the bag has room]", "RememberGear", "StashGold",
        ], h.Log);
    }

    [Fact]
    public async Task The_full_visit_wears_and_gears_after_what_changed_as_the_old_ifs_did()
    {
        var h = Harness.ForDefaults();
        foreach (var name in new[] { "WearSetGroup", "BuyBetterWeapon", "BuyMissingGear", "InspectShops", "HuntBases", "MakeRunewords", "CraftItems" })
            h.Tasks[name].Result = TownTaskResult.Changed;
        var visit = await h.Routine().RunAsync(TownVisitProfile.Full);
        string Follows(string name)
        {
            var at = visit.Ran.ToList().FindIndex(r => r.Task == name);
            return string.Join(", ", visit.Ran.Skip(at + 1).TakeWhile(r => r.Depth == 1).Select(r => r.Task));
        }

        Assert.Equal("WearUpgrades", Follows("WearSetGroup"));
        Assert.Equal("CloseDialog, WearUpgrades", Follows("BuyBetterWeapon"));
        // (The potions bought for the cube used before the new gear needs their room.)
        Assert.Equal("CloseDialog, CubeRejuvenations, WearUpgrades, GearMercenary", Follows("BuyMissingGear"));
        Assert.Equal("CloseDialog, CubeRejuvenations, WearUpgrades, GearMercenary", Follows("InspectShops"));
        Assert.Equal("CubeRejuvenations, WearUpgrades, GearMercenary", Follows("HuntBases"));
        Assert.Equal("WearUpgrades, GearMercenary", Follows("MakeRunewords"));
        Assert.Equal("WearUpgrades, GearMercenary", Follows("CraftItems"));
        // (Within the step's reason, as the using round the if was.)
        Assert.Contains("WearUpgrades [empty gear slots, their mercenary's hands too: filled from the smith's goods]", h.Log);
    }

    [Fact]
    public async Task The_quick_visit_runs_the_quick_path_in_order()
    {
        var h = Harness.ForDefaults();
        await h.Routine().RunAsync(TownVisitProfile.Quick);
        Assert.Equal(["AnnounceQuickVisit", "RepairBroken", "ReplaceBroken", "WearUpgrades [carried items that beat what the character wears]", "HireMercenary [a mercenary wanted at their side: hired again if they are gone]", "GearMercenary [items that beat what the mercenary wears]", "RefillBelt", "IdentifyWhenShort", "SellWhenShort", "HireWithSaleGold [a mercenary wanted at their side: brought back with the sale's gold]", "TopUpPotions", "Gamble [over a million gold: rings, amulets and circlets gambled at the act's gambler]", "CubeRejuvenations", "RefillBelt"], h.Log);
    }

    // Stage 69 (step 18): the state was the bot's routine's own, and the services read it there.
    [Fact]
    public async Task The_mercenary_s_state_is_the_provider_s_one_shared_by_the_visits_and_the_services()
    {
        await using var services = new ServiceCollection().AddD2Automation().BuildServiceProvider();
        Assert.Same(services.GetRequiredService<TownVisitState>(), services.GetRequiredService<MercenaryState>());
    }
}
