# Getting started

This builds a bot that enters an offline game with the character you played last and plays its quests, whichever class it
is. To play another, set [`CharacterChoice`](xref:D2Dotnet.Automation.Session.CharacterChoice) in the services: a name
picks that offline character at the character selection, and a class with it makes them as a new offline character when
the character has no save yet ([`GameEntry.CreateOfflineCharacterAsync`](xref:D2Dotnet.Automation.Session.GameEntry.CreateOfflineCharacterAsync*)). The class is read from the game, and its [profile](how-to/class-profile.md) says how it fights, spends its points and
fills its belt.

## What you need

- Windows, with Diablo II: Resurrected installed, and a character for offline play.
- The [.NET 10 SDK](https://dotnet.microsoft.com/download).
- The repository: the packages are previews, and not on nuget.org yet.

> [!CAUTION]
> Do not use this online. On Battle.net it will most likely get your account banned at once. Use it only offline, in
> single player, where no other player can be hurt or cheated.
>
> The bot checks: it only plays a character whose save file is on this computer (an online one's is on Battle.net's servers),
> and says why it stops otherwise. That is no protection: attaching already puts the input hook into the game that runs,
> so never start it with the game signed in to an online character.

## The project

A console project beside the repository:

```shell
git clone https://github.com/ffMathy/d2dotnet
dotnet new console -n MyBot
```

In `MyBot/MyBot.csproj`, set the target to Windows, as the input to the game is Windows only:

```xml
<TargetFramework>net10.0-windows</TargetFramework>
```

Then reference the packages (the other two come with these):

```shell
dotnet add MyBot reference d2dotnet/src/D2Dotnet.Automation.Windows d2dotnet/src/D2Dotnet.Extensions.DependencyInjection
dotnet add MyBot package Microsoft.Extensions.DependencyInjection
```

## The bot

[!code-csharp[](samples/HowTo/GettingStarted.cs#Usings)]

In an async method that returns the exit code and takes a `CancellationToken`, such as
`static async Task<int> RunAsync(CancellationToken cancellationToken)`, called from `Main`:

[!code-csharp[](samples/HowTo/GettingStarted.cs#Bot)]

What it does, in order:

1. `GameInstall.Open` reads the game's files: its tables and what the [map generator](maps.md) needs.
2. `GameAttachment.Attach` finds the running game, or starts it, and installs the input hook. It returns null when there is
   nothing to play with, and says why on the console.
3. The container gets the log, the install, the attached game and the library's roles. `AddD2Automation` only adds what is
   not registered yet, so whatever you register before it is kept.
4. `GameEntrance` goes from the title screen or the character selection into a game.
5. `OpenGameScope` reads the class and picks its profile. `BeatOn` makes every wait of the bot a
   [safe point](explanation/safe-points-and-interrupts.md): the End key, a death or a stall is noticed during it.
6. `QuestRunner` runs the goal: without one of yours, every quest of the difficulty, side quests included, then the next
   difficulty. [A goal of your own](xref:D2Dotnet.Automation.Goals.IGoal), registered before `AddD2Automation`, ends the run
   when nothing is left to do for it.

Press **End** to stop it: the run ends in an `AutomationStoppedException` whose message says so, as it does when it gives up
(after 30 deaths, or 300 tries at one quest). You keep the mouse and the keyboard, and the game may be behind other windows.

## Which classes

Every class has a built-in profile that has played every quest of Normal; the Fire Sorceress is the one played most. A profile
of your own that is not proven yet can be marked as a preview
([`CharacterProfile`](xref:D2Dotnet.Automation.Characters.CharacterProfile)'s `Preview`), which is logged when the game begins.

| Class | Profile |
| --- | --- |
| Sorceress | `Profiles.FireSorceress` |
| Paladin | `Profiles.Hammerdin` |
| Necromancer | `Profiles.BoneNecro` |
| Barbarian | `Profiles.WarCryBarb` |
| Amazon | `Profiles.Javazon` |
| Druid | `Profiles.WindDruid` |
| Assassin | `Profiles.Trapsin` |
| Warlock | `Profiles.AbyssWarlock` |

## What next

- Change how it fights: [an attack strategy](how-to/attack-strategy.md) or [a class profile](how-to/class-profile.md).
- Tell it what to do yourself: [a script with `GameAgent`](how-to/game-agent.md).
- See a whole program: the repository's [SampleBot](https://github.com/ffMathy/d2dotnet/tree/main/src/SampleBot), with
  options, the overlay, screenshots and the watchers that log an idle or hung bot.
