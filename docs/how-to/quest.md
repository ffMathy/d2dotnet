# Write a quest with `QuestSteps`

A quest is a [`QuestActivity`](xref:D2Dotnet.Automation.Quests.QuestActivity): which quest it is, and its steps. [`QuestSteps`](xref:D2Dotnet.Automation.Quests.QuestSteps) chains the steps most quests share, each a call
into the same roles the rest of the bot uses.

## Write it

[!code-csharp[](../samples/HowTo/Quests.cs#Quest)]

- `IsDone` is read from the quest log by default (the goal met, only a reward left). Override it when the log does not say.
- The goal runner collects from `RewardGivers` on its next stop in their town.
- Below `MinimumLevel` the character levels first.
- A step that fails throws, and the goal runner tries the quest again: do not catch it. A quest must therefore be able to
  begin anywhere, in town or half done. [Safe points and interrupts](../explanation/safe-points-and-interrupts.md) explains why.

## The steps

| Step | What it does |
| --- | --- |
| `Travel`, `TravelToTown` | To an area, by waypoint, portal and warps, fighting on the way |
| `Locate`, `ClearAroundLocated`, `ClearAround` | Where the map places an object, and the fight round it |
| `Interact`, `InteractWithLocated` | An object clicked until something holds |
| `VisitAllPresets` | Every object of a kind, nearest first (the seals) |
| `KillBoss` | A boss found and fought until dead |
| `PickUp`, `FetchFrom` | The loot; a quest item out of its container |
| `Transmute`, `Wield`, `PutBackWeapon` | The cube; a quest weapon worn for a moment |
| `TakeObjectPortal`, `DeliverTo` | Through a portal; to an NPC, talked to |
| `Do`, `Say`, `Proof` | A step of your own; a log line; a screenshot |
| `FailingWith` | Which exception a failed step throws |

Nothing runs until `RunAsync`, which awaits the steps in order.

Two shapes cover the most common quests whole: [`ClearAreaQuest`](xref:D2Dotnet.Automation.Quests.ClearAreaQuest) (kill who the quest is about, then report) and [`FetchQuest`](xref:D2Dotnet.Automation.Quests.FetchQuest)
(an item out of its container):

[!code-csharp[](../samples/HowTo/Quests.cs#Shape)]

## Run it

In the goal, placed among the library's activities:

[!code-csharp[](../samples/HowTo/Quests.cs#Register)]

Both quests check the same quest log, so once yours is done the library's is skipped. Or from a script:

[!code-csharp[](../samples/HowTo/Quests.cs#Run)]

An errand that is no quest of the game (a farm run, a level cleared) implements [`IActivity`](xref:D2Dotnet.Automation.Activities.IActivity) itself, and joins the goal the
same way.
