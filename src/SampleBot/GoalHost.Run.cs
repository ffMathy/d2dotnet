// Program.cs's run, moved verbatim into the GoalHost at stage 65 of docs/architecture.md (its comments with it): the
// offline probes, the game started and attached, the hook, the title screen and the character selection, the game's
// provider and the bot, the read-only and input probes, and the run itself, with its exit codes (0 done, 1 not started,
// 2 stopped or fled). What changed: the flags are BotOptions (bound by their old names), the run takes the host's stop
// token, the watchdogs and the trail are hosted services started by RunningBot.Started where Program.cs started them,
// and the timer's resolution and the system kept awake are Program.cs's ProcessTuning (the main thread's). The probes
// move into D2Dotnet.Tools at stages 66 and 67.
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
        var walls = options.Walls;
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

        if (Environment.GetEnvironmentVariable("D2_LAYOUT") is { Length: > 0 } layoutName)
        {
            // Prints the game's UI layout files whose name holds the text (data/global/ui/layouts), to find where a button is.
            foreach (var file in game.Files.EnumerateFiles("data/global/ui/layouts").Where(f => f.Contains(layoutName, StringComparison.OrdinalIgnoreCase)))
                Console.WriteLine($"==== {file}\n{System.Text.Encoding.UTF8.GetString(game.Files.ReadFile(file)!)}");
            return 0;
        }

        if (Environment.GetEnvironmentVariable("D2_FILES") is { Length: > 0 } folder)
        {
            // Lists the game's files under a folder (data/hd/ui/fonts...).
            foreach (var file in game.Files.EnumerateFiles(folder))
                Console.WriteLine(file);
            return 0;
        }

        if (Environment.GetEnvironmentVariable("D2_COLUMNS") is { Length: > 0 } tableName)
        {
            Console.WriteLine(string.Join(", ", game.Data.GetRequiredTable(tableName).Columns));
            return 0;
        }

        if (Environment.GetEnvironmentVariable("D2_ROWS") is { Length: > 0 } rowsSpec)
        {
            // "table:col1,col2,...": those columns of every row (rows whose second and later columns are all empty skipped).
            var parts = rowsSpec.Split(':');
            var columns = parts[1].Split(',');
            foreach (var row in game.Data.GetRequiredTable(parts[0]).Rows)
            {
                var values = columns.Select(c => row[c]).ToArray();
                if (values.Skip(1).Any(v => v.Length > 0 && v != "0"))
                    Console.WriteLine(string.Join("	", values));
            }

            return 0;
        }

        if (Environment.GetEnvironmentVariable("D2_ACTMAP") is { Length: > 0 } actMapSpec)
        {
            // "Act3:3C4CF825:Nightmare": every generated level of the act, its bounds and exits (where the map joins levels).
            var parts = actMapSpec.Split(':');
            var generated = game.Maps.Generate(Convert.ToUInt32(parts[1], 16), Enum.Parse<Difficulty>(parts[2]), Enum.Parse<ActId>(parts[0]));
            foreach (var level in generated.Levels)
                Console.WriteLine($"{level.Id}: {level.Bounds}; exits {string.Join(", ", level.Exits.Select(e => $"{e.Kind} to {e.Destination} at {level.ToWorld(e.Position)}"))}");
            return 0;
        }

        if (Environment.GetEnvironmentVariable("D2_LEVELMAP") is { Length: > 0 } levelMapSpec)
        {
            // "Act3:3C4CF825:Nightmare:GreatMarsh:x1,y1:x2,y2": a path search between two world points on the generated level,
            // and the level drawn a tile to a character (. some subtile walkable, # none, A and B the points).
            var parts = levelMapSpec.Split(':');
            var generated = game.Maps.Generate(Convert.ToUInt32(parts[1], 16), Enum.Parse<Difficulty>(parts[2]), Enum.Parse<ActId>(parts[0]));
            var lvl = generated[Enum.Parse<AreaId>(parts[3])];
            Point Pt(string t) => new(int.Parse(t.Split(',')[0]), int.Parse(t.Split(',')[1]));
            var (a, b) = (Pt(parts[4]), Pt(parts[5]));
            var g = new MapGrid(lvl);
            var found = g.FindPath(a, b);
            // What each point reaches on foot (subtile steps, diagonals only past two open sides, as FindPath walks).
            HashSet<Point> Reach(Point start)
            {
                var seen = new HashSet<Point> { start };
                var queue = new Queue<Point>([start]);
                while (queue.Count > 0)
                {
                    var c = queue.Dequeue();
                    for (var dy = -1; dy <= 1; dy++)
                        for (var dx = -1; dx <= 1; dx++)
                        {
                            var n = new Point(c.X + dx, c.Y + dy);
                            if ((dx, dy) == (0, 0) || !g.IsWalkable(n) || (dx != 0 && dy != 0 && (!g.IsWalkable(new Point(c.X + dx, c.Y)) || !g.IsWalkable(new Point(c.X, c.Y + dy)))))
                                continue;
                            if (seen.Add(n))
                                queue.Enqueue(n);
                        }
                }
                return seen;
            }
            var (fromA, fromB) = (Reach(a), Reach(b));
            Console.WriteLine($"{lvl.Id} {lvl.Bounds} origin {lvl.Origin}: A {a} walkable {g.IsWalkable(a)}, B {b} walkable {g.IsWalkable(b)}; path {(found is null ? "none" : found.Count + " steps")}");
            for (var ty = lvl.Bounds.Top; ty < lvl.Bounds.Bottom; ty++)
            {
                var row = new System.Text.StringBuilder();
                for (var tx = lvl.Bounds.Left; tx < lvl.Bounds.Right; tx++)
                {
                    var cells = Enumerable.Range(0, 25).Select(i => new Point(tx * 5 + i % 5, ty * 5 + i / 5)).ToList();
                    var open = cells.Any(g.IsWalkable);
                    row.Append(a.X / 5 == tx && a.Y / 5 == ty ? 'A' : b.X / 5 == tx && b.Y / 5 == ty ? 'B'
                        : cells.Any(fromA.Contains) ? 'a' : cells.Any(fromB.Contains) ? 'b' : open ? '.' : '#');
                }
                Console.WriteLine($"{ty * 5,5} {row}");
            }
            return 0;
        }

        if (Environment.GetEnvironmentVariable("D2_ROOMS") is { Length: > 0 } roomsArea)
        {
            // The generated rooms of an area (seed 0x3CF40E7A unless D2_SEED): bounds, type, preset type, picked file.
            var area = Enum.Parse<AreaId>(roomsArea);
            var seed = Convert.ToUInt32(Environment.GetEnvironmentVariable("D2_SEED") ?? "3CF40E7A", 16);
            var level = game.Maps.Generate(seed, Difficulty.Normal, area.GetAct()).Find(area)!;
            Console.WriteLine($"{area}: {level.Bounds}, origin {level.Origin}");
            foreach (var r in level.Rooms)
                Console.WriteLine($"  tile {r.Bounds.X},{r.Bounds.Y} {r.Bounds.Width}x{r.Bounds.Height} type {r.Type} lvlprest {r.LevelPreset} file {r.MapFile}");
            return 0;
        }

        if (Environment.GetEnvironmentVariable("D2_RAW") is { Length: > 0 } rawSpec)
        {
            // The raw collision flags (hex) of an area's map over world subtiles "Area:x1,y1,x2,y2" (seed 0x3CF40E7A unless
            // D2_SEED), and the room each row's first cell is in.
            var parts = rawSpec.Split(':');
            var rawArea = Enum.Parse<AreaId>(parts[0]);
            var c = parts[1].Split(',').Select(int.Parse).ToArray();
            var seed = Convert.ToUInt32(Environment.GetEnvironmentVariable("D2_SEED") ?? "3CF40E7A", 16);
            var level = game.Maps.Generate(seed, Difficulty.Normal, rawArea.GetAct()).Find(rawArea)!;
            Console.WriteLine($"{rawArea}: {level.Bounds}, collision {level.Collision}");
            Console.Write("      ");
            for (var x = c[0]; x <= c[2]; x++)
                Console.Write($"{x % 100,5}");
            Console.WriteLine();
            for (var y = c[1]; y <= c[3]; y++)
            {
                Console.Write($"{y,6}");
                for (var x = c[0]; x <= c[2]; x++)
                {
                    var local = level.ToLocal(new Point(x, y));
                    Console.Write(level.Collision!.Contains(local.X, local.Y) ? $" {level.Collision[local]:X4}" : "    -");
                }
                Console.WriteLine();
            }
            return 0;
        }

        if (Environment.GetEnvironmentVariable("D2_PRESETS") is { Length: > 0 } presetsArea)
        {
            // The object and monster presets the map places in an area of the character's act (seed 0x3CF40E7A unless D2_SEED).
            var area = Enum.Parse<AreaId>(presetsArea);
            var seed = Convert.ToUInt32(Environment.GetEnvironmentVariable("D2_SEED") ?? "3CF40E7A", 16);
            var act = game.Maps.Generate(seed, Difficulty.Normal, area.GetAct());
            var level = act.Find(area);
            Console.WriteLine(level is null ? $"{area}: not generated" : $"{area}: {level.Presets.Count} presets");
            foreach (var p in level?.Presets ?? [])
                Console.WriteLine($"  {p.Kind} {p.ClassId} {(p.Kind == D2Dotnet.Maps.PresetKind.Object ? ((ObjectId)p.ClassId).ToString() : "")} at {p.Position}");
            return 0;
        }

        if (Environment.GetEnvironmentVariable("D2_ACT2") is { Length: > 0 } act2Seed)
        {
            // The Act 2 map of the seed (hex): the routes from Lut Gholein to the quest levels, the quest objects' places, the
            // true tomb.
            var act2 = game.Maps.Generate(Convert.ToUInt32(act2Seed, 16), Difficulty.Normal, ActId.Act2);
            foreach (var to in new[] { AreaId.SewersLevel3Act2, AreaId.HallsOfTheDeadLevel3, AreaId.MaggotLairLevel3, AreaId.ClawViperTempleLevel2, AreaId.PalaceCellarLevel3, AreaId.ArcaneSanctuary, AreaId.CanyonOfTheMagi })
                Console.WriteLine($"{to}: {(act2.FindRoute(AreaId.LutGholein, to) is { } r ? string.Join(" > ", r.Select(st => st.To.Id)) : "no route")}");
            foreach (var (area, obj) in new[] { (AreaId.HallsOfTheDeadLevel3, ObjectId.HoradricCubeChest), (AreaId.MaggotLairLevel3, ObjectId.StaffOfKingsChest), (AreaId.ClawViperTempleLevel2, ObjectId.TaintedSunAltar), (AreaId.PalaceCellarLevel3, ObjectId.ArcaneSanctuaryPortal), (AreaId.ArcaneSanctuary, ObjectId.YetAnotherTome) })
                Console.WriteLine($"{obj} in {area}: {(act2.Find(area)?.Presets.Any(p => p.Kind == D2Dotnet.Maps.PresetKind.Object && p.ClassId == (int)obj) == true ? "placed" : "missing")}");
            for (var t = AreaId.TalRashasTomb1; t <= AreaId.TalRashasTomb7; t++)
                Console.WriteLine($"{t}: orifice {act2.Find(t)?.Presets.Any(p => p.Kind == D2Dotnet.Maps.PresetKind.Object && p.ClassId == (int)ObjectId.HoradricOrifice)}, route from the canyon {(act2.FindRoute(AreaId.CanyonOfTheMagi, t)?.Count.ToString() ?? "none")}");
            return 0;
        }

        if (Environment.GetEnvironmentVariable("D2_TYPES") == "1")
        {
            Console.WriteLine(string.Join(", ", game.Data.ItemTypes.Where(t => t.Class.Length > 0).Select(t => $"{t.Code}={t.Class}")));
            return 0;
        }

        // Two bots at once would fight over the cursor and the keys: one at a time.
        // (A read-only look, D2_STATS or --plan (its input refuses every send), sends no input: it may run beside a bot.)
        using var single = new Mutex(true, @"Local\D2Dotnet.SampleBot", out var first);
        if (!first && !planOnly && Environment.GetEnvironmentVariable("D2_STATS") != "1" && Environment.GetEnvironmentVariable("D2_KEYS") != "1"
            && Environment.GetEnvironmentVariable("D2_GEAR") != "1" && Environment.GetEnvironmentVariable("D2_RUNEWORDS") != "1"
            && Environment.GetEnvironmentVariable("D2_PATH") is not { Length: > 0 } && Environment.GetEnvironmentVariable("D2_NEAR") != "1"
            && Environment.GetEnvironmentVariable("D2_FLAGS") != "1" && Environment.GetEnvironmentVariable("D2_SOCKETS") != "1")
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

        if (walls)
        {
            // The collision flags around the player, a character per subtile (hex of the low nibble, '.' for 0, ' ' uncovered;
            // '@' the player, 'm' monsters), the counts of each flag value in the level, and a screenshot to compare with.
            var player = reader.ReadMainPlayer()!;
            var level = bot.Act[player.Area];
            var map = level.Collision!;
            var local = level.ToLocal(player.Position);
            var monsters = reader.ReadMonsters().Where(m => m.IsEnemy).Select(m => level.ToLocal(m.Position)).ToHashSet();
            Console.WriteLine($"{player.Area} at {player.Position} (local {local}); flag values in the level:");
            foreach (var group in map.Cells.ToArray().GroupBy(c => c).OrderBy(g => g.Key))
                Console.WriteLine($"  0x{group.Key:X4}: {group.Count()}");
            for (var y = local.Y - 25; y <= local.Y + 25; y++)
            {
                var line = new System.Text.StringBuilder();
                for (var x = local.X - 40; x <= local.X + 40; x++)
                {
                    var p = new Point(x, y);
                    line.Append(p == local ? '@' : monsters.Contains(p) ? 'm'
                        : x < 0 || y < 0 || x >= map.Width || y >= map.Height || map[x, y] == CollisionMap.Uncovered ? ' '
                        : map[x, y] == 0 ? '.' : "0123456789ABCDEF"[map[x, y] & 0xF]);
                }

                Console.WriteLine(line);
            }

            bot.Screenshot("walls");
            return 0;
        }

        if (Environment.GetEnvironmentVariable("D2_STATS") == "1")
        {
            // The main player's stat lists as read (base and full), and her states, to check the reading against the game.
            var me = reader.ReadMainPlayer()!;
            Console.WriteLine("base: " + string.Join(", ", me.BaseStats.Select(s => $"{s.Id}{(s.Layer > 0 ? $"[{s.Layer}]" : "")}={s.Value}")));
            Console.WriteLine("full: " + string.Join(", ", me.Stats.Select(s => $"{s.Id}{(s.Layer > 0 ? $"[{s.Layer}]" : "")}={s.Value}")));
            Console.WriteLine("states: " + string.Join(", ", me.States));
            // The game's collision round her: how often each flag bit is set in the loaded rooms, and the flags 12 round her.
            var collisions = reader.ReadRoomCollisions();
            Console.WriteLine("collision bits: " + string.Join(", ", Enumerable.Range(0, 16)
                .Select(b => (Bit: 1 << b, Count: collisions.Sum(r => r.Cells.Count(c => c != 0xFFFF && (c & (1 << b)) != 0))))
                .Where(t => t.Count > 0).Select(t => $"0x{t.Bit:X}={t.Count}")));
            var flagGrid = new MapGrid(bot.Act[me.Area]);
            foreach (var room in collisions)
                flagGrid.Overlay(room.Bounds, room.Cells);
            for (var dy = -12; dy <= 12; dy++)
                Console.WriteLine(string.Join(" ", Enumerable.Range(-12, 25).Select(dx => new Point(me.Position.X + dx, me.Position.Y + dy))
                    .Select(p => p == me.Position ? "  @@" : flagGrid.LiveFlags(p) is { } f ? f.ToString("X4") : "   ?")));
            Console.WriteLine("objects: " + string.Join(", ", reader.ReadObjects().Where(o => Math.Abs(o.Position.X - me.Position.X) <= 12 && Math.Abs(o.Position.Y - me.Position.Y) <= 12)
                .Select(o => $"{o.Class} at {o.Position.X - me.Position.X},{o.Position.Y - me.Position.Y} mode {o.Mode}")));
            foreach (var item in reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Equipped))
                Console.WriteLine($"{item.Quality} {item.Class}: " + string.Join(", ", item.Stats.Select(s => $"{s.Id}={s.Value}")));
            // Every (pointer, count) pair in the unit's stat block that reads as a stat list: where the full list sits.
            var statsEx = process.ReadPointer(unchecked(me.Address + 0x88));
            for (nuint offset = 0; offset < 0x200; offset += 8)
            {
                var list = process.ReadPointer(unchecked(statsEx + offset));
                var count = process.ReadUInt64(unchecked(statsEx + offset + 8));
                if (list == 0 || count is 0 or > 511)
                    continue;
                try
                {
                    var bytes = process.ReadBytes(list, (int)count * 8);
                    var ids = Enumerable.Range(0, (int)count).Select(i => (StatId)BitConverter.ToInt16(bytes, i * 8 + 2)).ToList();
                    if (ids.All(id => Enum.IsDefined(id)))
                        Console.WriteLine($"+0x{offset:X}: {count} stats: " + string.Join(", ", Enumerable.Range(0, (int)count)
                            .Select(i => $"{(StatId)BitConverter.ToInt16(bytes, i * 8 + 2)}={BitConverter.ToInt32(bytes, i * 8 + 4)}")));
                }
                catch (Exception error) when (error is not D2Dotnet.Automation.World.AutomationInterruptedException)
                {
                    // not readable: not a list
                }
            }
            return 0;
        }

        if (Environment.GetEnvironmentVariable("D2_KEYS") == "1")
        {
            // The skill hotkey slots as read (skill and key), and the raw skill blob's first words, to check the reading.
            var bindings = reader.ReadKeyBindings();
            for (var i = 0; i < bindings.Skills.Count; i++)
                Console.WriteLine($"slot {i + 1}: {bindings.Skills[i].Skill} key {Bot.KeyOf(bindings.Skills[i].Keys)?.ToString() ?? "-"}");
            var raw = process.ReadBytes(unchecked(process.ModuleBaseAddress + (nuint)0x1E12330), 0x1c * 17);
            for (var i = 0; i < 17; i++)
                Console.WriteLine($"raw {i}: {Convert.ToHexString(raw, i * 0x1c, 0x1c)}");
            return 0;
        }

        if (options.UiFlags || Environment.GetEnvironmentVariable("D2_UI_FLAGS") == "1")
        {
            // The non-zero bytes of the panel flags (from 0x14 before the UI offset), to find a panel's flag: open it, run this,
            // close it, run it again.
            var flags = process.ReadBytes(unchecked(process.ModuleBaseAddress + reader.Offsets.UI - 0x14), 0x40);
            Console.WriteLine(string.Join(" ", flags.Select((b, i) => (b, i)).Where(x => x.b != 0).Select(x => $"0x{x.i:X2}={x.b}")));
            return 0;
        }

        if (Environment.GetEnvironmentVariable("D2_MOVE") is { Length: > 0 } moveSpec)
        {
            // Force-moves to each "x,y" in turn ("x,y;x,y"), printing where she ends up, and a screenshot after.
            foreach (var spec in moveSpec.Split(';'))
            {
                var c = spec.Split(',').Select(int.Parse).ToArray();
                var target = new Point(c[0], c[1]);
                var reached = Environment.GetEnvironmentVariable("D2_TELE") == "1" ? await bot.TeleportToAsync(target, cancellationToken: cancellationToken) : await bot.MoveToAsync(target, cancellationToken: cancellationToken);
                Clock.Sleep(TimeSpan.FromMilliseconds(600), "Main");
                Console.WriteLine($"to {target}: at {reader.ReadMainPlayer()!.Position} (reached {reached})");
            }

            bot.Screenshot("D2_MOVE");
            return 0;
        }

        if (Environment.GetEnvironmentVariable("D2_TELERANGE") == "1")
        {
            // How far one Teleport reaches in each direction on screen: casts aimed at points further and further out (on
            // screen and past its edges), each followed by one the opposite way, printing where she lands.
            var directions = new (string Name, double X, double Y)[]
                { ("up", 0, -1), ("down", 0, 1), ("left", -1, 0), ("right", 1, 0), ("up-left", -0.7071, -0.7071), ("down-right", 0.7071, 0.7071), ("up-right", 0.7071, -0.7071), ("down-left", -0.7071, 0.7071) };
            foreach (var pixels in (Environment.GetEnvironmentVariable("D2_TELEPX") ?? "250,330,420,520,650").Split(',').Select(int.Parse))
                foreach (var (name, sx, sy) in directions.Where(d => Environment.GetEnvironmentVariable("D2_TELEDIR") is not { Length: > 0 } only || only.Split(',').Contains(d.Name)))
                {
                    var me = reader.ReadMainPlayer()!;
                    while (!bot.CanCast(me, SkillId.Teleport) || (me.ManaPercent ?? 0) < 12)
                    {
                        Clock.Sleep(TimeSpan.FromMilliseconds(500), "Main");
                        me = reader.ReadMainPlayer()!;
                    }
                    // Reference pixels (720 high) to subtiles: across is (dx - dy) * 19.8, down (dx + dy) * 9.9.
                    var (a, b) = (sx * pixels / 19.8, sy * pixels / 9.9);
                    var target = new Point(me.Position.X + (int)Math.Round((a + b) / 2), me.Position.Y + (int)Math.Round((b - a) / 2));
                    var walkableThere = bot.GridHere().IsWalkable(target);
                    var moved = await bot.TeleportToAsync(target, quick: true, raw: true, cancellationToken: cancellationToken);
                    Clock.Sleep(TimeSpan.FromMilliseconds(300), "Main");
                    var at = reader.ReadMainPlayer()!.Position;
                    Console.WriteLine($"{pixels}px {name}: aimed {Math.Sqrt((target.X - me.Position.X) * (target.X - me.Position.X) + (target.Y - me.Position.Y) * (target.Y - me.Position.Y)):F1} at {target} "
                        + $"(walkable {walkableThere}, screen {window.ToScreen(me.Position, target)}, clickable {window.IsClickable(window.ToScreen(me.Position, target))}), moved {moved}, "
                        + $"landed {Math.Sqrt((at.X - me.Position.X) * (at.X - me.Position.X) + (at.Y - me.Position.Y) * (at.Y - me.Position.Y)):F1} off, {Math.Sqrt((at.X - target.X) * (at.X - target.X) + (at.Y - target.Y) * (at.Y - target.Y)):F1} from the aim");
                    if (moved)
                        await bot.TeleportToAsync(me.Position, quick: true, cancellationToken: cancellationToken);
                }

            Console.WriteLine($"window {window.ClientArea()}");
            return 0;
        }

        if (Environment.GetEnvironmentVariable("D2_NEAR") == "1")
        {
            // The monsters and objects within 30 of the player (class, place, mode, selectable), and the walkable map round her (# wall).
            var me = reader.ReadMainPlayer()!;
            Console.WriteLine($"{me.Area} at {me.Position}");
            foreach (var m in reader.ReadMonsters().OrderBy(m => me.Position.DistanceTo(m.Position)))
                Console.WriteLine($"  monster {m.Class} ({(int)m.Class}) id {m.Id.Value} at {m.Position}, {me.Position.DistanceTo(m.Position):F0} away, type {m.Type}, enemy {m.IsEnemy}"
                                  + (m.IsMercenary ? $", MERCENARY life {m.GetStat(StatId.Life)} max {m.GetStat(StatId.MaxLife)} ({m.LifePercent}%), stats: {string.Join(" ", m.Stats.Select(st => $"{st.Id}={st.Value}"))}" : ""));
            if (Environment.GetEnvironmentVariable("D2_SCAN") is { Length: > 0 } scanTables)
            {
                var next = Environment.GetEnvironmentVariable("D2_SCANNEXT") is { Length: > 0 } scanNext
                    ? Convert.ToInt32(scanNext, 16)
                    : GameReader.DefaultScanNext;
                foreach (var g in reader.ScanUnitTables(int.Parse(scanTables), next).GroupBy(u => (u.Table, u.Type)))
                    Console.WriteLine($"  table {g.Key.Table}: {g.Count()} units of type {g.Key.Type}, buckets {g.Min(u => u.Bucket)}-{g.Max(u => u.Bucket)}"
                                      + (g.Key.Type == 1 ? $": classes {string.Join(" ", g.Select(u => u.Class).Distinct().Order())}" : ""));
            }

            foreach (var (unitClass, mode, at) in reader.ReadMonsterUnits().OrderBy(u => me.Position.DistanceTo(u.Position)))
                Console.WriteLine($"  unit class {unitClass} ({(MonsterId)unitClass}) mode {mode} at {at}, {me.Position.DistanceTo(at):F0} away");
            foreach (var o in reader.ReadObjects().Where(o => me.Position.DistanceTo(o.Position) <= 30).OrderBy(o => me.Position.DistanceTo(o.Position)))
                Console.WriteLine($"  {o.Class} ({(int)o.Class}) at {o.Position}, {me.Position.DistanceTo(o.Position):F0} away, mode {o.Mode}, selectable {o.IsSelectable}, door {o.IsDoor}");
            var grid = bot.GridHere();
            for (var y = me.Position.Y - 20; y <= me.Position.Y + 50; y += 2)
            {
                var row = new System.Text.StringBuilder();
                for (var x = me.Position.X - 30; x <= me.Position.X + 30; x++)
                    row.Append(x == me.Position.X && Math.Abs(y - me.Position.Y) < 2 ? '@' : grid.IsWalkable(new Point(x, y)) ? '.' : '#');
                Console.WriteLine($"{y,6} {row}");
            }
            return 0;
        }

        if (Environment.GetEnvironmentVariable("D2_PATH") is { Length: > 0 } pathTo)
        {
            // Times a path search from the player to "x,y" (world subtiles) on the player's level.
            var parts = pathTo.Split(',');
            var to = new Point(int.Parse(parts[0]), int.Parse(parts[1]));
            var me = reader.ReadMainPlayer()!;
            var grid = bot.GridHere();
            var level = bot.Act[me.Area];
            Console.WriteLine($"{me.Area} {level.Bounds} from {me.Position} (walkable {grid.IsWalkable(me.Position)}) to {to} (walkable {grid.IsWalkable(to)}, level {grid.LevelAt(to)?.Id})");
            // D2_BLOCKROW="x1,x2,y": that row (and the next) made a wall first.
            if (Environment.GetEnvironmentVariable("D2_BLOCKROW") is { Length: > 0 } rowSpec)
            {
                var r = rowSpec.Split(',').Select(int.Parse).ToArray();
                for (var x = r[0]; x <= r[1]; x++)
                {
                    grid.Block(new Point(x, r[2]));
                    grid.Block(new Point(x, r[2] + 1));
                }
            }

            var watch = System.Diagnostics.Stopwatch.StartNew();
            var path = grid.FindPath(me.Position, to);
            if (path is not null && Environment.GetEnvironmentVariable("D2_BLOCKROW") is not null)
                Console.WriteLine(string.Join(" ", path.Where((_, i) => i % 15 == 0).Select(p => $"{p.X},{p.Y}")));
            Console.WriteLine($"FindPath: {(path is null ? "none" : path.Count + " steps")} in {watch.ElapsedMilliseconds} ms{(path is { Count: > 0 } ? $", ending at {path[^1]}" : "")}");
            // The walkable map round the target (# blocked, . open, X the target), and the game's flags there.
            for (var y = to.Y - 8; y <= to.Y + 8; y++)
                Console.WriteLine(string.Concat(Enumerable.Range(to.X - 12, 25).Select(x => x == to.X && y == to.Y ? 'X' : grid.IsWalkable(new Point(x, y)) ? '.' : '#'))
                                  + "   " + string.Join(" ", Enumerable.Range(to.X - 3, 7).Select(x => grid.LiveFlags(new Point(x, y))?.ToString("X") ?? "-")));
            foreach (var o in reader.ReadObjects().Where(o => o.Position.DistanceTo(to) <= 12))
                Console.WriteLine($"  object {o.Class} at {o.Position}");
            return 0;
        }

        if (Environment.GetEnvironmentVariable("D2_HOOK") == "1")
        {
            // Whether the game calls the hooked functions, and where it then aims: the cursor told at an NPC, is it hovered?
            var before = hook?.Calls() ?? default;
            Clock.Sleep(TimeSpan.FromMilliseconds(1000), "Main");
            if (hook is not null)
                Console.WriteLine($"Calls in a second: {hook.Calls().Cursor - before.Cursor} GetCursorPos, {hook.Calls().KeyState - before.KeyState} GetKeyState, {hook.Calls().AsyncKeyState - before.AsyncKeyState} GetAsyncKeyState, {hook.Calls().CursorInfo - before.CursorInfo} GetCursorInfo, {hook.Calls().MessagePos - before.MessagePos} GetMessagePos, {hook.Calls().KeyboardState - before.KeyboardState} GetKeyboardState, {hook.Calls().RawInput - before.RawInput} GetRawInputData.");
            var me = reader.ReadMainPlayer()!;
            Console.WriteLine($"Player at {me.Position}, client area {bot.Window.ClientArea()}.");
            foreach (var height in new[] { 20, 40, 60 })
            {
                var self = bot.Window.ToScreen(me.Position, me.Position, height);
                var hovered = bot.Input.Peek(self, reader.ReadHover);
                Console.WriteLine($"  herself at screen {self} (height {height}): hovered {hovered?.Type} {hovered?.Id.Value} (her id {me.Id.Value})");
            }

            foreach (var npc in reader.ReadMonsters().Where(m => !m.IsEnemy).OrderBy(m => me.Position.DistanceTo(m.Position)).Take(4))
            {
                var at = bot.Window.ToScreen(me.Position, npc.Position, 40);
                var seen = bot.Input.Peek(at, reader.ReadHover);
                Console.WriteLine($"  {npc.Class} at {npc.Position}, screen {at}: hovered {seen?.Type} {seen?.Id.Value} (its id {npc.Id.Value})");
            }

            return 0;
        }

        if (Environment.GetEnvironmentVariable("D2_CLICKWARP") == "1")
        {
            // Finds the warps on screen and clicks the first, then says where the player is 6 seconds later.
            var me = reader.ReadMainPlayer()!;
            var (cx, cy, cw, ch) = bot.Window.ClientArea();
            for (var y = cy + 30; y < cy + ch * 88 / 100; y += 40)
            {
                for (var x = cx + 30; x < cx + cw - 30; x += 40)
                {
                    if (bot.Input.Peek((x, y), reader.ReadHover) is not { Type: UnitType.Tile } hover)
                        continue;
                    Console.WriteLine($"Warp tile {hover.Id.Value} at screen ({x}, {y}); clicking it from {me.Position} in {me.Area}.");
                    bot.Input.AimAt((x, y));
                    bot.Input.LeftClick();
                    Clock.Sleep(TimeSpan.FromMilliseconds(6000), "Main");
                    var now = reader.ReadMainPlayer()!;
                    Console.WriteLine($"Now at {now.Position} in {now.Area}.");
                    bot.Screenshot("clickwarp");
                    return 0;
                }
            }

            Console.WriteLine("No warp on screen.");
            return 0;
        }

        if (Environment.GetEnvironmentVariable("D2_TP") == "1")
        {
            // Opens a town portal and steps through it (the bot's own TownPortalHome), timed.
            var started = DateTime.UtcNow;
            Console.WriteLine($"From {reader.ReadMainPlayer()!.Area}: home {await bot.TownPortalHomeAsync("a test of the town portal", cancellationToken: cancellationToken)} after {(DateTime.UtcNow - started).TotalSeconds:F1} s.");
            bot.FlushScreenshots();
            return 0;
        }

        if (Environment.GetEnvironmentVariable("D2_TRAPDOOR") == "1")
        {
            // Clicks the nearest warp-opening object (an opened trap door) through the game's memory, and says where she is.
            var me = reader.ReadMainPlayer()!;
            foreach (var o in reader.ReadObjects().Where(o => o.Position.DistanceTo(me.Position) < 20))
                Console.WriteLine($"  object {o.Class} {o.Id.Value} at {o.Position}, mode {o.Mode}, interact {o.InteractType}");
            var door = reader.ReadObjects().Where(o => o.OpensWarp).MinBy(o => o.Position.DistanceTo(me.Position))!;
            await bot.Clicks.InteractAsync(UnitType.Object, door.Id, door.Position, cancellationToken: cancellationToken);
            Clock.Sleep(TimeSpan.FromMilliseconds(5000), "Main");
            Console.WriteLine($"Now in {reader.ReadMainPlayer()!.Area} at {reader.ReadMainPlayer()!.Position}.");
            return 0;
        }

        if (Environment.GetEnvironmentVariable("D2_ENTER") is { Length: > 0 } enterName)
        {
            // Enters the level's exit to the named area (the bot's own EnterWarp), and says where the player is after.
            var destination = Enum.Parse<AreaId>(enterName);
            var me = reader.ReadMainPlayer()!;
            var level = bot.Act[me.Area];
            var exit = level.Exits.First(e => e.Destination == destination);
            if (Environment.GetEnvironmentVariable("D2_STEP") is { Length: > 0 } stepSpec)
            {
                var d = stepSpec.Split(',').Select(int.Parse).ToArray();
                await bot.MoveToAsync(new Point(me.Position.X + d[0], me.Position.Y + d[1]), cancellationToken: cancellationToken);
                Console.WriteLine($"Stepped from {me.Position} to {reader.ReadMainPlayer()!.Position}.");
            }

            await bot.EnterWarpAsync(level.ToWorld(exit.Position), destination, cancellationToken: cancellationToken);
            Console.WriteLine($"Now in {reader.ReadMainPlayer()!.Area}.");
            return 0;
        }

        if (Environment.GetEnvironmentVariable("D2_WARPS") == "1")
        {
            // The warps (tile units) the game has loaded, and the level's exits as the map has them.
            var me = reader.ReadMainPlayer()!;
            var level = bot.Act[me.Area];
            Console.WriteLine($"{me.Area} at {me.Position}; map exits: {string.Join("; ", level.Exits.Select(e => $"{e.Destination} at {level.ToWorld(e.Position)}"))}");
            foreach (var warp in reader.ReadWarps())
                Console.WriteLine($"  warp {warp.Id.Value} class {warp.Class} at {warp.Position} ({me.Position.DistanceTo(warp.Position):F0} away)");
            return 0;
        }

        if (Environment.GetEnvironmentVariable("D2_GEAR") == "1")
        {
            // Read only (safe beside a running bot): every item the player wears, carries or stashes, with its quality and score.
            foreach (var item in reader.ReadInventory().Items.OrderBy(i => i.Location))
            {
                var gearPlayer = bot.Player();
                var worn = reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Equipped).ToList();
                var gain = item.Location == ItemLocation.Equipped ? null : bot.Items.Gain(item, gearPlayer, worn);
                var named = item.Quality switch
                {
                    ItemQuality.Set => game.Data.SetItems.Find(item.FileIndex) is { } set ? $" \"{set.Name}\" ({set.Set})" : "",
                    ItemQuality.Unique => game.Data.UniqueItems.Find(item.FileIndex) is { } unique ? $" \"{unique.Name}\"" : "",
                    _ => "",
                };
                Console.WriteLine($"{item.Location} {item.Position}: {item.Quality} {item.Class}{named}{(item.IsIdentified ? "" : " (unidentified)")}, score {bot.Items.Score(item, gearPlayer.Class):F0}"
                                  + (gain is { } g ? $", the set {g:+0;-0} with it{(bot.Items.IsUpgrade(item, gearPlayer, worn) ? " (an upgrade)" : "")}" : "")
                                  + (Environment.GetEnvironmentVariable("D2_GEARSTATS") == "1"
                                      ? $" | {string.Join(", ", item.Stats.Where(st => st.Id is not (StatId.Durability or StatId.MaxDurability or StatId.Quantity)).Select(st => st.Layer == 0 ? $"{st.Id}={st.Value}" : $"{st.Id}[{st.Layer}]={st.Value}"))}"
                                      : ""));
            }

            {
                // The set items she owns, set by set: what each set's pieces together would add with their bonuses.
                var gearPlayer = bot.Player();
                var worn = reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Equipped).ToList();
                var owned = reader.ReadInventory().Items.Where(i => i.Location is ItemLocation.Inventory or ItemLocation.Stash).ToList();
                foreach (var set in owned.Concat(worn).Where(i => i.Quality == ItemQuality.Set && game.Data.SetItems.Find(i.FileIndex) is not null)
                             .GroupBy(i => game.Data.SetItems.Find(i.FileIndex)!.Set))
                {
                    var pieces = set.ToList();
                    var bonuses = game.Data.StatsOf(game.Data.SetBonuses(pieces.Select(i => i.FileIndex)));
                    var wearable = pieces.Where(i => i.Location != ItemLocation.Equipped && bot.Items.CanWear(gearPlayer, i)).ToList();
                    Console.WriteLine($"Set {set.Key}: {string.Join(", ", pieces.Select(i => $"{game.Data.SetItems.Find(i.FileIndex)!.Name} ({i.Location}{(i.Location == ItemLocation.Equipped || bot.Items.CanWear(gearPlayer, i) ? "" : ", cannot wear")})"))}; "
                                      + $"bonuses together: {(bonuses.Count == 0 ? "none" : string.Join(", ", bonuses.Select(st => st.Layer == 0 ? $"{st.Id}={st.Value}" : $"{st.Id}[{st.Layer}]={st.Value}")))}"
                                      + (wearable.Count > 0 ? $"; wearing the wearable ones: the set {bot.Items.GainOf(wearable, gearPlayer, worn)?.ToString("+0;-0") ?? "cannot (a shield with a two-handed weapon)"}" : ""));
                }

                var group = bot.Items.SetGroup(gearPlayer, worn, owned);
                Console.WriteLine(group.Count == 0 ? "No set group worth wearing together." : $"Set group worth wearing together: {string.Join(", ", group.Select(i => game.Data.SetItems.Find(i.FileIndex)?.Name))}, the set {bot.Items.GainOf(group, gearPlayer, worn):+0;-0}.");
            }

            var needs = bot.Items.NeedsOf(bot.Player().Class);
            Console.WriteLine($"Needs: skills {string.Join(", ", needs.Skills.Select(k => $"{k.Key}={k.Value}"))}; tabs {string.Join(", ", needs.SkillTabs.Select(k => $"{k.Key}={k.Value}"))}.");
            return 0;
        }

        if (Environment.GetEnvironmentVariable("D2_HOVERCAST") == "1")
        {
            // The hover override's proof: the nearest monster held as hovered while the cursor aims the opposite way; three
            // casts of the right skill. Its life falling means the casts went at the held unit, not at the cursor.
            var me = bot.Player();
            if (bot.Enemies(me.Position, 25).Where(m => me.Position.DistanceTo(m.Position) >= 8).OrderByDescending(m => m.LifePercent).FirstOrDefault() is not { } target)
            {
                Console.WriteLine("No monster within 25.");
                return 1;
            }

            // Fire Bolt: one target, no blast (Fire Ball's would hit it from anywhere near).
            if (ClassCombat.KeyFor(bot, SkillId.FireBolt) is { } boltKey)
            {
                bot.Input.PressKey(boltKey);
                Clock.Sleep(TimeSpan.FromMilliseconds(200), "Main");
                me = bot.Player();
            }

            var away = new Point(me.Position.X * 2 - target.Position.X, me.Position.Y * 2 - target.Position.Y);
            Console.WriteLine($"{target.Class} {target.Id.Value} at {target.Position}, {me.Position.DistanceTo(target.Position):F0} away, life {target.LifePercent}%; aiming at {away} (the other way), casting {me.RightSkill}, mana {me.GetStat(StatId.Mana)}.");
            using (bot.Hover!.Holding(UnitType.Monster, target.Id))
            {
                for (var i = 0; i < 3; i++)
                {
                    bot.Aim(bot.Player().Position, away, 0);
                    bot.Input.RightClickStandingStill();
                    Clock.Sleep(TimeSpan.FromMilliseconds(900), "Main");
                    var now = reader.ReadMonsters().FirstOrDefault(m => m.Id == target.Id);
                    Console.WriteLine($"  cast {i + 1}: its life {(now is null ? "gone (dead)" : $"{now.LifePercent}%")}, mana {bot.Player().GetStat(StatId.Mana)}.");
                    if (now is null || now.LifePercent == 0)
                        break;
                }
            }

            return 0;
        }

        if (Environment.GetEnvironmentVariable("D2_RUNEWORDS") == "1")
        {
            // Read only: the runes owned, the runewords they make, and each one's best base among the game's normal items
            // (with as many sockets as it has runes) for her or the mercenary, with what it would add.
            var runewords = bot.Runewords;
            var owned = runewords.OwnedRunes();
            Console.WriteLine($"Runes: {string.Join(", ", owned.OrderByDescending(r => r.Value).Select(r => $"{r.Value} {r.Key}"))}.");
            var gearPlayer = bot.Player();
            Console.WriteLine($"Wanted (best base kind per runeword, real socket limits): {string.Join("; ", runewords.Wanted())}.");
            var difficulty = bot.Act.Difficulty;
            Console.WriteLine($"Countess rune chances per run ({difficulty}): {string.Join(", ", game.Data.Items.Where(i => i.Code.Length == 3 && i.Code[0] == 'r' && char.IsDigit(i.Code[1])).Select(i => (i.Id, Chance: runewords.CountessChance(i.Id, difficulty))).Where(c => c.Chance > 0).Select(c => $"{c.Id.ToString().Replace("Rune", "")} {c.Chance:P1}"))}.");
            Console.WriteLine($"Countess target: {runewords.CountessTarget(difficulty, 30)?.ToString() ?? "none"}.");
            var hireling = reader.ReadMonsters().FirstOrDefault(m => m.IsMercenary && m.GetStat(StatId.Life) > 0);
            Console.WriteLine(hireling is null
                ? "No mercenary in sight."
                : $"Mercenary {hireling.Class}, level {hireling.GetStat(StatId.Level)}, strength {hireling.GetStat(StatId.Strength)}, dexterity {hireling.GetStat(StatId.Dexterity)}; wears "
                  + string.Join(", ", reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Mercenary).Select(i => $"{i.Quality} {i.Class} ({bot.Items.MercenarySlotOf(i, hireling.Class)}, score {bot.Items.MercenaryScore(i):F0})")));
            foreach (var runeword in runewords.Makeable(owned))
            {
                var bases = game.Data.Items.Where(i => i.Type.Length > 0 && i.RequiredLevel <= gearPlayer.Level && i.Code == i.NormalCode)
                    .Select(i => D2Dotnet.Automation.Items.RunewordPlanner.Planned(i, runeword.Runes.Count))
                    .Where(b => runewords.Fits(runeword, b)).ToList();
                var plans = bases.Select(b => runewords.BestFor(b, owned)).OfType<D2Dotnet.Automation.Items.RunewordPlan>().OrderByDescending(p => p.Gain).ToList();
                if (hireling is not null && bases.FirstOrDefault(b => bot.Items.MercenarySlotOf(b, hireling.Class) != Slot.None) is { } forHim)
                {
                    var made = runewords.Made(runeword, forHim);
                    Console.WriteLine($"    for him in a {forHim.Class}: score {bot.Items.MercenaryScore(made):F0}, can wear {ItemRules.MercenaryCanWear(hireling, made)} (needs level {forHim.Info?.RequiredLevel}, strength {forHim.Info?.RequiredStrength}, dexterity {forHim.Info?.RequiredDexterity}), upgrade {bot.Items.IsMercenaryUpgrade(made, hireling, reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Mercenary).ToList())}");
                }
                var stats = game.Data.StatsOf(runeword.Properties);
                Console.WriteLine($"{runeword.Name} ({string.Join(" ", runeword.Runes)}) in {string.Join("/", runeword.Types)}: {string.Join(", ", stats.Select(st => st.Layer == 0 ? $"{st.Id}={st.Value}" : $"{st.Id}[{st.Layer}]={st.Value}"))}"
                                  + Environment.NewLine + $"    {(plans.Count == 0 ? $"not worth making ({bases.Count} bases she or he could wear)" : $"best: {plans[0]}{(plans.Count > 1 ? $"; then {string.Join("; ", plans.Skip(1).Take(2))}" : "")}")}");
            }

            return 0;
        }

        if (Environment.GetEnvironmentVariable("D2_MERCS") == "1")
        {
            // Every hireling-class monster the reader lists, and who owns the items worn by someone other than the player.
            foreach (var m in reader.ReadMonsters().Where(m => m.IsMercenary))
                Console.WriteLine($"Hireling {m.Class} id {m.Id.Value} at {m.Position}: life {m.GetStat(StatId.Life)}, level {m.GetStat(StatId.Level)}, experience {m.GetStat(StatId.Experience)}");
            var mainId = bot.Player().Id.Value;
            foreach (var u in reader.ReadItemUnits().Where(u => u.Where == 1 && u.Owner != mainId))
                Console.WriteLine($"Worn by {u.Owner}: {u}");
            Console.WriteLine($"Mercenary-located items: [{string.Join(", ", reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Mercenary).Select(i => $"{i.Quality} {i.Class}"))}]");
            return 0;
        }

        if (Environment.GetEnvironmentVariable("D2_CHORES") == "1")
        {
            // To town and the town chores only (hiring and dressing the mercenary among them), then what the mercenary wears.
            await bot.TravelToAsync(bot.Town, cancellationToken: cancellationToken);
            await bot.VisitTownAsync(D2Dotnet.Automation.Activities.TownVisitProfile.Full, bot.Ui, cancellationToken: cancellationToken);
            var mercenary = reader.ReadMonsters().FirstOrDefault(m => m.IsMercenary);
            Console.WriteLine($"Mercenary: {mercenary?.Class.ToString() ?? "none"} (level {mercenary?.GetStat(StatId.Level)}, strength {mercenary?.GetStat(StatId.Strength)}, dexterity {mercenary?.GetStat(StatId.Dexterity)}); wears [{string.Join(", ", reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Mercenary).Select(i => $"{i.Quality} {i.Class}"))}].");
            foreach (var item in reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Inventory))
                Console.WriteLine($"  carried {item.Quality} {item.Class}: mercenary slot {(mercenary is null ? "-" : bot.Items.MercenarySlotOf(item, mercenary.Class).ToString())}, score {bot.Items.MercenaryScore(item)}");
            return 0;
        }

        if (Environment.GetEnvironmentVariable("D2_CURSOR") == "1")
        {
            // The main player's inventory record (unit +0x90): every pointer in its first 0x100 bytes that leads to an item
            // unit, to find the one to the item held on the cursor.
            var unit = reader.ReadPlayers().First(p => p.IsMainPlayer);
            var inventory = process.ReadPointer(unchecked(unit.Address + 0x90));
            Console.WriteLine($"Inventory record at 0x{inventory:X}, signature 0x{process.ReadUInt32(inventory):X8}.");
            for (var o = 0; o < 0x100; o += 8)
            {
                var ptr = process.ReadPointer(unchecked(inventory + (nuint)o));
                if (ptr < 0x10000 || ptr > 0x7FFFFFFFFFFF)
                {
                    Console.WriteLine($"  +0x{o:X2}: 0x{ptr:X}");
                    continue;
                }

                uint type = 99, cls = 0, id = 0, mode = 0;
                try
                {
                    type = process.ReadUInt32(ptr);
                    cls = process.ReadUInt32(ptr + 4);
                    id = process.ReadUInt32(ptr + 8);
                    mode = process.ReadUInt32(ptr + 0xC);
                }
                catch (Exception error) when (error is not D2Dotnet.Automation.World.AutomationInterruptedException)
                {
                }

                Console.WriteLine($"  +0x{o:X2}: 0x{ptr:X} -> type {type}{(type == 4 ? $" item {(ItemId)cls} id {id} mode {mode}" : "")}");
            }

            return 0;
        }

        if (Environment.GetEnvironmentVariable("D2_ORIFICE") == "1")
        {
            // The orifice clicked: which widget opens, and a screenshot with the inventory open and the staff on the cursor.
            await bot.ClearCursorAsync(cancellationToken: cancellationToken);
            bot.ClosePanels();
            await bot.TravelToAsync(bot.Town, cancellationToken: cancellationToken);
            await bot.VisitTownAsync(D2Dotnet.Automation.Activities.TownVisitProfile.Full, bot.Ui, cancellationToken: cancellationToken);
            for (var trip = 0; trip < 4; trip++)
            {
                try
                {
                    await bot.TravelToAsync(Act2.TrueTomb(bot)!.Value, cancellationToken: cancellationToken);
                    await bot.WalkToAsync(bot.GridHere(), bot.PresetPosition(ObjectId.HoradricOrifice)!.Value, arriveWithin: 5, fight: true, cancellationToken: cancellationToken);
                    await bot.FightNearbyAsync(20, cancellationToken: cancellationToken);
                    break;
                }
                catch (NeedTown) when (trip < 3)
                {
                    // (A "no room" errand: ignored by the probe.)
                }
            }

            var shownBefore = reader.ReadWidgets().Values.Where(w => w.IsShown).Select(w => w.Name).ToHashSet();
            Console.WriteLine($"Used: {await bot.UseObjectAsync(ObjectId.HoradricOrifice, until: () => reader.ReadMenus().IsAnyPanelOpen, cancellationToken: cancellationToken)}");
            Clock.Sleep(TimeSpan.FromMilliseconds(800), "Main");
            var shownAfter = reader.ReadWidgets().Values.Where(w => w.IsShown).Select(w => w.Name).ToHashSet();
            Console.WriteLine($"Shown now, not before: [{string.Join(", ", shownAfter.Except(shownBefore))}]; menus {reader.ReadMenus()}.");
            bot.Screenshot("orifice-open");
            await InventoryPanel.OpenAsync(bot, cancellationToken: cancellationToken);
            var staff = reader.ReadInventory().Items.FirstOrDefault(i => i.Location == ItemLocation.Inventory && i.Class == ItemId.HoradricStaff);
            if (staff is not null)
            {
                bot.Ui.ClickRightPanel(InventoryPanel.CentreOf(staff));
                Clock.Sleep(TimeSpan.FromMilliseconds(500), "Main");
            }

            bot.Screenshot("orifice-staff-held");
            Console.WriteLine($"Shown with the inventory: [{string.Join(", ", reader.ReadWidgets().Values.Where(w => w.IsShown).Select(w => w.Name))}].");
            return 0;
        }

        if (Environment.GetEnvironmentVariable("D2_RECOVER") == "1")
        {
            // To town, and the quest items lying there picked up.
            await bot.TravelToAsync(bot.Town, cancellationToken: cancellationToken);
            await bot.RecoverQuestItemsAsync(cancellationToken: cancellationToken);
            Console.WriteLine($"Horadric Staff carried: {bot.HasItem(ItemId.HoradricStaff)}.");
            return 0;
        }

        if (Environment.GetEnvironmentVariable("D2_PRESS") is { Length: > 0 } pressKeys)
        {
            // Presses keys (hex virtual-key codes, comma separated) with the cursor on the player, then shows what changed.
            var shownBefore = reader.ReadWidgets().Values.Where(w => w.IsShown).Select(w => w.Name).ToHashSet();
            var me = bot.Player();
            bot.Aim(me.Position, me.Position, 0);
            foreach (var key in pressKeys.Split(','))
            {
                bot.Input.PressKey(Convert.ToInt32(key, 16));
                Clock.Sleep(TimeSpan.FromMilliseconds(400), "Main");
            }

            Clock.Sleep(TimeSpan.FromMilliseconds(1000), "Main");
            bot.Screenshot("pressed");
            var shownAfter = reader.ReadWidgets().Values.Where(w => w.IsShown).Select(w => w.Name).ToHashSet();
            Console.WriteLine($"Shown now, not before: [{string.Join(", ", shownAfter.Except(shownBefore))}]; gone: [{string.Join(", ", shownBefore.Except(shownAfter))}]; mercenary {reader.ReadMonsters().FirstOrDefault(m => m.IsMercenary)?.Class.ToString() ?? "none"}; gold {reader.ReadInventory().Gold}.");
            return 0;
        }

        if (Environment.GetEnvironmentVariable("D2_HIRE") is { Length: > 0 } hireOption)
        {
            // The hireling NPC's menu and what its option opens: the widgets shown before and after, and screenshots.
            var npc = bot.Town == AreaId.LutGholein ? MonsterId.Greiz : MonsterId.Kashya;
            await bot.TravelToAsync(bot.Town, cancellationToken: cancellationToken);
            var shownBefore = reader.ReadWidgets().Values.Where(w => w.IsShown).Select(w => w.Name).ToHashSet();
            Console.WriteLine($"Mercenary now: {reader.ReadMonsters().FirstOrDefault(m => m.IsMercenary)?.Class.ToString() ?? "none"}; dialog: {await bot.OpenDialogAsync(npc, cancellationToken: cancellationToken)}");
            Clock.Sleep(TimeSpan.FromMilliseconds(800), "Main");
            bot.Screenshot("hire-menu");
            var me = bot.Player();
            bot.Aim(me.Position, me.Position, 0);
            bot.Input.PressKey(0x24);
            for (var i = 0; i < int.Parse(hireOption); i++)
            {
                Clock.Sleep(TimeSpan.FromMilliseconds(120), "Main");
                bot.Input.PressKey(Interop.VkDown);
            }

            Clock.Sleep(TimeSpan.FromMilliseconds(120), "Main");
            bot.Input.PressKey(Interop.VkReturn);
            Clock.Sleep(TimeSpan.FromMilliseconds(1500), "Main");
            bot.Screenshot("hire-after");
            var shownAfter = reader.ReadWidgets().Values.Where(w => w.IsShown).Select(w => w.Name).ToHashSet();
            Console.WriteLine($"Shown now, not before: [{string.Join(", ", shownAfter.Except(shownBefore))}]; gone: [{string.Join(", ", shownBefore.Except(shownAfter))}]; menus {reader.ReadMenus()}.");
            return 0;
        }

        if (Environment.GetEnvironmentVariable("D2_EMPTYCUBE") == "1")
        {
            // Takes everything out of the Horadric Cube (HoradricCube.EmptyCube), and lists what is left in it.
            Console.WriteLine($"In the cube: {string.Join(", ", reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Cube).Select(i => i.Class))}.");
            Console.WriteLine($"Emptied: {await HoradricCube.EmptyCubeAsync(bot, cancellationToken: cancellationToken)}.");
            Console.WriteLine($"Left in the cube: {string.Join(", ", reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Cube).Select(i => i.Class))}.");
            return 0;
        }

        if (Environment.GetEnvironmentVariable("D2_QUESTS") == "1")
        {
            // Every quest's status flags as the game has them.
            foreach (var (quest, status) in reader.ReadQuests())
                Console.WriteLine($"  {quest}: {status} (0x{(ushort)status:X4})");
            return 0;
        }

        if (Environment.GetEnvironmentVariable("D2_POTSTAT") == "1")
        {
            // Stat 74 (hpregen, a healing potion's) and 26 (manarecovery) in the player's full and base stats, every 400 ms
            // around a potion from the belt.
            void Show(string when)
            {
                var me = reader.ReadMainPlayer()!;
                Console.WriteLine($"{when}: life {me.GetStat(StatId.Life)}/{me.GetStat(StatId.MaxLife)}, full 74={me.Stats.GetValue((StatId)74)} 26={me.Stats.GetValue((StatId)26)}, base 74={me.BaseStats.GetValue((StatId)74)}");
            }

            Show("before");
            bot.Press(bot.Keys.UseBelt[int.Parse(Environment.GetEnvironmentVariable("D2_COLUMN") ?? "0")]);
            for (var i = 1; i <= 40; i++)
            {
                Clock.Sleep(TimeSpan.FromMilliseconds(400), "Main");
                Show($"+{i * 400} ms");
                if (i == 3 && Environment.GetEnvironmentVariable("D2_TWICE") == "1")
                {
                    bot.Press(bot.Keys.UseBelt[int.Parse(Environment.GetEnvironmentVariable("D2_COLUMN") ?? "0")]);
                    Console.WriteLine("(the second potion)");
                }
            }

            return 0;
        }

        if (Environment.GetEnvironmentVariable("D2_POTSCAN") == "1")
        {
            // Where a healing potion's remaining healing is: the player unit and every block one or two pointers from it
            // (0x2000 bytes each), snapshot before a potion from the belt and three times after; the 32-bit words that were 0,
            // then positive and shrinking (or growing: an elapsed count) are printed.
            var unit = reader.ReadPlayers().First(p => p.IsMainPlayer).Address;
            var blocks = new List<(string Name, nuint At)> { ("unit", unit) };
            void AddPointers(string name, nuint at, int depth)
            {
                byte[] bytes;
                try { bytes = process.ReadBytes(at, 0x400); } catch (Exception error) when (error is not D2Dotnet.Automation.World.AutomationInterruptedException) { return; }
                for (var o = 0; o < 0x400; o += 8)
                {
                    var ptr = (nuint)BitConverter.ToUInt64(bytes, o);
                    if (ptr <= 0x10000 || ptr >= 0x7FFFFFFFFFFF || blocks.Any(b => b.At == ptr))
                        continue;
                    blocks.Add(($"{name}[+0x{o:X}]", ptr));
                    if (depth > 0)
                        AddPointers($"{name}[+0x{o:X}]", ptr, depth - 1);
                }
            }

            AddPointers("unit", unit, 1);
            uint[] Words(nuint at)
            {
                try
                {
                    var bytes = process.ReadBytes(at, 0x2000);
                    return Enumerable.Range(0, 0x2000 / 4).Select(i => BitConverter.ToUInt32(bytes, i * 4)).ToArray();
                }
                catch (Exception error) when (error is not D2Dotnet.Automation.World.AutomationInterruptedException)
                {
                    return new uint[0x2000 / 4];
                }
            }

            var snaps = new List<List<uint[]>> { blocks.Select(b => Words(b.At)).ToList() };
            var lives = new List<int?> { reader.ReadMainPlayer()!.GetStat(StatId.Life) };
            bot.Press(bot.Keys.UseBelt[int.Parse(Environment.GetEnvironmentVariable("D2_COLUMN") ?? "0")]);
            foreach (var wait in new[] { 500, 1500, 1500 })
            {
                Clock.Sleep(TimeSpan.FromMilliseconds(wait), "Main");
                snaps.Add(blocks.Select(b => Words(b.At)).ToList());
                lives.Add(reader.ReadMainPlayer()!.GetStat(StatId.Life));
            }

            Console.WriteLine($"Blocks: {blocks.Count}; life {string.Join(" -> ", lives)}.");
            for (var b = 0; b < blocks.Count; b++)
            {
                for (var w = 0; w < 0x2000 / 4; w++)
                {
                    var v = snaps.Select(sn => sn[b][w]).ToArray();
                    var shrinking = v[0] == 0 && v[1] > 0 && v[1] < 1_000_000 && v[2] < v[1] && v[3] < v[2];
                    var growing = v[0] == 0 && v[1] > 0 && v[1] < 1_000_000 && v[2] > v[1] && v[3] > v[2];
                    if (shrinking || growing)
                        Console.WriteLine($"  {blocks[b].Name} 0x{blocks[b].At:X} +0x{w * 4:X}: {string.Join(" -> ", v)}");
                }
            }

            return 0;
        }

        if (Environment.GetEnvironmentVariable("D2_POTLISTS") == "1")
        {
            // The player's chain of stat lists (statsEx+0x70, linked at +0x48) before and after a healing potion from the belt:
            // where the potion's state, its stats (the healing) and its end are.
            var unit = reader.ReadPlayers().First(p => p.IsMainPlayer);
            var statsEx = process.ReadPointer(unchecked(unit.Address + 0x88));
            void Dump(string when)
            {
                var me = reader.ReadMainPlayer()!;
                Console.WriteLine($"== {when}: life {me.GetStat(StatId.Life)}/{me.GetStat(StatId.MaxLife)}, states [{string.Join(", ", me.States)}]");
                var seen = new HashSet<nuint>();
                string ListText(nuint list)
                {
                    var head = process.ReadBytes(list, 0x60);
                    var statsPtr = (nuint)BitConverter.ToUInt64(head, 0x30);
                    var count = BitConverter.ToUInt64(head, 0x38);
                    if (count is 0 or > 64 || statsPtr < 0x10000)
                        return "";
                    var raw = process.ReadBytes(statsPtr, (int)count * 8);
                    var stats = Enumerable.Range(0, (int)count).Select(i => $"{(StatId)BitConverter.ToInt16(raw, i * 8 + 2)}={BitConverter.ToInt32(raw, i * 8 + 4)}");
                    var words = string.Join(" ", Enumerable.Range(0, 0x30 / 4).Select(i => BitConverter.ToUInt32(head, i * 4).ToString("X")));
                    return $"{words} | {string.Join(", ", stats)}";
                }

                void Walk(nuint list, string how)
                {
                    for (var n = 0; list > 0x10000 && list < 0x7FFFFFFFFFFF && n < 30 && seen.Add(list); n++)
                    {
                        string text;
                        try { text = ListText(list); } catch (Exception error) when (error is not D2Dotnet.Automation.World.AutomationInterruptedException) { return; }
                        if (text.Length == 0)
                            return;
                        Console.WriteLine($"  {how} 0x{list:X}: {text}");
                        Walk(process.ReadPointer(unchecked(list + 0x50)), how + ">50");
                        list = process.ReadPointer(unchecked(list + 0x48));
                        how += ">48";
                    }
                }

                for (var o = 0; o < 0x100; o += 8)
                    Walk(process.ReadPointer(unchecked(statsEx + (nuint)o)), $"[+0x{o:X}]");
            }

            Dump("before");
            var column = int.Parse(Environment.GetEnvironmentVariable("D2_COLUMN") ?? "0");
            bot.Press(bot.Keys.UseBelt[column]);
            foreach (var wait in new[] { 300, 1500, 3000 })
            {
                Clock.Sleep(TimeSpan.FromMilliseconds(wait), "Main");
                Dump($"after +{wait} ms");
            }

            return 0;
        }

        if (Environment.GetEnvironmentVariable("D2_STATES") == "1")
        {
            // The player's stat block before and after an antidote (the Antidote state, 178, for 30 s): which words change
            // (where the state flags are).
            var unit = reader.ReadPlayers().First(p => p.IsMainPlayer);
            // The unit itself and every block a pointer in its first 0x300 bytes leads to.
            var blocks = new List<(string Name, nuint At)> { ("unit", unit.Address) };
            for (var o = 0; o < 0x300; o += 8)
            {
                var ptr = process.ReadPointer(unchecked(unit.Address + (nuint)o));
                if (ptr > 0x10000 && ptr < 0x7FFFFFFFFFFF)
                    blocks.Add(($"[unit+0x{o:X}]", ptr));
            }

            uint[] BlockWords(nuint at)
            {
                try
                {
                    var bytes = process.ReadBytes(at, 0x1000);
                    return Enumerable.Range(0, 0x1000 / 4).Select(i => BitConverter.ToUInt32(bytes, i * 4)).ToArray();
                }
                catch (Exception error) when (error is not D2Dotnet.Automation.World.AutomationInterruptedException)
                {
                    return new uint[0x1000 / 4];
                }
            }

            var snapshots = blocks.Select(x => BlockWords(x.At)).ToList();
            Console.WriteLine($"Drank: {await InventoryPanel.DrinkAsync(bot, bot.Ui, PotionType.Antidote, cancellationToken: cancellationToken)}; states read before: [{string.Join(", ", reader.ReadMainPlayer()!.States)}].");
            Clock.Sleep(TimeSpan.FromMilliseconds(1500), "Main");
            for (var b = 0; b < blocks.Count; b++)
            {
                var after = BlockWords(blocks[b].At);
                for (var i = 0; i < after.Length; i++)
                {
                    // A single new bit (a state flag) is what is wanted; counters and positions change too.
                    var diff = snapshots[b][i] ^ after[i];
                    if (diff != 0 && (diff & (diff - 1)) == 0)
                        Console.WriteLine($"  {blocks[b].Name}+0x{i * 4:X}: {snapshots[b][i]:X8} -> {after[i]:X8} (bit {System.Numerics.BitOperations.Log2(diff)})");
                }
            }

            Console.WriteLine($"States read after: [{string.Join(", ", reader.ReadMainPlayer()!.States)}].");
            return 0;
        }

        if (Environment.GetEnvironmentVariable("D2_HOVERCLICK") == "1" && hook is not null)
        {
            // The nearest closed door made the hovered unit in memory (written again and again while the click goes), and a
            // click sent: does the game open the door, whatever the cursor is over?
            var me = reader.ReadMainPlayer()!;
            if (reader.ReadObjects().Where(o => o.IsDoor && o.IsSelectable).MinBy(o => me.Position.DistanceTo(o.Position)) is { } door)
            {
                var address = unchecked(process.ModuleBaseAddress + reader.Offsets.Hover);
                var record = new byte[12];
                BitConverter.TryWriteBytes(record.AsSpan(0), (ushort)1);
                BitConverter.TryWriteBytes(record.AsSpan(4), (uint)UnitType.Object);
                BitConverter.TryWriteBytes(record.AsSpan(8), door.Id.Value);
                Console.WriteLine($"{door.Class} {door.Id.Value} at {door.Position}, {me.Position.DistanceTo(door.Position):F0} away; hover before: {reader.ReadHover()}.");
                using var stop = new CancellationTokenSource();
                var writer = Task.Run(() =>
                {
                    while (!stop.IsCancellationRequested)
                        hook.Memory.Write(address, record);
                });
                Clock.Sleep(TimeSpan.FromMilliseconds(50), "Main");
                Console.WriteLine($"hover while written: {reader.ReadHover()}.");
                bot.Input.AimAt(bot.Window.ToScreen(me.Position, door.Position, (0, -60)));
                bot.Input.LeftClick();
                Clock.Sleep(TimeSpan.FromMilliseconds(1500), "Main");
                stop.Cancel();
                writer.Wait();
                Clock.Sleep(TimeSpan.FromMilliseconds(1500), "Main");
                Console.WriteLine($"Selectable after: {reader.ReadObjects().FirstOrDefault(o => o.Id == door.Id)?.IsSelectable}; the player at {reader.ReadMainPlayer()!.Position}.");
            }

            return 0;
        }

        if (Environment.GetEnvironmentVariable("D2_MOVES") == "1")
        {
            // A force move 6 subtiles each way: where the player ends up (to see whether something holds her).
            foreach (var (dx, dy) in new[] { (6, 0), (-6, 0), (0, 6), (0, -6), (4, 4), (-4, -4) })
            {
                var from = reader.ReadMainPlayer()!.Position;
                var moved = await bot.MoveToAsync(new Point(from.X + dx, from.Y + dy), cancellationToken: cancellationToken);
                Console.WriteLine($"({dx}, {dy}) from {from}: {(moved ? "moved" : "did not")}, now {reader.ReadMainPlayer()!.Position}, walkable target {bot.GridHere().IsWalkable(new Point(from.X + dx, from.Y + dy))}.");
            }

            return 0;
        }

        if (Environment.GetEnvironmentVariable("D2_OPENDOOR") == "1")
        {
            // The nearest closed door clicked at its selection box's middle (game data), with no hover check; is it open after?
            var me = reader.ReadMainPlayer()!;
            if (reader.ReadObjects().Where(o => o.IsDoor && o.IsSelectable).MinBy(o => me.Position.DistanceTo(o.Position)) is { } door
                && game.Data.Objects.Find(door.Class) is { } info)
            {
                // Back a few steps first (standing in the door's swing may keep it shut).
                foreach (var (dx, dy) in new[] { (0, -6), (0, 6), (6, 0), (-6, 0) })
                {
                    if (reader.ReadMainPlayer()!.Position.DistanceTo(door.Position) >= 6)
                        break;
                    var from = reader.ReadMainPlayer()!.Position;
                    var to = new Point(from.X + dx, from.Y + dy);
                    if (to.DistanceTo(door.Position) > from.DistanceTo(door.Position))
                        await bot.MoveToAsync(to, cancellationToken: cancellationToken);
                }

                me = reader.ReadMainPlayer()!;
                var at = bot.Window.ToScreen(me.Position, door.Position, info.Selection.Centre);
                Console.WriteLine($"{door.Class} at {door.Position}, {me.Position.DistanceTo(door.Position):F0} away: clicking {at}, hovered there: {bot.Input.Peek(at, reader.ReadHover)}.");
                bot.Input.AimAt(at);
                bot.Input.LeftClick();
                Clock.Sleep(TimeSpan.FromMilliseconds(2500), "Main");
                var now = reader.ReadObjects().FirstOrDefault(o => o.Id == door.Id);
                Console.WriteLine($"Selectable after: {now?.IsSelectable}; the player at {reader.ReadMainPlayer()!.Position}.");
            }

            return 0;
        }

        if (Environment.GetEnvironmentVariable("D2_CLICKBOX") == "1")
        {
            // For the objects and warps near: the screen point of their selection box's middle (game data), with and without
            // the draw offset, and what the game says is under the cursor there.
            var me = reader.ReadMainPlayer()!;
            foreach (var o in reader.ReadObjects().Where(o => me.Position.DistanceTo(o.Position) <= 20 && (o.IsDoor || o.IsChest || o.IsWaypoint || o.IsShrine)).Take(6))
            {
                var info = game.Data.Objects.Find(o.Class);
                if (info is null)
                    continue;
                var c = info.Selection.Centre;
                var variants = new (string Name, (int X, int Y) At)[]
                {
                    ("box", bot.Window.ToScreen(me.Position, o.Position, c)),
                    ("box+offset px", bot.Window.ToScreen(me.Position, o.Position, (c.X + info.DrawOffset.X, c.Y + info.DrawOffset.Y))),
                    ("box+offset subtiles", bot.Window.ToScreen(me.Position, new Point(o.Position.X + info.DrawOffset.X, o.Position.Y + info.DrawOffset.Y), c)),
                    ("spot", bot.Window.ToScreen(me.Position, o.Position)),
                };
                foreach (var (name, at) in variants)
                {
                    var hover = bot.Input.Peek(at, reader.ReadHover);
                    Console.WriteLine($"{o.Class} {o.Id.Value} at {o.Position} (box {info.Selection}, offset {info.DrawOffset}), {name} {at}: {(hover is { } h && h.Id == o.Id ? "HOVERED" : $"{hover?.Type} {hover?.Id.Value}")}");
                }
            }

            foreach (var w in reader.ReadWarps().Where(w => me.Position.DistanceTo(w.Position) <= 25).Take(3))
            {
                var info = game.Data.Warps.Find(w.Class);
                var at = bot.Window.ToScreen(me.Position, w.Position, info?.Selection.Centre ?? (0, 0));
                var hover = bot.Input.Peek(at, reader.ReadHover);
                Console.WriteLine($"warp {w.Class} {info?.Name} at {w.Position} (box {info?.Selection}) {at}: {(hover is { } h && h.Id == w.Id ? "HOVERED" : $"{hover?.Type} {hover?.Id.Value}")}");
            }

            return 0;
        }

        if (Environment.GetEnvironmentVariable("D2_SWEEP") == "1")
        {
            // Moves the cursor over the screen in 50 pixel steps and lists what the game says is under it (finds warps and
            // objects the map puts elsewhere), with the level's exits and objects from the map and from memory.
            var me = reader.ReadMainPlayer()!;
            var level = bot.Act[me.Area];
            Console.WriteLine($"{me.Area} {level.Bounds} at {me.Position}; exits: {string.Join("; ", level.Exits.Select(e => $"{e} at {level.ToWorld(e.Position)}"))}");
            foreach (var o in reader.ReadObjects())
                Console.WriteLine($"  object {o.Class} at {o.Position}");
            var (cx, cy, cw, ch) = bot.Window.ClientArea();
            var seen = new HashSet<string>();
            for (var y = cy + 40; y < cy + ch * 88 / 100; y += 50)
            {
                for (var x = cx + 40; x < cx + cw - 40; x += 50)
                {
                    if (bot.Input.Peek((x, y), reader.ReadHover) is { } hover && seen.Add($"{hover.Type} {hover.Id.Value}"))
                    {
                        // The world subtile drawn nearest that spot (at ground height).
                        var sx = x; var sy = y;
                        var world = Enumerable.Range(-60, 121).SelectMany(dx => Enumerable.Range(-60, 121).Select(dy => new Point(me.Position.X + dx, me.Position.Y + dy)))
                            .MinBy(p => bot.Window.ToScreen(me.Position, p, 0) is var q ? Math.Pow(q.X - sx, 2) + Math.Pow(q.Y - sy, 2) : 0);
                        Console.WriteLine($"  hover {hover.Type} {hover.Id.Value} at screen ({x - cx}, {y - cy}), world {world}, walkable {bot.GridHere().IsWalkable(world)}, path {bot.GridHere().FindPath(me.Position, world)?.Count}");
                    }
                }
            }

            // The level's collision map: # blocked, . walkable, @ the player.
            var grid = bot.GridHere();
            for (var y = level.Origin.Y; y < level.Origin.Y + level.Bounds.Height * 5; y++)
                Console.WriteLine("  " + new string(Enumerable.Range(level.Origin.X, level.Bounds.Width * 5)
                    .Select(x => new Point(x, y) == me.Position ? '@' : grid.IsWalkable(new Point(x, y)) ? '.' : '#').ToArray()));
            bot.Screenshot("sweep");
            return 0;
        }

        if (Environment.GetEnvironmentVariable("D2_VISIT") is { Length: > 0 } visitSpec)
        {
            // "Area[:via]": travels there (the bot's own travel, fighting; through "via" first, a waypoint's), and writes each
            // loaded room whose collision differs from the generated map to D2_DUMP (default collision-dump.txt): the game's
            // and the map's raw flags side by side. Then back to town. On trouble: back to town.
            var parts = visitSpec.Split(':');
            var dump = Environment.GetEnvironmentVariable("D2_DUMP") ?? "collision-dump.txt";
            try
            {
                if (parts.Length > 1)
                    await bot.TravelToAsync(Enum.Parse<AreaId>(parts[1]), cancellationToken: cancellationToken);
                await bot.TravelToAsync(Enum.Parse<AreaId>(parts[0]), cancellationToken: cancellationToken);
                Clock.Sleep(TimeSpan.FromMilliseconds(1500), "Main");
                var grid = bot.GridHere();
                var level = grid.Levels[0];
                // The game's rooms against the generated ones: lvlprest row and file.
                var gameRooms = reader.ReadLevelRooms();
                Console.WriteLine($"{level.Id}: the game has {gameRooms.Count} rooms, the map {level.Rooms.Count}.");
                foreach (var mine in level.Rooms)
                {
                    var theirs = gameRooms.FirstOrDefault(r => r.Bounds == mine.Bounds);
                    var same = theirs is not null && theirs.LevelPreset == mine.LevelPreset && theirs.MapFile == mine.MapFile;
                    Console.WriteLine($"  tile {mine.Bounds.X},{mine.Bounds.Y}: map lvlprest {mine.LevelPreset} file {mine.MapFile}; game {(theirs is null ? "no such room" : $"lvlprest {theirs.LevelPreset} file {theirs.MapFile}")}{(same ? "" : "   <== differs")}");
                }

                using var writer = new StreamWriter(dump);
                foreach (var room in reader.ReadRoomCollisions().Where(r => r.Area == level.Id))
                {
                    var rows = new List<string>();
                    var differ = 0;
                    for (var y = room.Bounds.Y; y < room.Bounds.Bottom; y++)
                    {
                        var gameRow = new System.Text.StringBuilder();
                        var mapRow = new System.Text.StringBuilder();
                        for (var x = room.Bounds.X; x < room.Bounds.Right; x++)
                        {
                            var local = level.ToLocal(new Point(x, y));
                            var mapFlags = level.Collision!.Contains(local.X, local.Y) ? level.Collision[local] : (ushort)0xFFFF;
                            var gameFlags = room[new Point(x, y)];
                            if (((gameFlags ^ mapFlags) & 1) != 0)
                                differ++;
                            gameRow.Append((gameFlags & 1) != 0 ? '#' : '.');
                            mapRow.Append((mapFlags & 1) != 0 ? '#' : mapFlags == 0xFFFF ? ' ' : '.');
                        }

                        rows.Add($"{y,6} {gameRow}   {mapRow}");
                    }

                    writer.WriteLine($"{room.Area} room {room.Bounds.X},{room.Bounds.Y} {room.Bounds.Width}x{room.Bounds.Height} (level-local tile {(room.Bounds.X - level.Origin.X) / 5},{(room.Bounds.Y - level.Origin.Y) / 5}): {differ} differ (game | map)");
                    if (differ > 0)
                        rows.ForEach(writer.WriteLine);
                }

                Console.WriteLine($"Wrote {dump}.");
            }
            catch (Exception e) when (e is not D2Dotnet.Automation.World.AutomationInterruptedException)
            {
                Console.WriteLine($"Trouble: {e.Message}");
            }

            await bot.RetreatAsync("Back from a visit.", cancellationToken: cancellationToken);
            return 0;
        }

        if (Environment.GetEnvironmentVariable("D2_HOME") == "1")
        {
            // To town by portal and healed there (the bot's own retreat).
            await bot.RetreatAsync("A probe.", cancellationToken: cancellationToken);
            Console.WriteLine($"In {reader.ReadMainPlayer()!.Area}, life {reader.ReadMainPlayer()!.LifePercent}%.");
            return 0;
        }

        if (Environment.GetEnvironmentVariable("D2_GOTO") is { Length: > 0 } gotoSpec)
        {
            // Travels to "Area:x,y" (the bot's own travel, fighting on the way) and walks up to the point.
            var parts = gotoSpec.Split(':');
            var c = parts[1].Split(',').Select(int.Parse).ToArray();
            // (D2_VIA: an area to go to first, a waypoint's.)
            if (Environment.GetEnvironmentVariable("D2_VIA") is { Length: > 0 } via)
                await bot.TravelToAsync(Enum.Parse<AreaId>(via), cancellationToken: cancellationToken);
            await bot.TravelToAsync(Enum.Parse<AreaId>(parts[0]), cancellationToken: cancellationToken);
            await bot.WalkToAsync(bot.GridHere(), new Point(c[0], c[1]), arriveWithin: 3, fight: true, cancellationToken: cancellationToken);
            Console.WriteLine($"At {reader.ReadMainPlayer()!.Position} in {reader.ReadMainPlayer()!.Area}.");
            return 0;
        }

        if (Environment.GetEnvironmentVariable("D2_FLAGS") == "1")
        {
            // The game's raw collision words in the loaded rooms of her area: how many cells hold each, and one example of
            // each (lava and water against walls: which flags stop missiles).
            var me = reader.ReadMainPlayer()!;
            Console.WriteLine($"{me.Area} at {me.Position}");
            var counts = new Dictionary<ushort, (int Count, Point At)>();
            foreach (var room in reader.ReadRoomCollisions().Where(r => r.Area == me.Area))
                for (var y = room.Bounds.Y; y < room.Bounds.Bottom; y++)
                    for (var x = room.Bounds.X; x < room.Bounds.Right; x++)
                    {
                        var p = new Point(x, y);
                        counts[room[p]] = counts.TryGetValue(room[p], out var c) ? (c.Count + 1, c.At) : (1, p);
                    }
            foreach (var (flags, (count, at)) in counts.OrderByDescending(kv => kv.Value.Count))
                Console.WriteLine($"  {flags:X4}: {count} cells, e.g. {at}");
            return 0;
        }

        if (Environment.GetEnvironmentVariable("D2_COLL") == "1")
        {
            // The game's collision of the loaded rooms against the generated map: cells where they differ on walking (0x01),
            // per room, and the first few of them.
            var me = reader.ReadMainPlayer()!;
            var grid = bot.GridHere();
            foreach (var room in reader.ReadRoomCollisions())
            {
                var differ = new List<string>();
                var cells = 0;
                for (var y = room.Bounds.Y; y < room.Bounds.Bottom; y++)
                {
                    for (var x = room.Bounds.X; x < room.Bounds.Right; x++)
                    {
                        var p = new Point(x, y);
                        var open = (room[p] & 1) == 0;
                        cells++;
                        if (open != grid.IsWalkable(p))
                            differ.Add($"{x},{y} game {room[p]:X4} map {(grid.IsWalkable(p) ? "open" : "wall")}");
                    }
                }

                Console.WriteLine($"{room.Area} {room.Bounds.X},{room.Bounds.Y} {room.Bounds.Width}x{room.Bounds.Height}: {differ.Count} of {cells} differ{(differ.Count > 0 ? ": " + string.Join("; ", differ.Take(8)) : "")}");
            }

            return 0;
        }

        if (Environment.GetEnvironmentVariable("D2_LEVELS") == "1")
        {
            // Pointers to level structs (an id at +0x1F8 between 1 and 136, and a first room at +0x10) in the player's level
            // and in the act misc; then the list walked through each candidate next pointer.
            var me = reader.ReadPlayers().First(p => p.IsMainPlayer);
            var room2 = process.ReadPointer(process.ReadPointer(process.ReadPointer(me.Address + 0x38) + 0x20) + 0x18);
            var levelPtr = process.ReadPointer(room2 + 0x90);
            var actMisc = process.ReadPointer(process.ReadPointer(me.Address + 0x20) + 0x70);
            bool LooksLikeLevel(nuint l) => l > 0x10000 && l < 0x7FFFFFFFFFFF && process.ReadUInt32(l + 0x1F8) is > 0 and < 137;
            foreach (var (name, baseAddr, size) in new[] { ("level", levelPtr, 0x400), ("actmisc", actMisc, 0x1000) })
            {
                for (nuint off = 0; off < (nuint)size; off += 8)
                {
                    var ptr = process.ReadPointer(baseAddr + off);
                    if (ptr != levelPtr && LooksLikeLevel(ptr))
                        Console.WriteLine($"  {name} +0x{off:X}: level {process.ReadUInt32(ptr + 0x1F8)}");
                }
            }

            var firstLevel = process.ReadPointer(actMisc + 0x868);
            for (nuint off = 0; off < 0x400; off += 8)
            {
                var ptr = process.ReadPointer(firstLevel + off);
                if (LooksLikeLevel(ptr))
                    Console.WriteLine($"  first level +0x{off:X}: level {(AreaId)process.ReadUInt32(ptr + 0x1F8)}");
            }

            var chain = new List<string>();
            for (var l = process.ReadPointer(actMisc + 0x868); LooksLikeLevel(l) && chain.Count < 200; l = process.ReadPointer(l + 0x1B8))
                chain.Add($"{(AreaId)process.ReadUInt32(l + 0x1F8)}{(LooksLikeLevel(process.ReadPointer(l + 0x10)) ? "" : process.ReadPointer(l + 0x10) == 0 ? "(no rooms)" : "")}");
            Console.WriteLine($"chain: {string.Join(" ", chain)}");

            return 0;
        }

        if (Environment.GetEnvironmentVariable("D2_LEVELSCAN") == "1")
        {
            // The player's level (room2 +0x90): pointers in its first 0x400 bytes to something shaped like a map room (tile
            // position and size at +0x60/+0x68 inside the level's bounds); and in her room2, pointers to other such rooms.
            var me = reader.ReadPlayers().First(p => p.IsMainPlayer);
            var room1 = process.ReadPointer(process.ReadPointer(me.Address + 0x38) + 0x20);
            var room2 = process.ReadPointer(room1 + 0x18);
            var levelPtr = process.ReadPointer(room2 + 0x90);
            var bounds = bot.Act[me.Area].Bounds;
            bool LooksLikeRoom(nuint r)
            {
                if (r < 0x10000 || r > 0x7FFFFFFFFFFF)
                    return false;
                int x = (int)process.ReadUInt32(r + 0x60), y = (int)process.ReadUInt32(r + 0x64);
                int w = (int)process.ReadUInt32(r + 0x68), h = (int)process.ReadUInt32(r + 0x6C);
                return bounds.Contains(x, y) && w is > 0 and <= 64 && h is > 0 and <= 64;
            }

            Console.WriteLine($"level 0x{levelPtr:X} (id {process.ReadUInt32(levelPtr + 0x1F8)}), room2 0x{room2:X}");
            for (nuint off = 0; off < 0x400; off += 8)
            {
                var ptr = process.ReadPointer(levelPtr + off);
                if (LooksLikeRoom(ptr))
                    Console.WriteLine($"  level +0x{off:X}: room at {process.ReadUInt32(ptr + 0x60)},{process.ReadUInt32(ptr + 0x64)}");
            }

            for (nuint off = 0; off < 0x100; off += 8)
            {
                var ptr = process.ReadPointer(room2 + off);
                if (LooksLikeRoom(ptr))
                    Console.WriteLine($"  room2 +0x{off:X}: room at {process.ReadUInt32(ptr + 0x60)},{process.ReadUInt32(ptr + 0x64)}");
            }

            foreach (nuint next in new nuint[] { 0x38, 0x48 })
            {
                var walk = new List<string>();
                for (var r = process.ReadPointer(levelPtr + 0x10); LooksLikeRoom(r) && walk.Count < 80; r = process.ReadPointer(r + next))
                    walk.Add($"{process.ReadUInt32(r + 0x60)},{process.ReadUInt32(r + 0x64)}");
                Console.WriteLine($"  next +0x{next:X}: {walk.Count} rooms: {string.Join(" ", walk.Take(8))}");
            }

            return 0;
        }

        if (Environment.GetEnvironmentVariable("D2_ROOM2") == "1")
        {
            // The main player's map room (room1 +0x18): its first 0x100 bytes as ints, and for each pointer in it the first
            // 8 ints it points to (looking for the preset data: lvlprest row, file).
            var me = reader.ReadPlayers().First(p => p.IsMainPlayer);
            var room1 = process.ReadPointer(process.ReadPointer(me.Address + 0x38) + 0x20);
            var room2 = process.ReadPointer(room1 + 0x18);
            Console.WriteLine($"player at {me.Position}, room2 0x{room2:X}");
            for (nuint off = 0; off < 0x100; off += 8)
            {
                var lo = (int)process.ReadUInt32(room2 + off);
                var hi = (int)process.ReadUInt32(room2 + off + 4);
                var ptr = process.ReadPointer(room2 + off);
                var target = ptr > 0x10000 && ptr < 0x7FFFFFFFFFFF
                    ? string.Join(" ", Enumerable.Range(0, 8).Select(i => (int)process.ReadUInt32(ptr + (nuint)(i * 4))))
                    : "";
                Console.WriteLine($"  +0x{off:X2}: {lo} {hi}   {target}");
            }

            var preset = process.ReadPointer(room2 + 0x40);
            var map = process.ReadPointer(preset + 8);
            Console.WriteLine($"preset data: {string.Join(" ", Enumerable.Range(0, 8).Select(i => (int)process.ReadUInt32(preset + (nuint)(i * 4))))}");
            Console.WriteLine($"its map: {string.Join(" ", Enumerable.Range(0, 16).Select(i => (int)process.ReadUInt32(map + (nuint)(i * 4))))}");
            return 0;
        }

        if (Environment.GetEnvironmentVariable("D2_ROOM") == "1")
        {
            // Room1 of the main player (unit +0x38 path, +0x20 room): each pointer in its first 0x100 bytes whose target starts
            // with four ints that hold the player's subtile position as (x, y, width, height).
            var me = reader.ReadPlayers().First(p => p.IsMainPlayer);
            var path = process.ReadPointer(me.Address + 0x38);
            var room1 = process.ReadPointer(path + 0x20);
            Console.WriteLine($"player at {me.Position}, room1 0x{room1:X}");
            for (nuint off = 0; off < 0x100; off += 8)
            {
                var ptr = process.ReadPointer(room1 + off);
                if (ptr < 0x10000)
                    continue;
                var ints = Enumerable.Range(0, 12).Select(i => (int)process.ReadUInt32(ptr + (nuint)(i * 4))).ToArray();
                var hit = ints[0] <= me.Position.X && me.Position.X < ints[0] + ints[2] && ints[1] <= me.Position.Y && me.Position.Y < ints[1] + ints[3];
                Console.WriteLine($"  +0x{off:X2} -> 0x{ptr:X}: {string.Join(" ", ints)}{(hit ? "   <== holds the player" : "")}");
            }
            return 0;
        }

        if (Environment.GetEnvironmentVariable("D2_PLAYERS") == "1")
        {
            if (bot.PresetPosition(ObjectId.Bank) is { } bank && bot.Player().Position.DistanceTo(bank) > 8)
                await bot.WalkToAsync(bot.GridHere(), bank, arriveWithin: 5, fight: false, cancellationToken: cancellationToken);
            foreach (var p in reader.ReadPlayers())
                Console.WriteLine($"  {p.Name} id {p.Id.Value} main {p.IsMainPlayer} corpse {p.IsCorpse} at {p.Position} in {p.Area}, bytes 0x1A0..0x1AF: " +
                    string.Join(" ", process.ReadBytes(p.Address + 0x1A0, 16).Select(b => b.ToString("X2"))));
            bot.Screenshot("players");
            return 0;
        }

        if (Environment.GetEnvironmentVariable("D2_INV") == "1")
        {
            var inv = reader.ReadInventory();
            var carried = inv.Items.Where(i => i.Location == ItemLocation.Inventory).ToList();
            Console.WriteLine($"Gold {inv.Gold}, stash {inv.StashGold.Sum()}, free cells {TownChores.FreeCellsOf(carried)}, belt {inv.Belt.Items.Count}/{inv.Belt.Rows * 4}.");
            foreach (var item in carried)
                Console.WriteLine($"  {item.Quality} {item.Class} at {item.Position} {item.Info?.InventoryWidth}x{item.Info?.InventoryHeight}");
            Console.WriteLine($"Main player id {reader.ReadMainPlayer()!.Id.Value}. Item units:");
            foreach (var u in reader.ReadItemUnits(int.Parse(Environment.GetEnvironmentVariable("D2_TABLES") ?? "1")).Where(u => u.Where != 3))
                Console.WriteLine($"  {u.Class} {u.Id.Value} where {u.Where} owner {u.Owner} page {u.Page} flags 0x{u.Flags:X8} at {u.Position}");
            foreach (var group in inv.Items.GroupBy(i => i.Location))
                Console.WriteLine($"  {group.Key}: {group.Count()}");
            await InventoryPanel.OpenAsync(bot, cancellationToken: cancellationToken);
            bot.Screenshot("inventory");
            await InventoryPanel.CloseAsync(bot, cancellationToken: cancellationToken);
            return 0;
        }

        if (Environment.GetEnvironmentVariable("D2_STASHTABS") == "1")
        {
            // The gems and runes tabs (Reign of the Warlock): every carried rune and gem put on its tab, the stacks read, then
            // one Eth (or whatever rune is stacked) taken back out by a click on its slot.
            if (!reader.ReadMainPlayer()!.Area.IsTown())
                await bot.TravelToAsync(bot.Town, cancellationToken: cancellationToken);
            void Dump(string when)
            {
                Console.WriteLine($"-- {when}");
                var all = reader.ReadInventory().Items;
                foreach (var g in all.Where(i => i.Location == ItemLocation.SharedStash && i.Page >= 4).GroupBy(i => (i.Page, i.Class)))
                    Console.WriteLine($"  tab unit {g.Key.Page}: {g.Count()} {g.Key.Class} (ids {string.Join(" ", g.Select(i => i.Id.Value))}) quantity {g.First().GetStat(StatId.Quantity)}");
                Console.WriteLine($"  cursor: {string.Join(", ", all.Where(i => i.Location == ItemLocation.Cursor).Select(i => $"{i.Class} {i.Id.Value}"))}");
                Console.WriteLine($"  carried runes and gems: {string.Join(", ", all.Where(i => i.Location == ItemLocation.Inventory && StashPanel.StackTab(i) is not null).Select(i => i.Class))}");
            }
            // The raw bytes of each stacked unit, to find the count (an Emerald stack of 2 against the others' 1).
            foreach (var i in reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.SharedStash && i.Page >= 4))
                if (reader.ReadItemBytes(i.Id) is { } raw)
                {
                    Console.WriteLine($"== {i.Class} {i.Id.Value}");
                    Console.WriteLine($"  unit  {Convert.ToHexString(raw.Unit)}");
                    Console.WriteLine($"  data  {Convert.ToHexString(raw.Data)}");
                    Console.WriteLine($"  stats {Convert.ToHexString(raw.StatsEx)}");
                }
            if (!await StashPanel.OpenAsync(bot, cancellationToken: cancellationToken))
                return 1;
            var emerald = reader.ReadInventory().Items.FirstOrDefault(i => i.Location == ItemLocation.SharedStash && i.Class == ItemId.Emerald);
            if (emerald is not null)
            {
                await StashPanel.ShowTabAsync(bot, StashPanel.GemsTab, cancellationToken: cancellationToken);
                bot.Screenshot("gems tab");
                Console.WriteLine("Taking one Emerald out.");
                bot.Ui.ClickLeftPanel(StashPanel.SlotCentre(bot, emerald)!.Value);
                Clock.Sleep(TimeSpan.FromMilliseconds(600), "Main");
                Dump("clicked its slot");
                bot.Screenshot("gem taken");
                if (InventoryPanel.FreePlace(reader.ReadInventory().Items, 1, 1) is { } place)
                {
                    bot.Ui.ClickRightPanel(InventoryPanel.CentreOfCells(place, 1, 1));
                    Clock.Sleep(TimeSpan.FromMilliseconds(600), "Main");
                }
                Dump("put in the inventory");
            }
            Clock.Sleep(TimeSpan.FromMilliseconds(3000), "Main");
            return 0;
        }

        if (Environment.GetEnvironmentVariable("D2_SOCKETS") == "1")
        {
            // Read only: the socket count of every normal or superior weapon and armour near her (carried, stashed, on the
            // ground): the NumSockets stat as read, what the bot takes it for, and the fingerprint it is remembered by.
            foreach (var i in reader.ReadInventory().Items.Where(i => i.Quality is ItemQuality.Normal or ItemQuality.Superior && i.TypeCode is not null
                         && i.Info?.InventoryHeight >= 2 && i.Location is ItemLocation.Inventory or ItemLocation.Stash or ItemLocation.Ground or ItemLocation.Mercenary or ItemLocation.Equipped))
                Console.WriteLine($"{i.Location} {i.Quality} {i.Class} {i.Id.Value}: NumSockets read {i.GetStat(StatId.NumSockets)?.ToString() ?? "none"}, taken as {bot.Runewords.Sockets(i)}, socketed flag {i.IsSocketed}; {D2Dotnet.Automation.Items.RunewordPlanner.Fingerprint(i)}");
            return 0;
        }

        if (Environment.GetEnvironmentVariable("D2_BIND") == "1")
        {
            // (Stage 20 of docs/architecture.md: the one bind list, so Teleport too, as the bot binds it.)
            await bot.Hotkeys.EnsureBoundAsync(ClassCombat.SkillsToBind(bot), cancellationToken: cancellationToken);
        }

        if (Environment.GetEnvironmentVariable("D2_KEYS") == "1" || Environment.GetEnvironmentVariable("D2_BIND") == "1")
        {
            // The skills bound to keys, and the skills the character has.
            foreach (var binding in bot.Keys.Skills.Where(b => b.Skill != SkillId.None))
                Console.WriteLine($"  {binding.Skill} on {binding.Keys.Primary}/{binding.Keys.Secondary}");
            Console.WriteLine("Skills: " + string.Join(", ", reader.ReadMainPlayer()!.Skills.Select(s => $"{s.Key} {s.Value.Level}")));
            Console.WriteLine("Waypoints: " + string.Join(", ", reader.ReadMainPlayer()!.AvailableWaypoints));
            return 0;
        }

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
            else if (options.Run is { Length: > 0 } runSpec)
            {
                // A script over the library's GameAgent (stage 59): D2_RUN="act 2" completes Act 2 through the goal runner, her
                // corpse first as below.
                await bot.Death.RecoverAtStartAsync(cancellationToken: cancellationToken);
                bot.Corpses.RememberGear();
                return await AgentScript.RunAsync(quests.Agent, runSpec, cancellationToken: cancellationToken);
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
