using D2Dotnet;
using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Build;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Goals;
using D2Dotnet.Automation.Navigation;
using D2Dotnet.Automation.Session;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.Town;
using D2Dotnet.Automation.Windows;
using D2Dotnet.Automation.World;
using D2Dotnet.Extensions.DependencyInjection;
using D2Dotnet.Files;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using D2Dotnet.Memory;
using D2Dotnet.Overlay;
using D2Dotnet.Tools;
using D2Dotnet.Tools.Commands;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

/// <summary>
/// The bot's run as the Generic Host's background service: the library attaches the game and brings them into one, the run
/// the options ask for is played, and the host stops. The exit code: 0 done, 1 not started (no game, another bot running,
/// no hook) or stopped by the host (Ctrl+C), 2 stopped or fled, 4 hung (no heartbeat for five minutes: the library ends it).
/// </summary>
internal sealed class GoalHost(BotOptions options, IHostApplicationLifetime lifetime) : BackgroundService
{
    private volatile Task<int>? _run;
    private CancellationToken _stopping;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _stopping = stoppingToken;
        // Off the host's start: the run goes on the pool, so the host has started (and Ctrl+C is heard) while it plays.
        await Task.Yield();
        try
        {
            await (_run = RunAsync(stoppingToken));
        }
        finally
        {
            lifetime.StopApplication(); // (the run is over, done, stopped or failed: so is the host)
        }
    }

    /// <summary>The ended run's exit code; 1 when the host's stop cancelled it or came before it; its exception again when it failed.</summary>
    public async Task<int> ExitCodeAsync()
    {
        try
        {
            return _run is { } run ? await run : 1;
        }
        // The host's stop, cancelling the run's token: caught at the scope that owns the token (section 7.2).
        catch (OperationCanceledException) when (_stopping.IsCancellationRequested)
        {
            Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] Stopped: the host is stopping.");
            return 1;
        }
    }

    private async Task<int> RunAsync(CancellationToken cancellationToken)
    {
        using var game = GameInstall.Open(options.InstallPath);
        using var log = new RunLog(Console.Out);
        using var overlayEvents = new D2Dotnet.Overlay.Contributors.EventFeed(log.Events); // (the overlay's last events: the log's from here on)
        using var attached = GameAttachment.Attach(new() { InstanceName = "SampleBot", ReadOnly = options.Plan, Record = options.Record },
            game.Data, new(D2Dotnet.Automation.Persistence.DataFolder.DefaultPath()), log.Activity, log.Loggers);
        if (attached is null)
            return 1;

        // The composition root: the game's provider, made once the game is attached; each role is made on its first use.
        await using var provider = new ServiceCollection()
            .AddRunLog(log)
            .AddSingleton(overlayEvents)
            .AddD2Dotnet(game)
            .AddSampleBot(options.HellRespec, options.ThisDifficultyOnly).LetThrough(options.Run?.StartsWith("quest ", StringComparison.Ordinal) == true ? options.Run[6..].Trim() : null) // (one asked for: no level gate)
            .AddAttachedGame(attached)
            .AddSingleton(new D2Dotnet.Automation.Session.CharacterChoice(options.Character, options.NewClass) { Difficulty = options.Difficulty })
            .AddGameEntrance()
            .AddGameWatchers()
            .AddProofTrail(o => (o.Enabled, o.Seconds) = (options.Trail, options.TrailSeconds))
            .AddGameRecording(o => o.Enabled = options.Trail)
            .AddOverlay()
            .BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
        await provider.StartCommandsAsync(cancellationToken);
        if (await provider.GetRequiredService<GameEntrance>().EnterAsync(cancellationToken) is not { } context)
            return 1;

        var quests = provider.GetRequiredService<QuestRunner>();
        // The scope of the game the character is in: their class read, their profile chosen. Each new game opens its own.
        provider.GetRequiredService<CurrentGame>().OpenGameScope();
        // Every clock wait of this flow is a safe point of the bot's heartbeat; then the watchers start on it.
        using var safePoints = provider.GetRequiredService<IGameClock>().BeatOn(provider.GetRequiredService<WaitHeartbeat>());
        provider.GetRequiredService<GameWatchers>().Start();
        log.Activity.Write($"missiles.txt: {game.Data.Missiles.Count} classes; ground fire: {string.Join(", ", game.Data.Missiles.Values.Where(m => m.IsGroundFire).Select(m => m.Name))}.");
        provider.GetRequiredService<OverlayHost>().Start(provider.GetRequiredService<GameWindow>().Handle,
            game.Files.ReadFile("data/hd/ui/fonts/formal436bt.ttf"), game.Files.ReadFile("data/hd/ui/fonts/exocetblizzardot-medium.otf"));

        // `d2dotnet run ...` is the SampleBot with its D2_RUN: a command is run at once, here, a script as the run below.
        var commands = new GameCommandRunner(GameCommands.All());
        var session = GameSession.From(provider, Console.Out);
        var command = options.Run is { Length: > 0 } named ? commands.Find(named) : null;
        // (A D2_RUN naming no command is said once and the normal run played: an exit had the supervisor start their 30 times.)
        if (options.Run is { Length: > 0 } unknown && command is null)
            log.Activity.Write(commands.RefusedForTheNormalRun(unknown));

        if (command is ({ IsRun: false } probe, var probeArguments))
            return await probe.RunAsync(session, probeArguments, cancellationToken);
        if (options.QuestLog)
        {
            await provider.GetRequiredService<IQuestLogProof>().TakeAsync("quest log", cancellationToken);
            return 0;
        }

        var screenshots = provider.GetRequiredService<IScreenshots>();
        if (options.Screenshot)
            return screenshots.Screenshot("requested") is null ? 1 : 0;
        if (options.Plan)
            return PrintPlan(provider, quests, context);

        // (No pause before the start: it was for letting go of the mouse, and the game plays in the background, unfocused,
        // the mouse the user's; 3 s at every start and every swap, 19 December 2026.)
        Console.WriteLine($"Seed 0x{context.Seed:X8}, {context.Difficulty}. Starting; the game can stay in the background and unfocused, and you keep the mouse.");
        // D2_HANG=<seconds>: the character stands that long sending and logging nothing, to prove the watchers; debug only.
        if (options.HangSeconds is { } hangSeconds)
        {
            log.Reporter.Step = $"a hang provoked for {hangSeconds} s (D2_HANG)";
            provider.GetRequiredService<IGameClock>().Sleep(TimeSpan.FromSeconds(hangSeconds), "Main");
        }

        try
        {
            if (options.Town)
            {
                // (To town, healed, then the whole visit: the library's own, as a script asks it.)
                await provider.GetRequiredService<D2Dotnet.Automation.GameAgent>().Town.VisitAsync(TownVisitProfile.Full, cancellationToken);
            }
            else if (options.NewGame)
                await provider.GetRequiredService<INewGames>().NewGameAsync(cancellationToken: cancellationToken);
            else if (options.SpendPoints)
                await provider.GetRequiredService<IPointSpender>().SpendPointsAsync(cancellationToken: cancellationToken);
            else
            {
                // Their corpse first, wherever an earlier run left it.
                await provider.GetRequiredService<DeathRecovery>().RecoverAtStartAsync(cancellationToken: cancellationToken);
                provider.GetRequiredService<CorpseRecovery>().RememberGear();
                if (command is not ({ } script, { } scriptArguments))
                    await quests.RunAsync(cancellationToken: cancellationToken);
                else
                {
                    var result = await script.RunAsync(session, scriptArguments, cancellationToken);
                    if (result != 2)
                        log.Activity.Write($"D2_RUN \"{options.Run!.Replace('\n', ' ')}\": {(result == 0 ? "done" : "not done")}.");
                    return result;
                }
            }

            return 0;
        }
        catch (AutomationStoppedException stopped)
        {
            screenshots.Screenshot("stopped");
            Console.WriteLine($"Stopped: {stopped.Message}");
            log.Activity.Write($"Stopped at: {stopped.StackTrace?.ReplaceLineEndings(" | ")}"); // (three stops on "Not in a game any more.")
            await LeaveMonstersAsync(provider, log, cancellationToken);
            return 2;
        }
        catch (LowLifeException low)
        {
            Console.WriteLine($"Stopped: {low.Message}");
            await LeaveMonstersAsync(provider, log, cancellationToken);
            return 2;
        }
    }

    // A run that stops among monsters saves and exits: nobody plays the character until the bot is started again.
    // (Osmund's quest stopped beside Treehead's pack, and the character stood there until they were dead; run3895 08:06:14, 23 December 2026.)
    private static async Task LeaveMonstersAsync(IServiceProvider provider, RunLog log, CancellationToken cancellationToken)
    {
        var reader = provider.GetRequiredService<GameReader>();
        if (reader.ReadMainPlayer() is not { } player || player.Area.IsTown() || (player.GetStat(StatId.Life) ?? 0) == 0
            || !reader.ReadMonsters().Any(m => m.IsEnemy && m.Position.DistanceTo(player.Position) <= 40))
            return;
        log.Activity.Write("Stopped among monsters: out of the game, not left standing there.");
        await provider.GetRequiredService<GameSessionManager>().SaveAndExitAsync(cancellationToken);
    }

    // --plan: who the character is, every activity of the run with its state, the quest log, the next pick and where the character would level; 0.
    private static int PrintPlan(IServiceProvider provider, QuestRunner quests, MapContext context)
    {
        var (reader, levels, asked) = (provider.GetRequiredService<GameReader>(), provider.GetRequiredService<D2Dotnet.Data.GameDatabase>().Levels, provider.GetRequiredService<ActivityContext>());
        var player = reader.ReadMainPlayer()!;
        Console.WriteLine($"{player.Name} ({player.Class}, level {player.Level}) in {player.Area}; seed 0x{context.Seed:X8}, {context.Difficulty}.");
        Console.WriteLine($"  Life {(player.GetStat(StatId.MaxLife) ?? player.BaseStats.GetValue(StatId.MaxLife))}, mana {(player.GetStat(StatId.MaxMana) ?? player.BaseStats.GetValue(StatId.MaxMana))}; strength {player.BaseStats.GetValue(StatId.Strength)}, dexterity {player.BaseStats.GetValue(StatId.Dexterity)}, vitality {player.BaseStats.GetValue(StatId.Vitality)}, energy {player.BaseStats.GetValue(StatId.Energy)}; unspent {player.GetStat(StatId.StatPoints) ?? 0} stat and {player.GetStat(StatId.SkillPoints) ?? 0} skill points.");
        Console.WriteLine("  Skills: " + string.Join(", ", player.Skills.Where(s => s.Value.Level > 0).Select(s => $"{s.Key} {s.Value.Level}")));
        foreach (var quest in quests.Activities)
            Console.WriteLine($"  {QuestRunner.IdOf(quest)}: {(quest.IsDone(asked) ? "done" : "to do")}"
                              + (quest is IQuestActivity { IsErrand: false } counted ? $" ({reader.ReadQuests().GetValueOrDefault(counted.Quest)})" : ""));
        Console.WriteLine("  Quest log (every quest with a status): " + string.Join(", ", reader.ReadQuests().Where(q => q.Value != 0).Select(q => $"{q.Key}={q.Value}")));
        Console.WriteLine(quests.Next() is { } next ? $"Next: {QuestRunner.IdOf(next)}." : "Every quest the bot knows is done.");
        Console.WriteLine($"Levelling areas for level {player.Level}: {string.Join(", ", provider.GetRequiredService<ILevellingAreaSelector>().Choose(asked, player.Level).Select(a => $"{a} ({levels.Find(a)?.MonsterLevelIn(context.Difficulty)})"))}.");
        return 0;
    }
}
