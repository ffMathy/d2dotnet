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

## The disk

What must survive a restart is in a store: the waypoints the character has, where to click on each kind of unit, a corpse not yet
fetched, a weapon taken off for a quest, the areas and quests that were too hard. They are small files in `%LOCALAPPDATA%\D2Dotnet`
([`DataFolder`](xref:D2Dotnet.Automation.Persistence.DataFolder); the variable `D2DOTNET_DATA` names another folder), keyed by character and difficulty where the thing is.

A restarted bot goes on where it was, because the quest log and the stores say what is done. For what your bot learns,
[`JsonFileStore`](xref:D2Dotnet.Automation.Persistence.JsonFileStore) keeps a value per [`StoreKey`](xref:D2Dotnet.Automation.Persistence.StoreKey):

[!code-csharp[](../samples/Roles/SessionRoles.cs#IPersistentStore)]

## One call

A walk and a fight each make an object of their own ([`WalkSession`](xref:D2Dotnet.Automation.Navigation.WalkSession), [`FightSession`](xref:D2Dotnet.Automation.Combat.FightSession)): the path, the tries, the casts. A walk
begun inside another, to a door in the way, has its own and cannot spoil the outer one's.

## The state of the game itself

[`IGameState`](xref:D2Dotnet.Automation.World.IGameState) reads each part of the game once per *generation*, and every input sent and every wait begins a new one. Between
two actions all roles see the same monsters; after a click nobody sees old ones.
