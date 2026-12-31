using D2Dotnet;
using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Farming;
using D2Dotnet.Automation.Goals;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Movement;
using D2Dotnet.Automation.Learned;
using D2Dotnet.Automation.Quests;
using D2Dotnet.Automation.Town;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

/// <summary>
/// The library as the SampleBot plays with it: every role is <c>AddD2Automation</c>'s; what is registered here is the
/// SampleBot's choice, its goal (every quest of the difficulty), gold farmed when the character is broke, the Countess runs for a
/// runeword's runes, and the few settings it starts from.
/// </summary>
internal static class SampleBotServices
{
    // Broke (below 1,000 gold past level 10): gold farmed to 5,000 before anything else (quests, rewards, waypoints, the Leaf
    // staff); then played on until it falls below that again. (5,000, not 50,000: the user's call; the Leaf staff costs 1,000.)
    private const int GoldStartBelow = 1_000, GoldFromLevel = 11;

    /// <summary>Adds the library's roles and the SampleBot's choices; the attached game and its data are the caller's.</summary>
    /// <param name="services">Where they are added.</param>
    /// <param name="hellRespec">The Sorceress's Hell respec to Frozen Orb and Fire Ball.</param>
    /// <param name="thisDifficultyOnly">Every quest of the difficulty the character plays, and then stop, not on to the next one.</param>
    /// <param name="last">The names of the quests done after all the others, divided by commas (null: none).</param>
    public static IServiceCollection AddSampleBot(this IServiceCollection services, bool hellRespec = false, bool thisDifficultyOnly = false, string? last = null) => (hellRespec ? services.AddCharacterProfile(Profiles.OrbFireSorceress) : services)
        // Every clock wait on the bot's thread a safe point of its heartbeat (stage 23), so End, a death, an arrival and a
        // stall are noticed during a long wait too, within ClockOptions.BeatEvery.
        .AddSingleton(new ClockOptions { BeatOnWait = true, BeatEvery = TimeSpan.FromMilliseconds(50) }) // (their life looked at every 50 ms in a wait: SurvivalCheck.AtLeastEvery)
        // The Trade heights of the NPCs' menus, as measured (Akara's: Cancel or Akara below 130, Talk at 142 to 154); the others' are found by trying.
        .AddSingleton(new LearnedClicks(new Dictionary<MonsterId, int> { [MonsterId.Akara] = 166, [MonsterId.Asheara] = 142, [MonsterId.Drehya] = 146, [MonsterId.Malah] = 178 }))
        // Broke: gold farmed before anything else. Countess runs (three at a time) for a runeword worth having whose missing
        // runes the character drops often, right after Akara's respec; a base from the shops of the difficulty below.
        .AddSingleton(sp => PlacedActivity.First(new GoldFarmRun(sp.GetRequiredService<FarmRoles>(), sp.GetRequiredService<HeartbeatPlayer>(),
            sp.GetRequiredService<IWaypointRegistry>(), sp.GetRequiredService<Wolverine.IMessageBus>(), sp.GetRequiredService<FarmingMode>(), sp.GetRequiredService<GameDatabase>(),
            sp.GetRequiredService<IFundsRequests>(),
            new GoldFarmOptions { StartBelow = GoldStartBelow, StopAt = GoldFarmOptions.DefaultStopAt, FromLevel = GoldFromLevel }, sp.GetService<ILogger<GoldFarmRun>>()) { Hunt = sp.GetRequiredService<D2Dotnet.Automation.Survival.GoldHunt>(), Upkeep = sp.GetRequiredService<D2Dotnet.Automation.Town.Upkeep>(), Events = sp.GetRequiredService<D2Dotnet.Automation.Diagnostics.IAutomationEvents>(),
                KeepsGame = () => sp.GetRequiredService<D2Dotnet.Automation.Quests.Act4.ChaosSanctuaryProgress>().KeepsGame || sp.GetRequiredService<GameWorthKeeping>() is { QuestWaits: true } or { QuestLeft: true }
                    || sp.GetRequiredService<GameWorthKeeping>().SomeOfThemFell?.Invoke() == true
                    || sp.GetRequiredService<D2Dotnet.Automation.Quests.QuestServices>().BaalWaves.BegunAt is not null,
                Hurries = () => sp.GetRequiredService<D2Dotnet.Automation.Quests.Act4.ChaosSanctuaryProgress>().HurtBossWaits(sp.GetRequiredService<IGameClock>().Time.GetUtcNow().UtcDateTime),
                BossWaits = () => sp.GetRequiredService<D2Dotnet.Automation.Town.MercenaryState>() is { BossNeedsThem: true, MercenaryDead: true } is var onlyMercenaryHurts
                    && (sp.GetRequiredService<GameWorthKeeping>().BossBeforeGold(onlyMercenaryHurts)
                        // (Nor with seals open, the portal to them gone: four open and two of their bosses dead, the mercenary back, and the character
                        // farmed on for a Long Sword; run4007 14:48:13, 24 December 2026.)
                        || (sp.GetRequiredService<D2Dotnet.Automation.Quests.Act4.ChaosSanctuaryProgress>().UnderWay && !onlyMercenaryHurts)) }))
                    // (Not a boss only their dead mercenary can hurt: the gold for them comes first, or the character stands before the Grand Vizier of
                    // Chaos without them, again and again; run4004 13:58:42-14:00:23, 24 December 2026.)
        .AddSingleton(sp => PlacedActivity.AfterActivity(sp.GetRequiredService<LowerDifficultyWeapons>(), a => a is RespecActivity))
        .AddSingleton(sp => PlacedActivity.AfterActivity(sp.GetRequiredService<LowerDifficultyBases>(), a => a is RespecActivity)).AddSingleton(new BossRunState())
        .AddSingleton(sp => PlacedActivity.AfterActivity(new BossRun(sp.GetRequiredService<FarmRoles>(), sp.GetRequiredService<ICarriedItems>(),
            sp.GetRequiredService<ICountessTargets>(), sp.GetRequiredService<IGameClock>(), BossRuns.CountessForRunewordRunes,
            sp.GetRequiredService<BossRunState>(), new BossRunOptions { MinimumLevel = 12, FirstAfter = TimeSpan.FromMinutes(20) }, sp.GetService<ILogger<BossRun>>()) { BossNext = () => sp.GetRequiredService<D2Dotnet.Automation.Town.MercenaryService>().BossNext(BossRuns.CountessForRunewordRunes.Lair), KeepsGame = () => sp.GetRequiredService<GameWorthKeeping>().Now,
            Beyond = () => sp.GetRequiredService<D2Dotnet.Memory.GameReader>().ReadMainPlayer() is { } character && sp.GetRequiredService<IThreatAssessment>().CannotKillBoss(character, AreaId.TowerCellarLevel5, "TheCountess"), Rounds = sp.GetRequiredService<D2Dotnet.Automation.Learned.FarmRounds>() }, a => a is RespecActivity))
        .AddSingleton(sp => new PriorityActivitySelector(sp.GetRequiredService<IFundsRequests>())
        {
            Last = a => last?.Split(',', StringSplitOptions.TrimEntries).Contains(a.Title, StringComparer.OrdinalIgnoreCase) == true,
        })
        // The run's goal: every quest of the difficulty, with the gold farming and the Countess runs in their places.
        .AddSingleton(sp => thisDifficultyOnly
            ? Goals.CompleteDifficulty(QuestScope.AllQuests, sp.GetRequiredService<QuestCatalog>(), sp.GetServices<PlacedActivity>())
            : Goals.CompleteEachDifficulty(QuestScope.AllQuests, sp.GetRequiredService<QuestCatalog>(), sp.GetServices<PlacedActivity>()))
        // Everything else: the library's defaults (TryAdd: what is registered above is kept).
        .AddD2Automation()
        // The class profiles (stage 40): the one played chosen by the class read in the game, one scope per game.
        .AddCharacterProfiles();
}
