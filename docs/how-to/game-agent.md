# Use `GameAgent` from a script

[`GameAgent`](xref:D2Dotnet.Automation.GameAgent) is the library behind one object, its methods grouped by noun: `agent.Travel`, `agent.Combat`, `agent.Town`... Each
is the call the goal runner's own activities make, so a script plays as the bot does. Resolve it from the container of
[Getting started](../getting-started.md), in place of the `QuestRunner`.

## Look

`State` only reads. Nothing is clicked:

[!code-csharp[](../samples/HowTo/AgentScripts.cs#Look)]

## Act

[!code-csharp[](../samples/HowTo/AgentScripts.cs#Runs)]

| Noun | Methods |
| --- | --- |
| `Travel` | `ToAsync`, `WalkToAsync` (an NPC), `WalkUpToAsync` (a spot) |
| `Npcs` | `TalkToAsync` |
| `Combat` | `ClearAreaAsync`, `KillAsync` |
| `Items` | `PickUpNearbyAsync` |
| `Town` | `VisitAsync`, `PortalHomeAsync`, `PortalBackAsync`, `RetreatAsync` |
| `Runewords` | `Best`, `ObtainAsync`, `ObtainBestAsync` |
| `Quests`, `Acts` | `CompleteAsync` |
| `Session` | `NewGameAsync` |

To town in the middle of a level, and back through the same portal:

[!code-csharp[](../samples/HowTo/AgentScripts.cs#TownAndBack)]

## Larger errands

[!code-csharp[](../samples/HowTo/AgentScripts.cs#Goals)]

## Interrupts

The methods under the nouns that do one thing (`Travel`, `Combat`, `Items`, `Town`...) throw an
[`AutomationInterruptedException`](xref:D2Dotnet.Automation.World.AutomationInterruptedException) when the game gets in the way: low life, a death, no way through. A script that calls them
handles that itself, or ends.

`Quests`, `Acts`, `Runewords`, `RunAsync` and `RunGoalAsync` go through the [`GoalRunner`](xref:D2Dotnet.Automation.Goals.GoalRunner), which recovers: the character retreats, comes
back to life, fetches their corpse, and tries again. To have that round a script, make it an [`IActivity`](xref:D2Dotnet.Automation.Activities.IActivity) and pass it to
`RunAsync`, or list several in an [`IGoal`](xref:D2Dotnet.Automation.Goals.IGoal):

[!code-csharp[](../samples/HowTo/AgentScripts.cs#Goal)]
