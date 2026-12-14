# Add a town task

A visit to town is a [`TownVisitProfile`](xref:D2Dotnet.Automation.Town.TownVisitProfile): a list of steps, each naming an [`ITownTask`](xref:D2Dotnet.Automation.Activities.ITownTask) (`Identify`, `Sell`, `BuyPotions`...). The
[`TownRoutine`](xref:D2Dotnet.Automation.Activities.TownRoutine) runs them in order. To add a task you write it, name it in a profile, and give both to the visits.

## Write the task

[!code-csharp[](../samples/HowTo/TownTaskSamples.cs#Task)]

`ShouldRun` gives its reason either way, in words a player would use: it is what the panel shows. Return
`TownTaskResult.Changed` when something she owns changed (an item bought), and the step's `IfChanged` follow-ups run.

## Put it in the visits

The library's list of tasks is fixed, so the visits get a routine of your own, with the library's tasks and yours:

[!code-csharp[](../samples/HowTo/TownTaskSamples.cs#Visits)]

A step that names a task the routine does not have fails the visit at once, before its first step. A task given later with
the same name replaces the earlier one, so this is also how to change one of the library's.

## Register it

[!code-csharp[](../samples/HowTo/TownTaskSamples.cs#Register)]

Everything that visits town asks [`ITownVisits`](xref:D2Dotnet.Automation.Town.ITownVisits): the preparation before a quest, the trip to sell when the inventory is full,
and [`GameAgent`](xref:D2Dotnet.Automation.GameAgent)'s `Town.VisitAsync`.

To only leave out or reorder steps, pass a [`TownVisitProfile`](xref:D2Dotnet.Automation.Town.TownVisitProfile) of your own to [`ITownVisits`](xref:D2Dotnet.Automation.Town.ITownVisits); no routine is needed.
