// A bot that plays the game's quests, offline, from the character's current state (see PLAN.md; it knows Den of Evil
// and Sisters' Burial Grounds so far). Usage: dotnet run [-- [--plan | --check-input] [<D2R folder>]].
//   --plan         prints the quests the bot knows and their state, and sends no input.
//   --check-input  checks moving, clicking and casting from the Rogue Encampment or the Blood Moor.
//   --spend-points spends the unspent stat and skill points by the class's build, and stops.
//   --new-game     saves and exits, and starts a new game on Normal with the same character.
//   --town         goes to town and does the town chores: stash gold, identify, wear upgrades, sell, buy potions.
//   --screenshot   saves a picture of the game window (also taken when the bot is stuck, gives up, dies or stops).
//   --record       writes down what the bot reads of the game and the input it sends, as JSON lines under
//                  %LOCALAPPDATA%\D2Dotnet\recordings, for replaying in tests (SnapshotRecorder).
//   --trail        a screenshot every 3 seconds and at each key moment, under screenshots\trail.
// The clicks and keys are sent to the game window, so the game can be in the background and unfocused, and the game is
// told the aim and Shift by hooks of GetCursorPos and GetKeyState in it: the mouse pointer is never moved.
// Press End to stop the bot (Ctrl+C stops the host, and the run with it).
//
// Stage 65 of docs/architecture.md, section 9: the composition root is the Generic Host. The options come from the
// configuration (the command line by its old flag names, D2_RUN and D2_HANG); the GoalHost plays the run (Program.cs's,
// moved verbatim into GoalHost.Run.cs) and the watchdogs and the screenshot trail are hosted services started with the
// bot. The exit codes are kept: 0 done, 1 not started or stopped by the host, 2 stopped or fled.
using System.Runtime.Versioning;
using D2Dotnet.Automation.Windows;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

[assembly: SupportedOSPlatform("windows")]

// The timer at 1 ms and no system sleep while she plays (section 8.1), made here on the main thread, which lives as long
// as the process: the system's state is its thread's, and the run goes on pool threads.
using var tuning = new ProcessTuning();

// No raw arguments to the host: AddCommandLine alone would take the word after a flag as its value (BotOptions.Arguments).
var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { Args = [] });
// The bot's lines are its own (Bot.Log: the console and the overlay); the host's ("Application started...") are not shown.
builder.Logging.ClearProviders();
builder.Configuration
    .AddInMemoryCollection(BotOptions.FromEnvironment(Environment.GetEnvironmentVariable))
    .AddCommandLine(BotOptions.Arguments(args), BotOptions.Switches);   // --trail, --plan, --record keep their names
var options = builder.Configuration.GetSection(BotOptions.Section).Get<BotOptions>() ?? new();

builder.Services
    .AddSingleton(options)
    .AddSingleton<RunningBot>()
    // The run's exception is the process's (GoalHost.ExitCodeAsync throws it again), not the host's to log and swallow.
    .Configure<HostOptions>(o => o.BackgroundServiceExceptionBehavior = BackgroundServiceExceptionBehavior.Ignore)
    // The watchers first: each is ready (RunningBot.OnStarted) before the GoalHost makes the bot.
    .AddHostedService<Watchdog>()
    .AddHostedService<HangProbe>()
    .AddHostedService<IdleMonitor>()
    .AddHostedService<ProofTrailService>()
    // Enters the game and plays (the game's own provider, its bot and quests, are made there once she is in a game).
    .AddSingleton<GoalHost>()
    .AddHostedService(sp => sp.GetRequiredService<GoalHost>());
builder.ConfigureContainer(new DefaultServiceProviderFactory(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true }));

// (RunAsync disposes the host as it ends.)
var host = builder.Build();
var goals = host.Services.GetRequiredService<GoalHost>();
await host.RunAsync();
return await goals.ExitCodeAsync();                                     // 0 done, 1 not started or stopped, 2 stopped or fled
