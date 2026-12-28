# Scopes and state

What the bot knows has one of three lifetimes, and no mutable static holds any of it: a test fails the build on one.

## The process

One service provider is built for one attached game, once the game is attached: which input is registered depends on whether
the hook went in. The roles are singletons of that provider, and so is what they learn in a run: the spots a walk found
blocked, the areas that were too hard, how fast their life falls.

## The game

Their class, their difficulty and their name are only known inside a game. [`CurrentGame`](xref:D2Dotnet.Extensions.DependencyInjection.CurrentGame) therefore opens a [`GameScope`](xref:D2Dotnet.Extensions.DependencyInjection.GameScope) on entering
one, with a [`CharacterContext`](xref:D2Dotnet.Automation.Characters.CharacterContext) and the [`CharacterProfile`](xref:D2Dotnet.Automation.Characters.CharacterProfile) for the class it read. The roles ask [`CurrentGame`](xref:D2Dotnet.Extensions.DependencyInjection.CurrentGame) for the profile each
time, rather than keep it, so a game with another character needs no new provider.

A new game is begun in steps. The [`IGameLifecycleHandler`](xref:D2Dotnet.Automation.Session.IGameLifecycleHandler)s run by `Order`, before the old one is left and after the new one is
entered:

| Order | Handler | Does |
| --- | --- | --- |
| -100 | [`GameScopeOnEntry`](xref:D2Dotnet.Extensions.DependencyInjection.GameScopeOnEntry) | Opens the new game's scope |
| 0 | [`PortalTracker`](xref:D2Dotnet.Automation.Town.PortalTracker), [`MercenaryService`](xref:D2Dotnet.Automation.Town.MercenaryService), [`RunewordPlanner`](xref:D2Dotnet.Automation.Items.RunewordPlanner), [`SellPolicy`](xref:D2Dotnet.Automation.Items.SellPolicy), and the roles that keep unit ids: [`LootCollector`](xref:D2Dotnet.Automation.Interaction.LootCollector), [`StashService`](xref:D2Dotnet.Automation.Town.StashService), [`TargetBlacklist`](xref:D2Dotnet.Automation.World.TargetBlacklist) and others | Forget what held for the old game only |
| 100 | [`SkillKeyBinder`](xref:D2Dotnet.Automation.Combat.SkillKeyBinder) | Binds their skills to keys |
| 200 | [`CorpsePickupHandler`](xref:D2Dotnet.Automation.Survival.CorpsePickupHandler) | Fetches a corpse left behind |

Unit ids are only good within one game: never keep one across it. A test fails on a role that keeps them and is not
forgotten with the game.

## A restart

The bot writes nothing down for its next run, so a bot started anew knows what the game tells it and learns the rest again:

- **Read from the game**: the quests done, the waypoints taken and Akara's reset in every difficulty, and the mercenary, their level and
  whether they live. The game holds the character's save ready in its memory, and
  [`GameReader.ReadSave`](xref:D2Dotnet.Memory.GameReader.ReadSave) reads it there. A reward still to be collected shows in the quests; a
  corpse left behind shows in a character who carries things and wears none.
- **Learned while it runs** (`D2Dotnet.Automation.Learned`), for each character and difficulty: what each kind of monster took of
  them, the areas and quests that were too hard, where to click on each kind of unit, how long the last mercenary lived, the last look
  round the shops. A restart forgets it, and the first minutes show it again.

Only what a person reads goes to the disk: the screenshots, the recordings of the last seconds and the log, in
`%LOCALAPPDATA%\D2Dotnet` ([`DataFolder`](xref:D2Dotnet.Automation.Diagnostics.DataFolder); the variable `D2DOTNET_DATA` names another
folder).

## One call

A walk and a fight each make an object of their own ([`WalkSession`](xref:D2Dotnet.Automation.Navigation.WalkSession), [`FightSession`](xref:D2Dotnet.Automation.Combat.FightSession)): the path, the tries, the casts. A walk
begun inside another, to a door in the way, has its own and cannot spoil the outer one's.

## The state of the game itself

[`IGameState`](xref:D2Dotnet.Automation.World.IGameState) reads each part of the game once per *generation*, and every input sent and every wait begins a new one. Between
two actions all roles see the same monsters; after a click nobody sees old ones.
