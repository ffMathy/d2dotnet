// d2dotnet: the diagnostic commands (docs/architecture.md, stage 66). Usage: d2dotnet <command> [arguments]
// [--install <game folder>]; d2dotnet help lists them.
//   d2dotnet data ...   the game's files and tables (the install alone)
//   d2dotnet map ...    the generated maps of a seed (the install alone)
//   d2dotnet probe ...  read-only looks at the running game: no hook, no input, so beside a playing bot
// A command that sends input takes the SampleBot's single-instance lock (none does yet: stage 67's `run` and `re`).
// Ctrl+C stops the command.
using System.Runtime.Versioning;
using D2Dotnet.Tools;

[assembly: SupportedOSPlatform("windows")]

using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    stop.Cancel();
};

var runner = new DiagnosticCommandRunner(DiagnosticCommands.All(), new MutexSingleInstanceLock());
return await runner.RunAsync(args, install => new DiagnosticContext(Console.Out, Console.Error, install), Console.Out, stop.Token);
