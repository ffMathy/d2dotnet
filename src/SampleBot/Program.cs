// A bot that plays the game's quests, offline, from the character's current state: every quest of the five acts, each
// difficulty in turn (.claude/rules/design.md). Usage: dotnet run [-- [<flag>] [<D2R folder>]]; the flags are BotOptions'.
// The clicks and keys are sent to the game window, so the game can be in the background and unfocused, and the game is
// told the aim and Shift by hooks of GetCursorPos and GetKeyState in it: the mouse pointer is never moved.
// Press End to stop the bot (Ctrl+C stops the host, and the run with it). The exit codes: 0 done, 1 not started or
// stopped by the host, 2 stopped or fled, 4 hung. Here it is only put together: BotOptions, GoalHost, SampleBotServices.
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

[assembly: System.Runtime.Versioning.SupportedOSPlatform("windows")]

if (args is ["--help" or "-h" or "help", ..])
{
    Console.WriteLine(new StreamReader(typeof(BotOptions).Assembly.GetManifestResourceStream("README.md")!).ReadToEnd()); // (which it carries)
    return 0;
}

// The timer at 1 ms and no system sleep while the character plays (section 8.1), made here on the main thread, which lives as long
// as the process: the system's state is its thread's, and the run goes on pool threads.
using var tuning = new ProcessTuning();

// No raw arguments to the host: AddCommandLine alone would take the word after a flag as its value (BotOptions.Arguments).
var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { Args = [] });
// The bot's lines are its own (the ActivityLog: the console and the overlay); the host's ("Application started...") are not shown.
builder.Logging.ClearProviders();
builder.Configuration
    .AddInMemoryCollection(BotOptions.FromEnvironment(Environment.GetEnvironmentVariable))
    .AddCommandLine(BotOptions.Arguments(args), BotOptions.Switches);   // --trail, --plan, --record keep their names
builder.Services
    .AddSingleton(builder.Configuration.GetSection(BotOptions.Section).Get<BotOptions>() ?? new())
    // The run's exception is the process's (GoalHost.ExitCodeAsync throws it again), not the host's to log and swallow.
    .Configure<HostOptions>(o => o.BackgroundServiceExceptionBehavior = BackgroundServiceExceptionBehavior.Ignore)
    // Enters the game and plays (the game's own provider is made there once the game is attached).
    .AddSingleton<GoalHost>()
    .AddHostedService(sp => sp.GetRequiredService<GoalHost>());
builder.ConfigureContainer(new DefaultServiceProviderFactory(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true }));

var host = builder.Build();
var goals = host.Services.GetRequiredService<GoalHost>();
await host.RunAsync();                                                  // (disposes the host as it ends)
return await goals.ExitCodeAsync();                                     // 0 done, 1 not started or stopped, 2 stopped or fled
