// d2dotnet: the diagnostic commands (.claude/rules/design.md, stage 66). Usage: d2dotnet <command> [arguments]
// [--install <game folder>]; d2dotnet help lists them.
//   d2dotnet data ...   the game's files and tables (the install alone)
//   d2dotnet map ...    the generated maps of a seed (the install alone)
//   d2dotnet probe ...  read-only looks at the running game: no hook, no input, so beside a playing bot
//   d2dotnet re ...     the raw reverse-engineering probes (stage 67): those that only read run here, beside a playing bot;
//                       those that send input are the SampleBot's, started as `run` is
//   d2dotnet run ...    plays the game (goto, visit, home, chores, orifice, act, quest...): the SampleBot started with the
//                       command as its D2_RUN (--bot <SampleBot.exe> says where it is), which sends the input under its
//                       own single-instance lock
// A command that sends input itself takes the SampleBot's single-instance lock (none does: the SampleBot sends it).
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
