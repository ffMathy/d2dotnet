// Stage 16 of docs/architecture.md: the stop and the death are the library's interrupts, thrown by the heartbeat's
// guards; their old names stay as aliases, so every throw and catch of the SampleBot keeps compiling unchanged.
// BotStopped: the bot stopped on purpose, with the reason.
global using BotStopped = D2Dotnet.Automation.World.AutomationStoppedException;
// Died: the character died, here (see Bot.Respawn).
global using Died = D2Dotnet.Automation.World.CharacterDiedException;
using D2Dotnet;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using D2Dotnet.Memory;
using D2Dotnet.Screen;

/// <summary>Life is low and nothing is left to drink: the bot retreats to town (see <see cref="Bot.Retreat"/>).</summary>
internal sealed class LowLife(string reason) : Exception(reason);

/// <summary>An errand in town (selling, repairs): the bot goes by town portal and comes back (see <see cref="Bot.Retreat"/>).</summary>
internal sealed class NeedTown(string reason) : Exception(reason);

/// <summary>Something too dangerous for the character is near: the bot leaves the area (see <see cref="Bot.IsDeadly"/>).</summary>
internal sealed class TooDangerous(string reason) : Exception(reason);

/// <summary>The bot could not get past something on the way (see <see cref="Bot.WalkTo"/>).</summary>
internal sealed class Stuck(string reason) : BotStopped(reason);
