# Add a town task

A visit to town is a [`TownVisitProfile`](xref:D2Dotnet.Automation.Town.TownVisitProfile): a list of steps, each naming an [`ITownTask`](xref:D2Dotnet.Automation.Activities.ITownTask) (`Identify`, `Sell`, `BuyPotions`...). The
[`TownRoutine`](xref:D2Dotnet.Automation.Activities.TownRoutine) runs them in order. To add a task you write it, name it in a profile, and give both to the visits.

## Write the task

[!code-csharp[](../samples/HowTo/TownTaskSamples.cs#Task)]

`ShouldRun` gives its reason either way, in words a player would use: it is what the panel shows. Return
`TownTaskResult.Changed` when something the character owns changed (an item bought), and the step's `IfChanged` follow-ups run.

## Put it in the visits

The library's list of tasks is fixed, so the visits get a routine of your own, with the library's tasks and yours; the
handler of [`VisitTown`](xref:D2Dotnet.Automation.Town.VisitTown) runs whichever `TownRoutine` is registered:

[!code-csharp[](../samples/HowTo/TownTaskSamples.cs#Visits)]

A step that names a task the routine does not have fails the visit at once, before its first step. A task given later with
the same name replaces the earlier one, so this is also how to change one of the library's.

## Register it

[!code-csharp[](../samples/HowTo/TownTaskSamples.cs#Register)]

Everything that visits town sends the command [`VisitTown`](xref:D2Dotnet.Automation.Town.VisitTown) through Wolverine's
`IMessageBus`: the preparation before a quest, the trip to sell when the inventory is full, and
[`GameAgent`](xref:D2Dotnet.Automation.GameAgent)'s `Town.VisitAsync`.

Each of them sends the library's profiles, so a task of yours runs in their visits when it replaces one of the library's
by name; your own activities send a profile that names it (`new VisitTown(MyTownVisits.Full)`). To only leave out or
reorder steps, send `VisitTown` with a [`TownVisitProfile`](xref:D2Dotnet.Automation.Town.TownVisitProfile) of your own;
no routine is needed.
