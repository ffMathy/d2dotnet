// Stage 16 of docs/architecture.md: the stop and the death are the library's interrupts, thrown by the heartbeat's
// guards; their old names stay as aliases, so every throw and catch of the SampleBot keeps compiling unchanged.
// BotStopped: the bot stopped on purpose, with the reason.
global using BotStopped = D2Dotnet.Automation.World.AutomationStoppedException;
// Died: the character died, here (see Bot.Respawn).
global using Died = D2Dotnet.Automation.World.CharacterDiedException;
// Stage 25: life too low and an errand in town are the library's interrupts too, thrown by its SurvivalCheck.
// LowLife: life is low and nothing is left to drink: out of the game (see Bot.ExitAndRetry).
global using LowLife = D2Dotnet.Automation.World.LowLifeException;
// NeedTown: an errand in town (healing, selling, repairs): the bot goes by town portal and comes back (see Bot.Retreat).
global using NeedTown = D2Dotnet.Automation.World.NeedTownException;
// Stage 30: Stuck: the bot could not get past something on the way (thrown by the library's Walker, see Bot.WalkTo).
global using Stuck = D2Dotnet.Automation.World.NavigationStuckException;
using D2Dotnet;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using D2Dotnet.Memory;
using D2Dotnet.Screen;

/// <summary>Something too dangerous for the character is near: the bot leaves the area (see <see cref="Bot.IsDeadly"/>).</summary>
internal sealed class TooDangerous(string reason) : Exception(reason);

