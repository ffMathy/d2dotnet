# The layers

The automation is five layers in one package. Each uses the ones below it and never the ones above; a test
(`LayeringTests`) keeps it so.

```mermaid
flowchart TD
    G["Goals: what she is after"] --> A["Activities: quests, town visits, levelling, farming"]
    A --> X["Actions: moving, fighting, surviving, shopping"]
    X --> S["Steps: one click, key or cast"]
    S --> W["World: the game as read, the clock, the heartbeat"]
    W --> L["D2Dotnet: files, maps, memory"]
```

| Layer | Namespaces | Examples |
| --- | --- | --- |
| Goals | `Goals` | [`GoalRunner`](xref:D2Dotnet.Automation.Goals.GoalRunner), [`IGoal`](xref:D2Dotnet.Automation.Goals.IGoal), [`IActivitySelector`](xref:D2Dotnet.Automation.Goals.IActivitySelector) |
| Activities | `Activities`, `Quests`, `Farming` | [`IActivity`](xref:D2Dotnet.Automation.Activities.IActivity), [`QuestActivity`](xref:D2Dotnet.Automation.Quests.QuestActivity), [`TownRoutine`](xref:D2Dotnet.Automation.Activities.TownRoutine) |
| Actions | `Movement`, `Navigation`, `Interaction`, `Combat`, `Survival`, `Town`, `Items`, `Session`, `Build` | [`IWalker`](xref:D2Dotnet.Automation.Navigation.IWalker), [`FightEngine`](xref:D2Dotnet.Automation.Combat.FightEngine), [`ISurvivalPolicy`](xref:D2Dotnet.Automation.Survival.ISurvivalPolicy) |
| Steps | `Steps`, `Steps.Panels` | [`IUnitTargeter`](xref:D2Dotnet.Automation.Steps.IUnitTargeter), [`ISkillCaster`](xref:D2Dotnet.Automation.Steps.ISkillCaster), [`IGameInput`](xref:D2Dotnet.Automation.Steps.IGameInput) |
| World | `World` | [`IGameState`](xref:D2Dotnet.Automation.World.IGameState), [`IGameClock`](xref:D2Dotnet.Automation.World.IGameClock), [`IHeartbeat`](xref:D2Dotnet.Automation.World.IHeartbeat) |

`Characters` (the profiles), `Diagnostics` and `Persistence` serve every layer, and [`GameAgent`](xref:D2Dotnet.Automation.GameAgent) stands on top of them all.

## Asking upward

Sometimes a lower layer needs what a higher one does: a panel needs an NPC's dialog open, a walk needs a pack fought. It
does not reach up. It declares a small interface in its own layer ([`INpcDialogOpener`](xref:D2Dotnet.Automation.Steps.Panels.INpcDialogOpener), [`INearbyFight`](xref:D2Dotnet.Automation.Combat.INearbyFight)), which the higher one
implements. That is why many role interfaces have one or two members: each is exactly what one consumer asks.

## Roles

A *role* is an interface with a default. `AddD2Automation` registers every default with `TryAdd`, so a registration made
before it wins. How far that reaches depends on the role, and each interface's remarks say it:

- **Most are replaced by their interface**, and every consumer takes yours: the policies, the strategies, the stores.
- **Some only in part**: a few services use more of a class than its interface has and keep the library's. Registering the
  class itself, made with your parts, reaches those too.
- **Two are lists**, replaced whole: her ways of moving (`IReadOnlyList<IMobility>`) and what is done round a new game
  (`IReadOnlyList<IGameLifecycleHandler>`).
- **Fixed lists live inside one class**: the rules of a fight, the ways out of a stall, the boss tactics, the tasks of a
  town visit. To add to one, register the class that holds it ([`FightEngine`](xref:D2Dotnet.Automation.Combat.FightEngine), [`Walker`](xref:D2Dotnet.Automation.Navigation.Walker), [`BossFighter`](xref:D2Dotnet.Automation.Combat.BossFighter), [`TownRoutine`](xref:D2Dotnet.Automation.Activities.TownRoutine)) with
  your list.
- **An activity** joins the goal as a [`PlacedActivity`](xref:D2Dotnet.Automation.Goals.PlacedActivity), and the goal itself is an [`IGoal`](xref:D2Dotnet.Automation.Goals.IGoal).

## Why the input is its own package

`D2Dotnet.Automation` runs on any system: it sends input only through [`IGameInput`](xref:D2Dotnet.Automation.Steps.IGameInput) and [`IUnitTargeter`](xref:D2Dotnet.Automation.Steps.IUnitTargeter). The Windows package
implements them with window messages and a hook inside the game, so the game plays in the background while you keep the mouse
and keyboard. No code in the repository may call an API that moves the real pointer, types or takes the focus; an analyzer
fails the build on it.

Units are never searched for on the screen. The unit she acts on is written into the game as the one under the cursor while
the click goes, so the click lands wherever the cursor is.
