// Program.cs's run, moved verbatim into the GoalHost at stage 65 of docs/architecture.md (its comments with it): the
// offline probes, the game started and attached, the hook, the title screen and the character selection, the game's
// provider and the bot, the probes that play the game, and the run itself, with its exit codes (0 done, 1 not started,
// 2 stopped or fled). What changed: the flags are BotOptions (bound by their old names), the run takes the host's stop
// token, the watchdogs and the trail are hosted services started by RunningBot.Started where Program.cs started them,
// and the timer's resolution and the system kept awake are Program.cs's ProcessTuning (the main thread's). The probes
// moved into D2Dotnet.Tools at stages 66 (the offline and read-only ones) and 67 (`d2dotnet run` and `re`: those that
// play the game run here, named by D2_RUN, in a GameSession round the bot).
using D2Dotnet;
using D2Dotnet.Files;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using D2Dotnet.Memory;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Persistence;
using D2Dotnet.Automation.World;
using D2Dotnet.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection;

internal sealed partial class GoalHost
{
    /// <summary>The bot's run, as Program.cs ran it: its exit code.</summary>
    private async Task<int> RunAsync(CancellationToken cancellationToken)
    {

        // (Stage 64: the run is asynchronous to its top. Stage 65: the host's stop token cancels it, Ctrl+C or the host's
        // stop; the flags are the options bound from the command line by their old names.)
        var planOnly = options.Plan;
        var checkInput = options.CheckInput;
        var spendPoints = options.SpendPoints;
        var probeTrade = options.ProbeTrade;
        var newGame = options.NewGame;
        var testCharacterSelection = options.TestCharacterSelection;
        var screenshot = options.Screenshot;
        var town = options.Town;
        var questLog = options.QuestLog;
        var recording = options.Record;
        var installPath = options.InstallPath;
        using var game = GameInstall.Open(installPath);

        // The composition root (docs/architecture.md, stage 14): the process singletons in one ServiceCollection. The
        // reporter, the input counts and the event bus are the instances Bot's static members forward to (BotDiagnostics), the
        // clock the one every wait goes through (BotClock, stage 15), the
        // stores those of BotStores; the game's process, reader, window and input and the bot itself join below, once the game
        // is attached and entered, and the provider is built there. AddD2Automation adds (TryAdd) only what is not registered.
        // The stash's stacking slots, read once from the install (stage 21: was StashPanel.LoadSlots into a static).
        var stashLayout = StashLayout.From(game.Files);
        var services = new ServiceCollection()
            .AddSingleton(game)
            .AddSingleton(HdLayout.Default)
            .AddSingleton(stashLayout)
            .AddSingleton(game.Data)
            .AddSingleton(game.Maps)
            .AddSingleton(BotDiagnostics.Reporter)
            .AddSingleton<IActivityReporter>(BotDiagnostics.Reporter)
            .AddSingleton(BotDiagnostics.Inputs)
            .AddSingleton(BotDiagnostics.Events)
            .AddSingleton<IAutomationEvents>(BotDiagnostics.Events)
            .AddSingleton(Generation)
            .AddSingleton(Clock)
            .AddSingleton<IGameClock>(Clock)
            .AddSingleton(Clock.Options)
            .AddSingleton(BotStores.Folder)
            .AddSingleton(BotStores.Waypoints)
            .AddSingleton(BotStores.Clicks)
            .AddSingleton(BotStores.Sockets)
            .AddSingleton(BotStores.Corpse)
            .AddSingleton(BotStores.ChosenDifficulty)
            .AddSingleton(BotStores.UiCalibration)
            .AddSingleton(BotStores.QuestProgress)
            .AddSingleton(BotStores.TooHardToLevel)
            .AddSingleton(BotStores.Offsets)
            .AddD2Automation()
            // The class profiles (stage 40): the one played chosen by the class read in the game, one scope per game.
            .AddCharacterProfiles();
        // The overlay shows each line logged but the screenshots' (Bot.Log publishes them; it called Overlay.Add before).
        using var overlayLog = BotDiagnostics.Events.Subscribe<LogWritten>(e =>
        {
            if (!e.Message.StartsWith("Screenshot:", StringComparison.Ordinal))
                Overlay.Add(e.Message);
        });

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
        var reader = new GameReader(process, game.Data, GameOffsets.LoadOrScan(process, BotStores.Offsets));
        using var recorder = recording ? SnapshotRecorder.Start(reader) : null;
        if (recorder is not null)
            Bot.Log($"Recording what is read of the game and the input sent to {recorder.Path}.");
        foreach (var missing in reader.Offsets.Missing)
            Console.Error.WriteLine($"warning: the {missing} offset was not found in this game build; what depends on it is unavailable.");

        // The game told the bot's aim (GetCursorPos hooked in the game), so the player keeps the real mouse. Without the hook
        // the bot does not play: it never moves the mouse pointer.
        using var installed = readOnly ? null : InputHook.Install((int)process.ProcessId, new BotLogger<InputHook>());
        if (installed is null && !readOnly)
        {
            Console.WriteLine("The input hook could not be installed in the game (see above), and the bot never moves the mouse pointer: stopping.");
            return 1;
        }

        var hook = installed;

        // The input to the game: window messages, the aim told through the hook. Under --plan or beside a running bot (no
        // hook: it only reads) none, every send refused.
        // Whatever an earlier run left held down in the game is let go of first (see WindowMessageInput.LetGoOfHeld).
        // Each send moves the game state's generation on (InstrumentedGameInput, stage 16).
        IGameInput InputTo(GameWindow to)
        {
            if (hook is null)
                return new InstrumentedGameInput(new NoInput(), Generation);
            var input = new WindowMessageInput(to, hook, Clock, BotDiagnostics.Reporter, BotDiagnostics.Inputs, new BotLogger<WindowMessageInput>());
            input.LetGoOfHeld();
            return new InstrumentedGameInput(input, Generation);
        }
        // (Stage 65: the timer's resolution and the system kept awake are the ProcessTuning of Program.cs, made on the main
        // thread: the system's state is its thread's, and this run's flow goes on pool threads.)

        // Pictures of the character selection (the trail starts only in a game), for checking the steps below.
        void StartShot(string moment)
        {
            var path = Path.Combine(BotFiles.Folder, "screenshots",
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

        if (testCharacterSelection && !readOnly && reader.IsInGame())
        {
            var testWindow = GameWindow.Of(process.ProcessId, Clock, new BotLogger<GameWindow>());
            var tester = new Bot(reader, game.Data, game.Maps, testWindow, InputTo(testWindow), hook: hook, stashLayout: stashLayout);
            var online = await tester.Session.LeaveForOnlineSelectionAsync(cancellationToken: cancellationToken);
            StartShot(online ? "online-character-selected" : "online-character-not-selected");
        }

        // On the title screen ("Press any key to begin", a game just started): a key until the character selection.
        if (!readOnly && reader.ReadMapContext() is null && !reader.IsInCharacterSelection())
        {
            // (Stage 26: the library's GameEntry, a key a second for up to two minutes.)
            var titleWindow = GameWindow.Of(process.ProcessId, Clock, new BotLogger<GameWindow>());
            var title = new D2Dotnet.Automation.Session.GameEntry(reader, InputTo(titleWindow), titleWindow, Clock, BotStores.ChosenDifficulty,
                logger: new BotLogger<D2Dotnet.Automation.Session.GameEntry>());
            await title.PassTitleScreenAsync(TimeSpan.FromMinutes(2), cancellationToken: cancellationToken);
        }

        // At the character selection (a run stopped between Save and Exit and Play, or the game just started): into a game
        // first, with an offline character of this computer only (its .d2s saved here): the Online tab after a fresh
        // Battle.net sign-in had the bot start a game with an online character, the memory flag reading offline. Another
        // selection (an online character) is changed to the offline character played last; failing that, nothing starts.
        if (!readOnly && reader.ReadMapContext() is null && reader.IsInCharacterSelection())
        {
            var startWindow = GameWindow.Of(process.ProcessId, Clock, new BotLogger<GameWindow>());
            var starter = new Bot(reader, game.Data, game.Maps, startWindow, InputTo(startWindow), hook: hook, stashLayout: stashLayout);
            if (!SavedCharacters.IsOffline(reader.ReadCharacterSelectionName()))
            {
                if (!await starter.Entry.SelectOfflineCharacterAsync(SavedCharacters.LastPlayed(), cancellationToken: cancellationToken)
                    && !await starter.Entry.SelectOfflineCharacterAsync(null, cancellationToken: cancellationToken))
                {
                    StartShot("no-offline-character-selected");
                    Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] The selected character \"{reader.ReadCharacterSelectionName()}\" is not an offline character of this computer, and no offline one could be selected: not starting a game. Choose the Offline tab and an offline character.");
                    return 1;
                }

                StartShot("offline-character-selected");
            }

            try
            {
                await starter.Entry.EnterFromCharacterSelectionAsync(cancellationToken: cancellationToken);
            }
            catch (BotStopped e)
            {
                Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] No game from the character selection: {e.Message}");
            }
        }

        if (reader.ReadMapContext() is not { } context)
        {
            // A picture of what the game shows instead (a menu, an error), for seeing why.
            var outside = Path.Combine(BotFiles.Folder, "screenshots",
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

        // The game's process and reader, its window and the input to it, the bot and its quests: singletons of the provider.
        // (The bots above, for the title screen and the character selection, stay their own, each with a window of its own.)
        services
            .AddSingleton(process)
            .AddSingleton(reader)
            .AddSingleton(_ => GameWindow.Of(process.ProcessId, Clock, new BotLogger<GameWindow>()))
            .AddSingleton(sp =>
            {
                IGameInput sent = InputTo(sp.GetRequiredService<GameWindow>());
                return recorder is null ? sent : new RecordedGameInput(sent, recorder);
            })
            // How units are clicked (stage 18): through memory with the hook in, else (no hook) searched for on the screen; the
            // player read as the bot reads her.
            .AddUnitTargeting(hook, hook?.Memory, sp => () => sp.GetRequiredService<Bot>().Player().Position)
            .AddSingleton<Microsoft.Extensions.Logging.ILogger<ScreenSearchTargeter>>(new BotLogger<ScreenSearchTargeter>())
            .AddSingleton(sp => new Bot(sp.GetRequiredService<GameReader>(), sp.GetRequiredService<D2Dotnet.Data.GameDatabase>(),
                sp.GetRequiredService<MapGenerator>(), sp.GetRequiredService<GameWindow>(), sp.GetRequiredService<IGameInput>(),
                sp.GetRequiredService<IUnitTargeter>(), hook, sp.GetRequiredService<StashLayout>(),
                sp.GetRequiredService<D2Dotnet.Automation.Survival.ISurvivalPolicy>(),
                sp.GetRequiredService<D2Dotnet.Automation.Survival.RetreatOptions>(),
                sp.GetRequiredService<D2Dotnet.Automation.Session.NewGameFallbackBudget>(),
                sp.GetRequiredService<D2Dotnet.Automation.Town.ArrivalOptions>(),
                sp.GetRequiredService<D2Dotnet.Automation.Movement.TeleportOptions>(),
                sp.GetRequiredService<D2Dotnet.Automation.Movement.CastTiming>(),
                sp.GetRequiredService<D2Dotnet.Automation.Characters.ICharacterProfileProvider>(),
                sp.GetRequiredService<GameScopeFactory>()))
            .AddSingleton(sp => new QuestRunner(sp.GetRequiredService<Bot>()))
            // The bot's game state and heartbeat (stage 16): the instances Bot.Player() goes through.
            .AddSingleton<IGameState>(sp => sp.GetRequiredService<Bot>().Heart.State)
            .AddSingleton<IHeartbeat>(sp => sp.GetRequiredService<Bot>().Heart.Heartbeat);
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
        var window = provider.GetRequiredService<GameWindow>();
        var bot = provider.GetRequiredService<Bot>();
        var quests = provider.GetRequiredService<QuestRunner>();
        // The scope of the game she is in (stage 40): her class read, her profile chosen. Each new game opens its own.
        bot.OpenGameScope();
        // Every clock wait on this thread (the bot's) is a safe point of the bot's heartbeat (stage 23; the clock's
        // ClockOptions.BeatOnWait says whether it beats).
        using var safePoints = Clock.BeatOn(bot.Heart.AtWaits);
        // The hosted services that watch her start now, on this flow (stage 65; Program.cs started them here): the watchdog and
        // the heartbeat's gaps (Watchdog), the hang probe (HangProbe), the idle log (IdleMonitor, its waits this thread's) and,
        // under --trail, the screenshot trail (ProofTrailService).
        running.Started(bot);
        // (What missiles.txt gave: the ground fire she keeps out of.)
        Bot.Log($"missiles.txt: {bot.Data.Missiles.Count} classes; ground fire: {string.Join(", ", bot.Data.Missiles.Values.Where(m => m.IsGroundFire).Select(m => m.Name))}.");
        // What the bot does, where and why, over the game (a click-through window of the bot's own).
        // Gold, level, area, life and mana, stats and skills, at all times.
        Overlay.Status = () =>
        {
            if (reader.ReadMainPlayer() is not { } me)
                return [];
            var gold = reader.ReadInventory();
            var stats = me.BaseStats;
            var act = game.Data.Levels.Find(me.Area)?.Act;
            // The class's own skills with points, by skill tree (skilldesc SkillPage), as "skill|page|name|level|tree" lines the
            // overlay draws as a card of its own. (Stage 42 of docs/architecture.md: the tree's name the game's for every class,
            // charstats' StrSkillTab of the page: "Fire", "Poison and Bone", "Offensive Auras".)
            var skills = me.Skills.Where(k => k.Value.Level > 0)
                .Select(k => (Skill: k.Key, k.Value.Level, Info: game.Data.Skills.Find(k.Key)))
                .Where(k => k.Info is { CharacterClass.Length: > 0 } && game.Data.SkillDescriptions.Find(k.Info.Description) is { Page: > 0 })
                .Select(k => (k.Skill, k.Level, Page: game.Data.SkillDescriptions.Find(k.Info!.Description)!.Page))
                .OrderBy(k => k.Page).ThenByDescending(k => k.Level).ThenBy(k => k.Skill.ToString())
                .Select(k => $"skill|{k.Page}|{k.Skill}|{k.Level}|{game.Data.Localization.GetSkillTreeName(me.Class, k.Page)}");
            // (Short lines, one fact each: the panel is narrow, and one long line was cut off.)
            return
            [
                $"Level {me.Level} {me.Class} · {me.Area}{(act is { } a ? $" · {a}" : "")}",
                $"{gold.Gold + gold.StashGold.Sum():N0} gold",
                $"stats|{me.GetStat(StatId.Strength) ?? 0}|{me.BaseStats.GetValue(StatId.Strength) ?? 0}|{me.GetStat(StatId.Dexterity) ?? 0}|{me.BaseStats.GetValue(StatId.Dexterity) ?? 0}"
                + $"|{me.GetStat(StatId.Vitality) ?? 0}|{me.BaseStats.GetValue(StatId.Vitality) ?? 0}|{me.GetStat(StatId.Energy) ?? 0}|{me.BaseStats.GetValue(StatId.Energy) ?? 0}"
                + $"|{me.GetStat(StatId.StatPoints) ?? 0}|{me.GetStat(StatId.SkillPoints) ?? 0}",
                $"res|{me.GetStat(StatId.FireResist) ?? 0}|{me.GetStat(StatId.ColdResist) ?? 0}|{me.GetStat(StatId.LightningResist) ?? 0}|{me.GetStat(StatId.PoisonResist) ?? 0}",
                .. skills,
            ];
        };
        // Where she stands and the monsters near her, in the client's pixels (monsters read 10 times a second at most).
        // (A side panel open moves her view: the inventory or skill tree on the right puts her left of the middle by a third
        // of the height, a panel on the left puts her right of it; both, in the middle again. Without this the halo and the
        // rings stood a third of a screen away from her while the inventory was open.)
        var menusRead = DateTime.MinValue;
        var panelShift = 0;
        (int X, int Y) InClient((int X, int Y) screen)
        {
            var (cx, cy, _, height) = window.ClientArea();
            if (DateTime.UtcNow - menusRead > TimeSpan.FromMilliseconds(100))
            {
                menusRead = DateTime.UtcNow;
                var menus = reader.ReadMenus();
                var right = menus.Inventory || menus.SkillTree;
                var left = menus.Character || menus.Stash || menus.NpcShop || menus.Cube || menus.QuestLog;
                panelShift = (left ? 1 : 0) - (right ? 1 : 0);
            }

            return (screen.X - cx + panelShift * (int)(height * 0.32), screen.Y - cy);
        }
        Overlay.Me = () => reader.ReadMainPlayer() is { } me ? InClient(window.ToScreen(me.Position, me.Position)) : null;
        var enemiesRead = DateTime.MinValue;
        IReadOnlyList<(int X, int Y)> enemiesSeen = [];
        Overlay.Enemies = () =>
        {
            if (DateTime.UtcNow - enemiesRead < TimeSpan.FromMilliseconds(100))
                return enemiesSeen;
            enemiesRead = DateTime.UtcNow;
            if (reader.ReadMainPlayer() is not { } me || me.Area.IsTown())
                return enemiesSeen = [];
            return enemiesSeen = bot.Enemies(me.Position, 30).Select(m => InClient(window.ToScreen(me.Position, m.Position))).ToList();
        };
        // The act's quests (by their names' act), done once rewarded or completed in the log; read once a second.
        var questsRead = DateTime.MinValue;
        (string Act, bool[] Done)? questsSeen = null;
        Overlay.ActQuests = () =>
        {
            if (DateTime.UtcNow - questsRead < TimeSpan.FromSeconds(1))
                return questsSeen;
            questsRead = DateTime.UtcNow;
            if (reader.ReadMainPlayer() is not { } me || game.Data.Levels.Find(me.Area)?.Act is not { } act)
                return questsSeen;
            var prefix = $"Act{(int)act + 1}";
            var states = reader.ReadQuests();
            var done = Enum.GetValues<QuestId>().Where(q => q.ToString().StartsWith(prefix))
                .Select(q => (states.GetValueOrDefault(q) & (QuestStatus.RewardGranted | QuestStatus.UpdateQuestLogCompleted)) != 0).ToArray();
            return questsSeen = ($"Act {(int)act + 1}", done);
        };
        Overlay.Vitals = () => reader.ReadMainPlayer() is { } me ? (me.LifePercent ?? 0, me.ManaPercent ?? 0) : null;
        // The path walked now (set in the last 3 s), from the step nearest her on: in the client's pixels.
        Overlay.Route = () =>
        {
            if ((bot.WalkingTo is null && DateTime.UtcNow - bot.RouteAt > TimeSpan.FromSeconds(3)) || bot.Route.Count < 2 || reader.ReadMainPlayer() is not { } me)
                return null;
            var path = bot.Route;
            var near = Enumerable.Range(0, path.Count).MinBy(i => path[i].DistanceTo(me.Position));
            var (x, y, _, _) = window.ClientArea();
            return path.Skip(near).Select(p => window.ToScreen(me.Position, p)).Select(s => (s.X - x, s.Y - y)).ToList();
        };
        // The teleport path followed now (set in the last 3 s): where she stands, then each landing, in the client's pixels.
        Overlay.Teleports = () =>
        {
            if (bot.TeleportRoute.Count < 2 || (DateTime.UtcNow - bot.TeleportRouteAt > TimeSpan.FromSeconds(3) && !(bot.WalkingTo is { } going && bot.TeleportRoute[^1].DistanceTo(going) <= 12)) || reader.ReadMainPlayer() is not { } me)
                return null;
            var (x, y, _, _) = window.ClientArea();
            return new[] { me.Position }.Concat(bot.TeleportRoute.Skip(1)).Select(p => window.ToScreen(me.Position, p)).Select(s => (s.X - x, s.Y - y)).ToList();
        };
        Overlay.Start(window.Handle, game.Files.ReadFile("data/hd/ui/fonts/formal436bt.ttf"),
            game.Files.ReadFile("data/hd/ui/fonts/exocetblizzardot-medium.otf"));
        // (Stage 65: --trail's trail started with the watchers above, ProofTrailService.)

        // The probes (stage 67 of docs/architecture.md): `d2dotnet run ...` and `d2dotnet re ...` start the SampleBot with the
        // command as its D2_RUN. The library's (D2Dotnet.Tools' GameCommands: goto, visit, home, chores and the scripts over
        // the agent) and the SampleBot's own (HostedCommands: run orifice and the raw probes that send input) run in a
        // GameSession round the bot; the old probes at once, here, as the D2_* variables ran them, and the scripts as the run
        // below. The read-only raw probes (--walls, --ui-flags, D2_WARPS...) are `d2dotnet re ...` of the tool, run beside
        // the bot; those that aimed by screen position or wrote the hover by hand (D2_HOVERCLICK, D2_CLICKWARP, D2_OPENDOOR,
        // D2_CLICKBOX, D2_SWEEP, D2_HOOK) are gone.
        var commands = new D2Dotnet.Tools.GameCommandRunner(D2Dotnet.Tools.Commands.GameCommands.All().Concat(HostedCommands.All()));
        var session = new D2Dotnet.Tools.GameSession(quests.Agent, reader, Clock, bot.Items, bot.GridHere, bot.Screenshot, Console.Out, provider);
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
            bot.ProofQuestLog("quest log");
            return 0;
        }

        if (screenshot)
        {
            return bot.Screenshot("requested") is null ? 1 : 0;
        }

        if (planOnly)
        {
            var player = reader.ReadMainPlayer()!;
            Console.WriteLine($"{player.Name} ({player.Class}, level {player.Level}) in {player.Area}; seed 0x{context.Seed:X8}, {context.Difficulty}.");
            Console.WriteLine($"  Life {(player.GetStat(StatId.MaxLife) ?? player.BaseStats.GetValue(StatId.MaxLife))}, mana {(player.GetStat(StatId.MaxMana) ?? player.BaseStats.GetValue(StatId.MaxMana))}; strength {player.BaseStats.GetValue(StatId.Strength)}, dexterity {player.BaseStats.GetValue(StatId.Dexterity)}, vitality {player.BaseStats.GetValue(StatId.Vitality)}, energy {player.BaseStats.GetValue(StatId.Energy)}; unspent {player.GetStat(StatId.StatPoints) ?? 0} stat and {player.GetStat(StatId.SkillPoints) ?? 0} skill points.");
            Console.WriteLine("  Skills: " + string.Join(", ", player.Skills.Where(s => s.Value.Level > 0).Select(s => $"{s.Key} {s.Value.Level}")));
            foreach (var quest in QuestRunner.Quests)
                Console.WriteLine($"  {quest.Id}: {(quest.IsDone(bot) ? "done" : "to do")} ({reader.ReadQuests().GetValueOrDefault(quest.Id)})");
            Console.WriteLine("  Quest log (every quest with a status): " + string.Join(", ", reader.ReadQuests().Where(q => q.Value != 0).Select(q => $"{q.Key}={q.Value}")));
            Console.WriteLine(quests.Next() is { } next ? $"Next: {next.Id}." : "Every quest the bot knows is done.");
            Console.WriteLine($"Levelling areas for level {player.Level}: {string.Join(", ", quests.GuideAreas(player.Level).Select(a => $"{a} ({game.Data.Levels.Find(a)?.MonsterLevelIn(context.Difficulty)})"))}.");
            return 0;
        }

        Console.WriteLine($"Seed 0x{context.Seed:X8}, {context.Difficulty}. Starting in 3 seconds; the game can stay in the background and unfocused, and you keep the mouse.");

        Clock.Sleep(TimeSpan.FromMilliseconds(3000), "Main");

        // D2_HANG=<seconds>: the bot stands that long sending and logging nothing, as a hang would, to prove the watchdog (after
        // 45 s), the hang probe (5 s without input among monsters, out of town) and the idle log still fire (stage 14's check
        // of the reporter and the input counts behind them). Debug only; she then plays on as usual.
        if (options.HangSeconds is { } hangSeconds)
        {
            Bot.Step = $"a hang provoked for {hangSeconds} s (D2_HANG)";
            Clock.Sleep(TimeSpan.FromSeconds(hangSeconds), "Main");
        }

        try
        {
            if (checkInput)
            {
                await InputCheck.RunAsync(bot, cancellationToken: cancellationToken);
            }
            else if (town)
            {
                var ui = bot.NewUi();
                if (bot.Player().Area != bot.Town)
                    await bot.TravelToAsync(bot.Town, cancellationToken: cancellationToken);
                await bot.HealInTownAsync(cancellationToken: cancellationToken);
                await bot.VisitTownAsync(D2Dotnet.Automation.Activities.TownVisitProfile.Full, ui, cancellationToken: cancellationToken);
            }
            else if (newGame)
            {
                await bot.Session.NewGameAsync(cancellationToken: cancellationToken);
            }
            else if (probeTrade)
            {
                await Shop.ListGoodsAsync(bot, cancellationToken: cancellationToken);
            }
            else if (spendPoints)
            {
                await CharacterBuild.SpendPointsAsync(bot, bot.NewUi(), cancellationToken: cancellationToken);
            }
            else if (command is ({ } run, { } runArguments))
            {
                // A script over the library's GameAgent (stage 59): D2_RUN="act 2" completes Act 2 through the goal runner, her
                // corpse first as below. (Stage 67: `d2dotnet run act 2` and the other scripts are D2Dotnet.Tools' commands;
                // AgentScript went.)
                await bot.Death.RecoverAtStartAsync(cancellationToken: cancellationToken);
                bot.Corpses.RememberGear();
                var result = await run.RunAsync(session, runArguments, cancellationToken);
                if (result != 2)
                    Bot.Log($"D2_RUN \"{options.Run!.Replace('\n', ' ')}\": {(result == 0 ? "done" : "not done")}.");
                return result;
            }
            else
            {
                // Her corpse first, wherever an earlier run left it.
                await bot.Death.RecoverAtStartAsync(cancellationToken: cancellationToken);
                bot.Corpses.RememberGear();
                await quests.RunAsync(cancellationToken: cancellationToken);
            }

            return 0;
        }
        catch (BotStopped stopped)
        {
            bot.Screenshot("stopped");
            bot.FlushScreenshots();
            Console.WriteLine($"Stopped: {stopped.Message}");
            return 2;
        }
        catch (LowLife low)
        {
            Console.WriteLine($"Stopped: {low.Message}");
            return 2;
        }
    }
}
