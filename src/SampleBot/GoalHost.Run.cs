// Program.cs's run, moved verbatim into the GoalHost at stage 65 of docs/architecture.md (its comments with it): the
// offline probes, the game started and attached, the hook, the title screen and the character selection, the game's
// provider and the bot, the probes that play the game, and the run itself, with its exit codes (0 done, 1 not started,
// 2 stopped or fled). What changed: the flags are BotOptions (bound by their old names), the run takes the host's stop
// token, the watchdogs and the trail are hosted services started by RunningBot.Started where Program.cs started them,
// and the timer's resolution and the system kept awake are Program.cs's ProcessTuning (the main thread's). The probes
// moved into D2Dotnet.Tools at stages 66 (the offline and read-only ones) and 67 (`d2dotnet run` and `re`: those that
// play the game run here, named by D2_RUN, in a GameSession over the game's provider). Stage 69 (step 21): the Bot that wired
// the library's roles by hand is gone; the run asks the provider for each.
using D2Dotnet;
using D2Dotnet.Files;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using D2Dotnet.Memory;
using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Build;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Goals;
using D2Dotnet.Automation.Navigation;
using D2Dotnet.Automation.Persistence;
using D2Dotnet.Automation.Session;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.Town;
using D2Dotnet.Automation.World;
using D2Dotnet.Extensions.DependencyInjection;
using D2Dotnet.Overlay;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

internal sealed partial class GoalHost
{
    /// <summary>The bot's run, as Program.cs ran it: its exit code.</summary>
    private async Task<int> RunAsync(CancellationToken cancellationToken)
    {

        // (Stage 64: the run is asynchronous to its top. Stage 65: the host's stop token cancels it, Ctrl+C or the host's
        // stop; the flags are the options bound from the command line by their old names.)
        var planOnly = options.Plan;
        var spendPoints = options.SpendPoints;
        var newGame = options.NewGame;
        var screenshot = options.Screenshot;
        var town = options.Town;
        var questLog = options.QuestLog;
        var recording = options.Record;
        var installPath = options.InstallPath;
        using var game = GameInstall.Open(installPath);

        // The log, the first of the process's singletons (docs/architecture.md, stage 14): what is logged before the game's
        // provider is made (the hook's installation) and after is one log, its lines the overlay's last events from here on
        // (stage 68: D2Dotnet.Overlay's EventFeed, subscribed now, the screenshots' lines left out).
        var reporter = new ActivityReporter();
        var events = new AutomationEventBus();
        var log = new ActivityLog(reporter, events, Console.Out);
        using var logs = new LoggerFactory([new ActivityLoggerProvider(log)]);
        using var overlayEvents = new D2Dotnet.Overlay.Contributors.EventFeed(events);
        var folder = new DataFolder(DataFolder.DefaultPath());
        var offsets = new GameOffsetsFileStore(folder);

        // (Stage 66 of docs/architecture.md: the offline probes D2_LAYOUT, D2_FILES, D2_COLUMNS, D2_ROWS, D2_ACTMAP, D2_LEVELMAP,
        // D2_ROOMS, D2_RAW, D2_PRESETS, D2_ACT2 and D2_TYPES are `d2dotnet data ...` and `d2dotnet map ...` of D2Dotnet.Tools,
        // and the read-only live ones D2_STATS, D2_KEYS, D2_GEAR, D2_RUNEWORDS, D2_PATH, D2_NEAR, D2_FLAGS and D2_SOCKETS are
        // `d2dotnet probe ...`, which take no lock and so run beside the bot.)

        // Two bots at once would fight over the cursor and the keys: one at a time.
        // (--plan (its input refuses every send) sends no input: it may run beside a bot.)
        using var single = new Mutex(true, @"Local\D2Dotnet.SampleBot", out var first);
        if (!first && !planOnly)
        {
            Console.Error.WriteLine("Another SampleBot is running; stop it first.");
            return 1;
        }

        // Beside a running bot (a read-only look let past the mutex) nothing is written into the game either: installing the
        // hook finds the running bot's and releases it (its aim and Shift turned off mid-play), and disposing releases it
        // again. Such a look runs like --plan: no hook, its input refuses every send, no title or character-selection keys.
        var readOnly = planOnly || !first;

        // No game running (it closed, or the computer restarted): started through the Battle.net app.
        if (!readOnly && !GameLauncher.IsRunning())
        {
            Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] The game is not running: starting it.");
            var launched = GameLauncher.Start(TimeSpan.FromMinutes(3));
            Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] The game started (process {launched}).");
        }

        using var process = GameProcess.Attach();
        var reader = new GameReader(process, game.Data, GameOffsets.LoadOrScan(process, offsets));
        using var recorder = recording ? SnapshotRecorder.Start(reader, folder, log) : null;
        if (recorder is not null)
            log.Write($"Recording what is read of the game and the input sent to {recorder.Path}.");
        foreach (var missing in reader.Offsets.Missing)
            Console.Error.WriteLine($"warning: the {missing} offset was not found in this game build; what depends on it is unavailable.");

        // The game told the bot's aim (GetCursorPos hooked in the game), so the player keeps the real mouse. Without the hook
        // the bot does not play: it never moves the mouse pointer.
        using var installed = readOnly ? null : InputHook.Install((int)process.ProcessId, logs.CreateLogger<InputHook>());
        if (installed is null && !readOnly)
        {
            Console.WriteLine("The input hook could not be installed in the game (see above), and the bot never moves the mouse pointer: stopping.");
            return 1;
        }

        var hook = installed;

        // The composition root (docs/architecture.md, section 9): the game's provider, made once the game is attached (its
        // reader and process, and the hook, exist only then). Every role is the library's (AddD2Automation, AddWindowsGameInput,
        // AddOverlay), the SampleBot's choices AddSampleBot's; each is made on its first use, the window's and the input's
        // once she is in a game. (Stage 69, step 21: the SampleBot's Bot, which wired them by hand, is gone.)
        using var provider = new ServiceCollection()
            .AddSingleton(reporter)
            .AddSingleton(events)
            .AddSingleton(log)
            .AddSingleton(overlayEvents)
            .AddSingleton(folder)
            .AddSingleton<IGameOffsetsStore>(offsets)
            .AddSingleton(game)
            .AddSingleton(game.Data)
            .AddSingleton(game.Maps)
            // The stash's stacking slots, read once from the install (stage 21: was StashPanel.LoadSlots into a static).
            .AddSingleton(StashLayout.From(game.Files))
            .AddSingleton(process)
            .AddSingleton(reader)
            .AddSingleton(sp => WindowOf(sp))
            .AddSingleton(sp => recorder is null ? InputTo(sp, sp.GetRequiredService<GameWindow>()) : new RecordedGameInput(InputTo(sp, sp.GetRequiredService<GameWindow>()), recorder))
            .AddSampleBot()
            // How units are clicked (stage 18): through memory with the hook in, else (no hook) searched for on the screen; the
            // clicks on units, the aim, the pictures, the stop key.
            .AddWindowsGameInput(hook, hook?.Memory)
            // The overlay (stage 68): the paths it draws are the walk's and the teleports'.
            .AddOverlay()
            .BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
        var clock = provider.GetRequiredService<GameClock>();

        // The game's window, as it is now.
        GameWindow WindowOf(IServiceProvider sp) => GameWindow.Of(process.ProcessId, sp.GetRequiredService<GameClock>(), sp.GetRequiredService<ILogger<GameWindow>>());

        // The input to the game: window messages, the aim told through the hook. Under --plan or beside a running bot (no
        // hook: it only reads) none, every send refused.
        // Whatever an earlier run left held down in the game is let go of first (see WindowMessageInput.LetGoOfHeld).
        // Each send moves the game state's generation on (InstrumentedGameInput, stage 16).
        IGameInput InputTo(IServiceProvider sp, GameWindow to)
        {
            var generation = sp.GetRequiredService<GameStateGeneration>();
            if (hook is null)
                return new InstrumentedGameInput(new NoInput(), generation);
            var input = new WindowMessageInput(to, hook, sp.GetRequiredService<GameClock>(), sp.GetRequiredService<IActivityReporter>(), sp.GetRequiredService<InputStats>(),
                sp.GetRequiredService<ILogger<WindowMessageInput>>());
            input.LetGoOfHeld();
            return new InstrumentedGameInput(input, generation);
        }
        // (Stage 65: the timer's resolution and the system kept awake are the ProcessTuning of Program.cs, made on the main
        // thread: the system's state is its thread's, and this run's flow goes on pool threads.)

        // Pictures of the character selection (the trail starts only in a game), for checking the steps below.
        void StartShot(string moment)
        {
            var path = Path.Combine(folder.Path, "screenshots",
                $"{DateTime.Now:yyyyMMdd-HHmmss}-{moment}.jpg");
            try
            {
                D2Dotnet.Screen.GameScreen.Capture(process.ProcessId).SaveJpeg(path, quality: 80);
                Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] Screenshot: {path}");
            }
            catch (Exception e) when (e is IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
            {
            }
        }

        // On the title screen ("Press any key to begin", a game just started): a key until the character selection.
        if (!readOnly && reader.ReadMapContext() is null && !reader.IsInCharacterSelection())
        {
            // (Stage 26: the library's GameEntry, a key a second for up to two minutes.)
            var titleWindow = WindowOf(provider);
            var title = new GameEntry(reader, InputTo(provider, titleWindow), titleWindow, clock, provider.GetRequiredService<IChosenDifficultyStore>(),
                logger: provider.GetRequiredService<ILogger<GameEntry>>());
            await title.PassTitleScreenAsync(TimeSpan.FromMinutes(2), cancellationToken: cancellationToken);
        }

        // At the character selection (a run stopped between Save and Exit and Play, or the game just started): into a game
        // first, with an offline character of this computer only (its .d2s saved here): the Online tab after a fresh
        // Battle.net sign-in had the bot start a game with an online character, the memory flag reading offline. Another
        // selection (an online character) is changed to the offline character played last; failing that, nothing starts.
        if (!readOnly && reader.ReadMapContext() is null && reader.IsInCharacterSelection())
        {
            var startWindow = WindowOf(provider);
            // (Stage 69: the library's GameEntry over this window; its failure screenshots are taken here at once, named and logged
            // as the GameScreenshots name them: no play waits on them.)
            void EntryShot(string reason)
            {
                var name = string.Concat(reason.Select(c => char.IsLetterOrDigit(c) ? c : '-')).Trim('-');
                var prefix = $"{DateTime.Now:yyyyMMdd-HHmmss}";
                var path = Path.Combine(GameScreenshots.FolderIn(folder.Path), name.Length == 0 ? $"{prefix}.jpg" : $"{prefix}-{name[..Math.Min(name.Length, 60)]}.jpg");
                // (The lines as the GameScreenshots write them: "Screenshot: path" once the picture is captured, "No screenshot saved
                // at path" when the file could not be written, "No screenshot" when the capture failed.)
                D2Dotnet.Screen.Screenshot shot;
                try
                {
                    Directory.CreateDirectory(GameScreenshots.FolderIn(folder.Path));
                    shot = D2Dotnet.Screen.GameScreen.Capture(startWindow.Handle);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                    log.Write($"No screenshot: {e.Message}");
                    return;
                }

                log.Write($"Screenshot: {path}");
                try
                {
                    shot.SaveJpeg(path, quality: 80);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    log.Write($"No screenshot saved at {path}: {e.Message}");
                }
            }

            var entry = new GameEntry(reader, InputTo(provider, startWindow), startWindow, clock, provider.GetRequiredService<IChosenDifficultyStore>(),
                EntryShot, provider.GetRequiredService<ILogger<GameEntry>>());
            if (!SavedCharacters.IsOffline(reader.ReadCharacterSelectionName()))
            {
                if (!await entry.SelectOfflineCharacterAsync(SavedCharacters.LastPlayed(), cancellationToken: cancellationToken)
                    && !await entry.SelectOfflineCharacterAsync(null, cancellationToken: cancellationToken))
                {
                    StartShot("no-offline-character-selected");
                    Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] The selected character \"{reader.ReadCharacterSelectionName()}\" is not an offline character of this computer, and no offline one could be selected: not starting a game. Choose the Offline tab and an offline character.");
                    return 1;
                }

                StartShot("offline-character-selected");
            }

            try
            {
                await entry.EnterFromCharacterSelectionAsync(cancellationToken: cancellationToken);
            }
            catch (AutomationStoppedException e)
            {
                Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] No game from the character selection: {e.Message}");
            }
        }

        if (reader.ReadMapContext() is not { } context)
        {
            // A picture of what the game shows instead (a menu, an error), for seeing why.
            var outside = Path.Combine(folder.Path, "screenshots",
                $"{DateTime.Now:yyyyMMdd-HHmmss}-not-in-a-game.jpg");
            try
            {
                D2Dotnet.Screen.GameScreen.Capture(process.ProcessId).SaveJpeg(outside, quality: 80);
                Console.WriteLine($"Screenshot: {outside}");
            }
            catch (Exception e) when (e is IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
            {
            }

            Console.WriteLine("Not in a game: start one with the character first.");
            return 1;
        }

        if (reader.IsOnline() || !SavedCharacters.IsOffline(reader.ReadMainPlayer()?.Name))
        {
            Console.WriteLine($"This bot is for offline games only (\"{reader.ReadMainPlayer()?.Name}\" has no offline save here).");
            return 1;
        }

        // (The title screen and the character selection above have a window and an input of their own each; the provider's are
        // made here, once she is in a game.)
        var window = provider.GetRequiredService<GameWindow>();
        var quests = provider.GetRequiredService<QuestRunner>();
        // The scope of the game she is in (stage 40): her class read, her profile chosen. Each new game opens its own.
        provider.GetRequiredService<CurrentGame>().OpenGameScope();
        // Every clock wait on this thread (the bot's) is a safe point of the bot's heartbeat (stage 23; the clock's
        // ClockOptions.BeatOnWait says whether it beats).
        using var safePoints = clock.BeatOn(provider.GetRequiredService<WaitHeartbeat>());
        // The hosted services that watch her start now, on this flow (stage 65; Program.cs started them here): the watchdog and
        // the heartbeat's gaps (Watchdog), the hang probe (HangProbe), the idle log (IdleMonitor, its waits this thread's) and,
        // under --trail, the screenshot trail (ProofTrailService).
        running.Started(provider);
        // (What missiles.txt gave: the ground fire she keeps out of.)
        log.Write($"missiles.txt: {game.Data.Missiles.Count} classes; ground fire: {string.Join(", ", game.Data.Missiles.Values.Where(m => m.IsGroundFire).Select(m => m.Name))}.");
        // What the bot does, where and why, over the game (a click-through window of the bot's own). Stage 68 of
        // docs/architecture.md: D2Dotnet.Overlay, its contributors on the game's provider (AddOverlay above): the panel (the
        // quest, the step and why, life and mana, gold, level, area, stats and skills at all times), her halo and the monsters
        // near her, her paths (WalkRouteSource), the act's quests and the last events; what GoalHost.Run.cs gave its Funcs
        // moved into them.
        provider.GetRequiredService<OverlayHost>().Start(window.Handle, game.Files.ReadFile("data/hd/ui/fonts/formal436bt.ttf"),
            game.Files.ReadFile("data/hd/ui/fonts/exocetblizzardot-medium.otf"));
        // (Stage 65: --trail's trail started with the watchers above, ProofTrailService.)

        // The commands (stage 67 of docs/architecture.md): `d2dotnet run ...` starts the SampleBot with the command as its
        // D2_RUN. The library's (D2Dotnet.Tools' GameCommands: goto, visit, home, chores and the scripts over the agent) run
        // in a GameSession over the game's provider: the commands at once, here, and the scripts as the run below. The read-only raw
        // probes (--walls, --ui-flags, D2_WARPS...) are `d2dotnet re ...` of the tool, run beside the bot. (Stage 69: the
        // SampleBot's own probes that sent input, `run orifice` and `re move`, `re tp`... (HostedCommands), --check-input,
        // --probe-trade and --test-character-selection, were deleted.)
        var commands = new D2Dotnet.Tools.GameCommandRunner(D2Dotnet.Tools.Commands.GameCommands.All());
        var session = D2Dotnet.Tools.GameSession.From(provider, Console.Out);
        var command = options.Run is { Length: > 0 } script ? commands.Find(script) : null;
        if (options.Run is { Length: > 0 } unknown && command is null)
        {
            Console.WriteLine(commands.NoSuchCommand(unknown));
            return 2;
        }

        if (command is ({ IsRun: false } probe, var probeArguments))
            return await probe.RunAsync(session, probeArguments, cancellationToken);

        if (questLog)
        {
            provider.GetRequiredService<QuestLogProof>().Take("quest log");
            return 0;
        }

        var screenshots = provider.GetRequiredService<IScreenshots>();
        if (screenshot)
        {
            return screenshots.Screenshot("requested") is null ? 1 : 0;
        }

        if (planOnly)
        {
            var player = reader.ReadMainPlayer()!;
            Console.WriteLine($"{player.Name} ({player.Class}, level {player.Level}) in {player.Area}; seed 0x{context.Seed:X8}, {context.Difficulty}.");
            Console.WriteLine($"  Life {(player.GetStat(StatId.MaxLife) ?? player.BaseStats.GetValue(StatId.MaxLife))}, mana {(player.GetStat(StatId.MaxMana) ?? player.BaseStats.GetValue(StatId.MaxMana))}; strength {player.BaseStats.GetValue(StatId.Strength)}, dexterity {player.BaseStats.GetValue(StatId.Dexterity)}, vitality {player.BaseStats.GetValue(StatId.Vitality)}, energy {player.BaseStats.GetValue(StatId.Energy)}; unspent {player.GetStat(StatId.StatPoints) ?? 0} stat and {player.GetStat(StatId.SkillPoints) ?? 0} skill points.");
            Console.WriteLine("  Skills: " + string.Join(", ", player.Skills.Where(s => s.Value.Level > 0).Select(s => $"{s.Key} {s.Value.Level}")));
            // (Stage 69: the run's activities, each by the quest it counts by, else its log name.)
            var asked = provider.GetRequiredService<ActivityContext>();
            foreach (var quest in quests.Activities)
                Console.WriteLine($"  {QuestRunner.IdOf(quest)}: {(quest.IsDone(asked) ? "done" : "to do")}"
                                  + (quest is IQuestActivity counted ? $" ({reader.ReadQuests().GetValueOrDefault(counted.Quest)})" : ""));
            Console.WriteLine("  Quest log (every quest with a status): " + string.Join(", ", reader.ReadQuests().Where(q => q.Value != 0).Select(q => $"{q.Key}={q.Value}")));
            Console.WriteLine(quests.Next() is { } next ? $"Next: {QuestRunner.IdOf(next)}." : "Every quest the bot knows is done.");
            Console.WriteLine($"Levelling areas for level {player.Level}: {string.Join(", ", provider.GetRequiredService<LevellingAreaSelector>().GuideAreas(player.Level).Select(a => $"{a} ({game.Data.Levels.Find(a)?.MonsterLevelIn(context.Difficulty)})"))}.");
            return 0;
        }

        Console.WriteLine($"Seed 0x{context.Seed:X8}, {context.Difficulty}. Starting in 3 seconds; the game can stay in the background and unfocused, and you keep the mouse.");

        await provider.GetRequiredService<DeathRecovery>().WaitToStartAsync(TimeSpan.FromMilliseconds(3000), cancellationToken);

        // D2_HANG=<seconds>: the bot stands that long sending and logging nothing, as a hang would, to prove the watchdog (after
        // 45 s), the hang probe (5 s without input among monsters, out of town) and the idle log still fire (stage 14's check
        // of the reporter and the input counts behind them). Debug only; she then plays on as usual.
        if (options.HangSeconds is { } hangSeconds)
        {
            reporter.Step = $"a hang provoked for {hangSeconds} s (D2_HANG)";
            clock.Sleep(TimeSpan.FromSeconds(hangSeconds), "Main");
        }

        try
        {
            if (town)
            {
                var traveler = provider.GetRequiredService<ITraveler>();
                if (provider.GetRequiredService<HeartbeatPlayer>().Player().Area != traveler.Town)
                    await traveler.TravelToAsync(traveler.Town, cancellationToken: cancellationToken);
                await provider.GetRequiredService<TownHealer>().HealInTownAsync(cancellationToken: cancellationToken);
                await provider.GetRequiredService<ITownVisits>().VisitAsync(TownVisitProfile.Full, cancellationToken: cancellationToken);
            }
            else if (newGame)
            {
                await provider.GetRequiredService<GameSessionManager>().NewGameAsync(cancellationToken: cancellationToken);
            }
            else if (spendPoints)
            {
                await provider.GetRequiredService<PointSpender>().SpendPointsAsync(cancellationToken: cancellationToken);
            }
            else if (command is ({ } run, { } runArguments))
            {
                // A script over the library's GameAgent (stage 59): D2_RUN="act 2" completes Act 2 through the goal runner, her
                // corpse first as below. (Stage 67: `d2dotnet run act 2` and the other scripts are D2Dotnet.Tools' commands;
                // AgentScript went.)
                await provider.GetRequiredService<DeathRecovery>().RecoverAtStartAsync(cancellationToken: cancellationToken);
                provider.GetRequiredService<CorpseRecovery>().RememberGear();
                var result = await run.RunAsync(session, runArguments, cancellationToken);
                if (result != 2)
                    log.Write($"D2_RUN \"{options.Run!.Replace('\n', ' ')}\": {(result == 0 ? "done" : "not done")}.");
                return result;
            }
            else
            {
                // Her corpse first, wherever an earlier run left it.
                await provider.GetRequiredService<DeathRecovery>().RecoverAtStartAsync(cancellationToken: cancellationToken);
                provider.GetRequiredService<CorpseRecovery>().RememberGear();
                await quests.RunAsync(cancellationToken: cancellationToken);
            }

            return 0;
        }
        catch (AutomationStoppedException stopped)
        {
            screenshots.Screenshot("stopped");
            screenshots.Flush();
            Console.WriteLine($"Stopped: {stopped.Message}");
            return 2;
        }
        catch (LowLifeException low)
        {
            Console.WriteLine($"Stopped: {low.Message}");
            return 2;
        }
    }
}
