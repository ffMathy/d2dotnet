using D2Dotnet.Automation;
using D2Dotnet.Automation.Build;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Farming;
using D2Dotnet.Automation.Interaction;
using D2Dotnet.Automation.Town;
using D2Dotnet.Automation.World;
using System.Collections.Frozen;
using System.Globalization;
using D2Dotnet;
using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Goals;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Movement;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using Microsoft.Extensions.DependencyInjection;

namespace D2Dotnet.Automation.Tests.Golden;

/// <summary>
/// Golden tests of the SampleBot's decisions as they are before they move into the library (stage 3 of
/// docs/architecture.md): each decision asked over the recorded moments (<see cref="GoldenMoments"/>), and over
/// variations of them where the moments alone ask too little (other levels, quest states, towns), its answers pinned in
/// <c>Golden/&lt;name&gt;.txt</c>. A move must leave every answer as it was; a decision changed on purpose writes its
/// file anew (<see cref="GoldenFile.Updating"/>), the change seen in the diff.
/// </summary>
public sealed class DecisionGoldenTests
{
    private static string F(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    private static string Describe(Item item) =>
        $"{item.Quality} {item.Class}{(item.IsEthereal ? " (eth)" : "")}{(item.IsRuneword ? " (runeword)" : "")}"
        + $"{(item.GetStat(StatId.NumSockets) is { } sockets ? $" [{sockets}]" : "")} {item.Location} {item.Position.X},{item.Position.Y}";

    private static List<Item> Equipped(Inventory inventory) => inventory.Items.Where(i => i.Location == ItemLocation.Equipped).ToList();

    // A stat list with one stat set (or added).
    private static StatList With(StatList stats, StatId id, int value) =>
        new(stats.Where(s => s.Id != id || s.Layer != 0).Append(new Stat(id, value)));

    private static IEnumerable<Moment> Field => GoldenMoments.All.Where(m => !m.Player.Area.IsTown());

    // ---- ClassCombat ----

    /// <summary>
    /// <c>ClassCombat.Choose</c> (the skill at each monster near her, and with no target), <c>StopsAtFirstHit</c>,
    /// <c>ResistanceAgainst</c>, <c>CanHurt</c> and <c>Melees</c> at each fight, as recorded and with her mana gone. (Stage
    /// 36: ClassCombat is the library's SkillTableAttack with its SorceressMeteorTactics, the bot's Combat, a new one for
    /// each replayed bot as before; the answers stay as pinned.)
    /// </summary>
    [GoldenFact]
    public void ClassCombat_decisions()
    {
        var lines = new List<string>();
        foreach (var moment in GoldenMoments.All.Where(m => m.Kind == "fight"))
        {
            foreach (var (variant, player) in new[] { ("as recorded", moment.Player), ("no mana", moment.Player with { Stats = With(moment.Player.Stats, StatId.Mana, 0) }) })
            {
                var test = GoldenServices.At(moment);
                test.Source.Player = player;
                var bot = test;
                var combat = bot.Get<IAttackStrategy>();
                lines.Add($"{moment}, {variant}: right skill {player.RightSkill}, no target {combat.Choose(player, null)?.ToString() ?? "left"}, "
                          + $"stops at the first hit {combat.StopsAtFirstHit(player)}, resistance against {combat.ResistanceAgainst(player)?.ToString() ?? "none"}");
                foreach (var target in bot.Get<MonsterQueries>().Enemies(player.Position, 30).Take(8).ToList())
                {
                    lines.Add($"  {target.Type} {target.Class} {target.Id.Value} at {F(target.Position.DistanceTo(player.Position))}, life {target.LifePercent}%: "
                              + $"{combat.Choose(player, target)?.ToString() ?? "left"}, can hurt {combat.CanHurt(player, target)}, "
                              + $"melees {combat.Melees(player, target)}");
                }
            }
        }

        GoldenFile.Verify("ClassCombat", lines);
    }

    // ---- CharacterBuild ----

    /// <summary>
    /// <c>CharacterBuild.NextStat</c> and <c>NextSkill</c> of the Sorceress's build: at each recorded moment, then the
    /// points of a character with none spent, spent one after the other as the build asks, at levels from 1 to 75.
    /// </summary>
    [GoldenFact]
    public void CharacterBuild_decisions()
    {
        var build = CharacterBuild.ByClass[CharacterClass.Sorceress];
        var lines = new List<string>();
        foreach (var moment in GoldenMoments.All.DistinctBy(m => (m.Player.Level, m.Snapshot.Map!.Value.Difficulty,
                     string.Join(",", new[] { StatId.Strength, StatId.Dexterity, StatId.Vitality, StatId.Energy }.Select(s => m.Player.BaseStats.GetValue(s))),
                     string.Join(",", m.Player.Skills.OrderBy(s => s.Key).Select(s => $"{s.Key}{s.Value.Level}")),
                     string.Join(",", Equipped(m.Snapshot.Inventory).Select(i => i.Id.Value).Order()))))
        {
            var bot = GoldenServices.At(moment);
            lines.Add($"{moment}: next stat {bot.Points.NextStat(build, moment.Player)}, next skill {bot.Points.NextSkill(build, moment.Player)?.ToString() ?? "none"}");
        }

        var first = GoldenMoments.All[0];
        foreach (var level in new[] { 1, 6, 12, 18, 24, 30, 40, 55, 75 })
        {
            var test = GoldenServices.At(first);
            var bot = test;
            var player = first.Player with
            {
                Stats = With(first.Player.Stats, StatId.Level, level),
                BaseStats = new StatList([new Stat(StatId.Strength, 10), new Stat(StatId.Dexterity, 25), new Stat(StatId.Vitality, 10), new Stat(StatId.Energy, 35), new Stat(StatId.Level, level)]),
                Skills = FrozenDictionary<SkillId, SkillPoints>.Empty,
            };
            var skills = new List<string>();
            for (var point = 0; point < Math.Min(level, 30); point++)
            {
                if (bot.Points.NextSkill(build, player) is not { } skill)
                    break;
                skills.Add(skill.ToString());
                var points = player.Skills.TryGetValue(skill, out var p) ? p.Level : 0;
                player = player with { Skills = player.Skills.Append(new(skill, new SkillPoints((ushort)(points + 1), 0, 0))).GroupBy(s => s.Key).ToFrozenDictionary(g => g.Key, g => g.Last().Value) };
            }

            var stats = new List<string>();
            for (var point = 0; point < 80; point++)
            {
                var stat = bot.Points.NextStat(build, player);
                stats.Add(stat.ToString());
                var value = (player.BaseStats.GetValue(stat) ?? 0) + 1;
                player = player with { BaseStats = With(player.BaseStats, stat, value), Stats = With(player.Stats, stat, value) };
            }

            lines.Add($"level {level} in {first.Snapshot.Map!.Value.Difficulty}: skills {RunLength(skills)}; stats from 10 Strength and Vitality {RunLength(stats)}");
        }

        GoldenFile.Verify("CharacterBuild", lines);
    }

    // "a a a b" as "a x3, b".
    private static string RunLength(IEnumerable<string> items) =>
        string.Join(", ", items.Aggregate(new List<(string Item, int Count)>(), (runs, item) =>
        {
            if (runs.Count > 0 && runs[^1].Item == item)
                runs[^1] = (item, runs[^1].Count + 1);
            else
                runs.Add((item, 1));
            return runs;
        }).Select(r => r.Count == 1 ? r.Item : $"{r.Item} x{r.Count}"));

    // ---- Teleport ----

    /// <summary>
    /// <c>CanTeleportBy</c> over the subtiles round her (a 1280 by 720 window, and a 4:3 one), and <c>NextTeleport</c>
    /// with the path it finds from each recorded moment in the field to the level warps and far points round her. (Stage
    /// 28: both are the library's TeleportPlanner now, reached through the bot's TeleportPaths; the answers stay as pinned.)
    /// </summary>
    [GoldenFact]
    public void Teleport_decisions()
    {
        var lines = new List<string>();
        // (Stage 69, step 8: the TeleportPlanner is registered by AddD2Automation, resolved from the bot's provider.)
        var any = GoldenServices.At(GoldenMoments.All[0]).Services.GetRequiredService<TeleportPlanner>();
        foreach (var halfWidth in new[] { 640.0, 480.0 })
        {
            lines.Add($"CanTeleportBy, half width {F(halfWidth)} (dy down, dx across, every 2 subtiles from -44 to 44):");
            for (var dy = -44; dy <= 44; dy += 2)
                lines.Add("  " + string.Concat(Enumerable.Range(-22, 45).Select(i => any.CanTeleportBy(i * 2, dy, halfWidth) ? '#' : '.')));
        }

        foreach (var moment in Field)
        {
            var here = moment.Player.Position;
            var targets = moment.Warps.Select(w => w.Position).Where(p => p.DistanceTo(here) > 20)
                .Concat([new Point(here.X + 60, here.Y), new Point(here.X, here.Y - 60), new Point(here.X - 45, here.Y + 45)])
                .Take(4).ToList();
            foreach (var target in targets)
            {
                var test = GoldenServices.At(moment);
                var grid = test.GridHere();
                var planner = test.Services.GetRequiredService<TeleportPlanner>();
                // (Bot.NextTeleport went to the Walker at stage 30; a fresh bot had no walk path, so 0 steps walked.)
                var next = planner.NextTeleport(grid, target, 0, out _);
                var path = planner.Path;
                lines.Add($"{moment} at {here.X},{here.Y} to {target.X},{target.Y}: next {(next is { } n ? $"{n.X},{n.Y}" : "none")}, "
                          + $"path {(path is null ? "none" : string.Join(" ", path.Select(p => $"{p.X},{p.Y}")))}");
            }
        }

        GoldenFile.Verify("Teleport", lines);
    }

    [GoldenFact]
    public void The_hidden_window_outlives_the_thread_that_asked_for_it_first()
    {
        // (Windows destroys a window with the thread that made it: made on a pool thread that ended in a long run, its
        // client area read 0 by 0, the bottom panel was no longer in the way, and Teleport_decisions failed now and then.)
        var asks = new Thread(() => GoldenServices.WindowArea());
        asks.Start();
        asks.Join();
        var (_, _, width, height) = GoldenServices.WindowArea();
        Assert.Equal((1280, 720), (width, height));
    }

    // ---- MakeRoomFor ----

    /// <summary>
    /// <c>MakeRoomFor</c>: what it drops first from each recorded inventory for items of several sizes. The test stands in
    /// for the game: the inventory key opens and closes the panel, and a click into it lifts the items (so the item
    /// clicked is on the cursor), after which the room is there.
    /// </summary>
    [GoldenFact]
    public async Task MakeRoomFor_decisions()
    {
        var lines = new List<string>();
        var sizes = new[] { (1, 1, false), (2, 2, false), (2, 3, false), (2, 4, false), (2, 4, true) };
        foreach (var moment in GoldenMoments.All.DistinctBy(m => string.Join(",", m.Snapshot.Inventory.Items.Where(i => i.Location == ItemLocation.Inventory).Select(i => i.Id.Value).Order())))
        {
            var carried = moment.Snapshot.Inventory.Items.Where(i => i.Location == ItemLocation.Inventory).ToList();
            lines.Add($"{moment}: {carried.Count} items carried, {InventoryRoom.FreeCellsOf(carried)} cells free");
            foreach (var (width, height, dropKept) in sizes)
            {
                var label = $"  {width}x{height}{(dropKept ? " (kept items too)" : "")}";
                if (InventoryRoom.Fits(carried, width, height))
                {
                    lines.Add($"{label}: fits");
                    continue;
                }

                var test = GoldenServices.At(moment);
                var bot = test;
                var inventoryKey = bot.Get<KeyBindingsCache>().Keys.Inventory.VirtualKey();
                test.Source.Menus = moment.Snapshot.Menus with { Inventory = false };
                test.Input.OnSent = input =>
                {
                    if (input is { Input: "PressKey" } && input.Key == inventoryKey)
                        test.Source.Menus = test.Source.Menus!.Value with { Inventory = !test.Source.Menus.Value.Inventory };
                    else if (input is { Input: "LeftClick" } && test.Source.Menus!.Value.Inventory)
                        test.Source.Inventory = moment.Snapshot.Inventory with
                        {
                            Items = moment.Snapshot.Inventory.Items.Select(i => i.Location == ItemLocation.Inventory ? i with { Location = ItemLocation.Cursor } : i).ToList(),
                        };
                };
                var givenUp = bot.Get<InventoryKeeper>().GivenUpFor(width, height, dropKept); // (what is sold for the room in town)
                await bot.Get<InventoryKeeper>().MakeRoomForAsync(width, height, dropKept); // (stage 69: the library's InventoryKeeper)
                var dropped = bot.Get<LootCollector>().Ignored.ToList(); // (stage 33: the LootCollector's, was the bot's _unreachableItems)
                Assert.Equal(givenUp is null ? [] : [givenUp.Id], dropped.Take(1));
                lines.Add($"{label}: {(dropped.Count == 0 ? "nothing it may drop" : string.Join(", ", dropped.Select(id => Describe(carried.Single(i => i.Id == id)))))}");
            }
        }

        GoldenFile.Verify("MakeRoomFor", lines);
    }

    // ---- IsWanted ----

    /// <summary>
    /// <c>IsWanted</c>: whether each item on the ground near her at a recorded moment is picked up. (A valuable item with
    /// no room sends her to town to sell, a trip the test does not make: that answer is left out, as within five minutes
    /// of the last trip.)
    /// </summary>
    [GoldenFact]
    public async Task IsWanted_decisions()
    {
        var lines = new List<string>();
        foreach (var moment in Field)
        {
            var ground = moment.Snapshot.Inventory.Items.Where(i => i.Location == ItemLocation.Ground && i.Position.DistanceTo(moment.Player.Position) <= 30).ToList();
            if (ground.Count == 0)
                continue;
            var bot = GoldenServices.At(moment);
            GoldenServices.Field(bot.Get<TownTripCheck>(), "_nextSellingTrip").SetValue(bot.Get<TownTripCheck>(), DateTime.MaxValue); // (stage 33: the TownTripCheck's)
            lines.Add($"{moment}: {InventoryRoom.FreeCellsOf(moment.Snapshot.Inventory.Items.Where(i => i.Location == ItemLocation.Inventory).ToList())} cells free");
            foreach (var item in ground)
                lines.Add($"  {Describe(item)}: {(await IsWantedAsync(bot, item, moment.Player, moment.Snapshot.Inventory) ? "picked up" : "left")}");
        }

        // A potion of each kind she carries at her feet, with fewer of the potions carried in the inventory (the belt as
        // recorded): how many she carries besides the belt decides.
        foreach (var moment in Field.DistinctBy(m => string.Join(",", m.Snapshot.Inventory.Items.Where(i => i.IsPotion).Select(i => $"{i.Class}{i.Location}").Order())).Take(6))
        {
            var bot = GoldenServices.At(moment);
            GoldenServices.Field(bot.Get<TownTripCheck>(), "_nextSellingTrip").SetValue(bot.Get<TownTripCheck>(), DateTime.MaxValue); // (stage 33: the TownTripCheck's)
            var inventory = moment.Snapshot.Inventory;
            var carried = inventory.Items.Where(i => i.Location == ItemLocation.Inventory && i.IsPotion).ToList();
            lines.Add($"{moment}: {carried.Count} potions carried, {inventory.Belt.Items.Count} in the belt of {inventory.Belt.Rows} rows");
            foreach (var kind in inventory.Items.Concat(inventory.Belt.Items).Where(i => i.IsPotion).DistinctBy(i => i.Class).OrderBy(i => i.Class))
            {
                var potion = kind with { Id = new UnitId(0xFFFF_0001), Location = ItemLocation.Ground, Position = moment.Player.Position };
                var answers = new List<string>();
                foreach (var keep in new[] { 0, 2, 4, 8, 10, 11, 12 })
                {
                    var fewer = inventory with { Items = inventory.Items.Where(i => !carried.Contains(i) || carried.IndexOf(i) < keep).ToList() };
                    answers.Add($"{Math.Min(keep, carried.Count)} carried {(await IsWantedAsync(bot, potion, moment.Player, fewer) ? "picked up" : "left")}");
                }
                lines.Add($"  a {potion.Class} at her feet: {string.Join(", ", answers.Distinct())}");
            }
        }

        GoldenFile.Verify("IsWanted", lines);
    }

    // The bot's IsWanted, awaited (stage 64: the selling trip it may take is asynchronous).
    private static Task<bool> IsWantedAsync(GoldenServices bot, Item item, MainPlayer player, Inventory inventory) =>
        bot.Get<LootCollector>().IsWantedAsync(item, player, inventory);

    // ---- ItemRules ----

    /// <summary>
    /// <c>ItemRules.Score</c>, <c>IsUpgrade</c> and <c>IsToSell</c> of every item seen in the recorded moments (worn,
    /// carried, stashed, on the ground, at a vendor), each weighed against what she wore when it was first seen.
    /// </summary>
    [GoldenFact]
    public void ItemRules_decisions()
    {
        var lines = new List<string>();
        var seen = new HashSet<(uint, ItemLocation)>();
        foreach (var moment in GoldenMoments.All)
        {
            var bot = GoldenServices.At(moment);
            var equipped = Equipped(moment.Snapshot.Inventory);
            foreach (var item in moment.Snapshot.Inventory.Items.Where(i => seen.Add((i.Id.Value, i.Location))))
            {
                var carried = item with { Location = ItemLocation.Inventory };
                lines.Add($"{Describe(item)} (seen at {moment.Index}): score {(bot.Get<GearEvaluator>().Score(item, moment.Player.Class) is { } score ? F(score) : "none")}, "
                          + $"gain {(bot.Get<GearEvaluator>().Gain(item, moment.Player, equipped) is { } gain ? F(gain) : "none")}, "
                          + $"upgrade {bot.Get<GearEvaluator>().IsUpgrade(item, moment.Player, equipped)}, to sell {bot.Get<SellPolicy>().IsToSell(item, moment.Player, equipped)}, "
                          + $"carried to sell {bot.Get<SellPolicy>().IsToSell(carried, moment.Player, equipped)}");
            }
        }

        // What she wears with a few points of Vitality more, then of Fire Resistance: from how much more an item is an
        // upgrade (and so is kept, not sold).
        var first = GoldenMoments.All[0];
        var firstBot = GoldenServices.At(first);
        var worn = Equipped(first.Snapshot.Inventory);
        foreach (var item in worn)
        {
            foreach (var stat in new[] { StatId.Vitality, StatId.FireResist })
            {
                var answers = new[] { 1, 2, 3, 4, 5, 6, 8, 10, 15 }.Select(more =>
                {
                    var better = item with { Id = new UnitId(0xFFFF_0002), Location = ItemLocation.Inventory, Stats = With(item.Stats, stat, (item.GetStat(stat) ?? 0) + more) };
                    return $"+{more} gains {(firstBot.Get<GearEvaluator>().Gain(better, first.Player, worn) is { } gain ? F(gain) : "none")}: "
                           + $"{(firstBot.Get<GearEvaluator>().IsUpgrade(better, first.Player, worn) ? "upgrade" : firstBot.Get<SellPolicy>().IsToSell(better, first.Player, worn) ? "sold" : "kept")}";
                });
                lines.Add($"worn {Describe(item)} with more {stat}: {string.Join(", ", answers)}");
            }
        }

        GoldenFile.Verify("ItemRules", lines);
    }

    // ---- Runewords ----

    /// <summary>
    /// <c>Runewords.BestFor</c> of every base seen (a normal or superior item with sockets), and <c>Wanted</c> (the best
    /// base kind per runeword her runes make) at each moment whose runes or level differ.
    /// </summary>
    [GoldenFact]
    public void Runewords_decisions()
    {
        var lines = new List<string>();
        var seen = new HashSet<uint>();
        foreach (var moment in GoldenMoments.All)
        {
            var bases = moment.Snapshot.Inventory.Items
                .Where(i => i.Quality is ItemQuality.Normal or ItemQuality.Superior && !i.IsRuneword && i.IsSocketed && seen.Add(i.Id.Value)).ToList();
            if (bases.Count == 0)
                continue;
            var bot = GoldenServices.At(moment);
            foreach (var item in bases)
                lines.Add($"{Describe(item)} (seen at {moment.Index}): {bot.Get<RunewordPlanner>().BestFor(item)?.ToString() ?? "nothing worth making"}");
        }

        foreach (var moment in GoldenMoments.All.DistinctBy(m => (m.Player.Level,
                     string.Join(",", m.Snapshot.Inventory.Items.Where(D2Dotnet.Automation.Items.KeepPolicy.IsRune).Select(i => i.Class).Order()),
                     string.Join(",", Equipped(m.Snapshot.Inventory).Select(i => i.Id.Value).Order()))))
        {
            var bot = GoldenServices.At(moment);
            var owned = bot.Get<RunewordPlanner>().OwnedRunes();
            lines.Add($"{moment}, runes {string.Join(" ", owned.OrderBy(r => r.Key).Select(r => $"{r.Key}x{r.Value}"))}: wanted {string.Join("; ", bot.Get<RunewordPlanner>().Wanted())}");
        }

        GoldenFile.Verify("Runewords", lines);
    }

    // ---- QuestRunner ----

    // Every quest done up to (not including) the first of each act, then each of its quests in turn: the statuses the order is asked at.
    private static IEnumerable<(string Name, IReadOnlyDictionary<QuestId, QuestStatus> Quests)> QuestStates()
    {
        var all = Enum.GetValues<QuestId>().Where(q => q <= QuestId.Act5EveOfDestruction).ToList();
        foreach (var upTo in all.Append((QuestId)(-1)))
        {
            var done = upTo == (QuestId)(-1) ? all : all.Where(q => q < upTo).ToList();
            yield return ($"done before {(upTo == (QuestId)(-1) ? "none (all done)" : upTo.ToString())}",
                all.ToDictionary(q => q, q => done.Contains(q) ? QuestStatus.UpdateQuestLogCompleted | QuestStatus.RewardGranted : QuestStatus.None));
        }
    }

    /// <summary>
    /// The quest runner is made before a game is entered (GoalHost resolves it before the game's scope is opened), and since
    /// stage 69, step 16, the quests' services hold the roles the acts' quests ask from then on, not at each call: making
    /// them reads nothing of the game and sends it no input.
    /// </summary>
    [GoldenFact]
    public void QuestRunner_is_made_without_a_read_of_the_game()
    {
        var test = GoldenServices.At(GoldenMoments.All.First(m => m.Kind == "town"));
        test.Source.Reads.Clear();

        _ = test.Get<GameAgent>();
        _ = test.Get<QuestRunner>();

        Assert.Empty(test.Source.Reads);
        Assert.Empty(test.Input.Sent);
    }

    /// <summary>
    /// <c>QuestRunner.Next</c>: the quests in their order, the next one at each recorded town moment, and at a recorded
    /// moment with the quests done up to each quest of the game in turn.
    /// </summary>
    [GoldenFact]
    public void QuestRunner_next()
    {
        // (Stage 69: the list as the goal runner's activities, by what it reads of each: the quest it counts by (an IQuestActivity's,
        // else its log name), the title, the level, the reward givers and whether it waits for the guide's level.)
        var context = new ActivityContext(new ActivityReporter());
        var lines = GoldenServices.At(GoldenMoments.All.First(m => m.Kind == "town")).Get<QuestRunner>().Activities
            .Select((a, i) => $"{i}: {(a is IQuestActivity q ? q.Quest.ToString() : a.LogName)}, \"{a.Title}\", from level {a.MinimumLevel(context)}, "
                              + $"givers [{string.Join(", ", a.RewardGivers)}]{(a is IQuestActivity { WaitsForGuideLevel: true } ? "" : ", not waiting for the guide's level")}")
            .ToList();
        // The Countess runs keep when they are due next and their target (worked out again every 5 minutes): each question
        // starts from a quest list as a new run has it, the runs due or waiting for their next round. (Stage 69: their
        // state is the bot's, one a run. Step 20: the run is the library's QuestRunner, the bot's Quests.)
        string Next(GoldenServices test, bool countessWaiting)
        {
            // (Stage 52: the runs' state is the library BossRun's BossRunState.)
            var runner = test.Get<QuestRunner>();
            test.Get<BossRunState>().TargetAt = DateTimeOffset.MinValue;
            test.Get<BossRunState>().Target = null;
            test.Get<BossRunState>().NextRound = countessWaiting ? DateTimeOffset.MaxValue : DateTimeOffset.MinValue;
            return runner.Next()?.Title ?? "none";
        }

        foreach (var moment in GoldenMoments.All.Where(m => m.Kind == "town"))
            lines.Add($"{moment}: next {Next(GoldenServices.At(moment), false)}; with the Countess runs waiting {Next(GoldenServices.At(moment), true)}");

        var town = GoldenMoments.All.First(m => m.Kind == "town");
        foreach (var (name, quests) in QuestStates())
        {
            var test = GoldenServices.At(town);
            test.Source.Quests = quests;
            var due = Next(test, false);
            lines.Add($"{town}, {name}: next {due}; with the Countess runs waiting {Next(test, true)}");
        }

        GoldenFile.Verify("QuestRunner", lines);
    }

    /// <summary>
    /// Stage 51: the goal runner's selector (<c>PriorityActivitySelector</c> over the quests as activities, the gold farming
    /// answering the funds requests it reads) picks, at each recorded town moment and over the quest-state sequence (the
    /// quests of the game done one after another), the quest <c>QuestRunner.Next</c> picks (the first not done, asked twice
    /// over), with the Countess runs due and waiting; the reason names it. (Stage 69: both over the library's catalogue; the
    /// picks themselves are the QuestRunner golden file's.)
    /// </summary>
    [GoldenFact]
    public void GoalRunner_picks_in_QuestRunner_order()
    {
        QuestRunner Runner(GoldenServices test, bool countessWaiting)
        {
            var runner = test.Get<QuestRunner>();
            test.Get<BossRunState>().TargetAt = DateTimeOffset.MinValue;
            test.Get<BossRunState>().Target = null;
            test.Get<BossRunState>().NextRound = countessWaiting ? DateTimeOffset.MaxValue : DateTimeOffset.MinValue;
            return runner;
        }

        string Next(GoldenServices test, bool countessWaiting) => Runner(test, countessWaiting).Next()?.Title ?? "none";

        string Now(GoldenServices test, bool countessWaiting)
        {
            var runner = Runner(test, countessWaiting);
            var context = new ActivityContext(new ActivityReporter());
            var choice = new PriorityActivitySelector(test.Get<FundsRequests>()).Next(runner.Activities, context);
            if (choice is not null)
                Assert.Equal($"the next quest not done: {choice.Activity.Title}", choice.Reason);
            return choice?.Activity.Title ?? "none";
        }

        var asked = 0;
        foreach (var moment in GoldenMoments.All.Where(m => m.Kind == "town"))
        {
            foreach (var waiting in new[] { false, true })
            {
                Assert.Equal(Next(GoldenServices.At(moment), waiting), Now(GoldenServices.At(moment), waiting));
                asked++;
            }
        }

        var town = GoldenMoments.All.First(m => m.Kind == "town");
        var picked = new List<string>();
        foreach (var (name, quests) in QuestStates())
        {
            foreach (var waiting in new[] { false, true })
            {
                var before = GoldenServices.At(town);
                before.Source.Quests = quests;
                var now = GoldenServices.At(town);
                now.Source.Quests = quests;
                var expected = Next(before, waiting);
                Assert.Equal(expected, Now(now, waiting));
                if (!waiting)
                    picked.Add($"{name}: {expected}");
                asked++;
            }
        }

        Assert.True(asked > 2, "no recorded moment");
        // The sequence moves on through the game (each quest done takes the pick past it), as before.
        Assert.True(picked.Distinct().Count() > 10, string.Join(" / ", picked));
    }

    // ---- Shop.BeltLayout ----

    /// <summary>
    /// <c>Shop.BeltLayout</c> in each act's town, with the act's quests not started and with each of its bosses
    /// (Andariel, Radament, the Summoner, Duriel) the next to kill.
    /// </summary>
    [GoldenFact]
    public void Shop_belt_layout()
    {
        var lines = new List<string>();
        var moment = GoldenMoments.All.First(m => m.Kind == "town");
        var map = moment.Snapshot.Map!.Value;
        var done = QuestStatus.UpdateQuestLogCompleted | QuestStatus.RewardGranted;
        var states = new (string Name, Func<QuestId, QuestStatus> Status)[]
        {
            ("nothing done", _ => QuestStatus.None),
            ("all done", _ => done),
            ("Andariel next", q => q < QuestId.Act1SistersToTheSlaughter ? done : QuestStatus.None),
            ("Radament next", q => q < QuestId.Act2RadamentsLair ? done : QuestStatus.None),
            ("the Summoner next", q => q < QuestId.Act2TheSummoner ? done : QuestStatus.None),
            ("Duriel next", q => q < QuestId.Act2TheSevenTombs ? done : QuestStatus.None),
        };
        foreach (var town in new[] { AreaId.RogueEncampment, AreaId.LutGholein, AreaId.KurastDocks, AreaId.PandemoniumFortress, AreaId.Harrogath })
        {
            foreach (var (name, status) in states)
            {
                var test = GoldenServices.At(moment);
                test.Source.Map = map with { Area = town };
                test.Source.Player = moment.Player with { Area = town };
                test.Source.Quests = Enum.GetValues<QuestId>().Where(q => q <= QuestId.Act5EveOfDestruction).ToDictionary(q => q, status);
                lines.Add($"{town}, {name}: {string.Join(" ", test.Get<IRestockPlan>().BeltLayout())}"); // (the library's ProfileRestockPlan)
            }
        }

        GoldenFile.Verify("BeltLayout", lines);
    }
}
