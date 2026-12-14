# D2Dotnet architecture: the library knows HOW, the bot says WHAT

This is the design a team implements from. It replaces the SampleBot's god class (`Bot.cs`, 5,146 lines) and its
static state with a layered automation library. A bot written on that library states only what it wants: complete
every quest on every difficulty, with any character class. The library supplies the methods that do it (walk to an
NPC, obtain a runeword, complete an act) and the strategy roles a user can replace through dependency injection.

The design starts from the proposal the judges scored highest overall, the five-layer one. It takes in the best
ideas of the supervisor-first and incremental proposals and fixes every flaw the judges found. The section
[What changed from the proposals](architecture/proposals.md) lists each flaw and its fix.

The sections have a page each. (Comments in the code that say "section 5.3" or "stage 41" of this document mean the numbers here.)

## 1. Goals

What the design is for, and how each goal is measured. [Read it](architecture/goals.md).

## 2. Principles

The rules every part keeps. [Read it](architecture/principles.md).

## 3. Projects and namespaces

Which project holds what, and the five layers in namespaces. [Read it](architecture/projects.md).

- <a id="31-projects"></a>[3.1 Projects](architecture/projects.md#31-projects)
- <a id="32-the-layers-and-their-namespaces"></a>[3.2 The layers and their namespaces](architecture/projects.md#32-the-layers-and-their-namespaces)

## 4. The public API a bot writer sees

What a bot writer sees: a whole bot, GameAgent, a quest, a strategy. [Read it](architecture/public-api.md).

- <a id="41-a-whole-bot-for-any-class"></a>[4.1 A whole bot for any class](architecture/public-api.md#41-a-whole-bot-for-any-class)
- <a id="42-the-easy-methods-gameagent"></a>[4.2 The easy methods: `GameAgent`](architecture/public-api.md#42-the-easy-methods-gameagent)
- <a id="43-writing-a-quest"></a>[4.3 Writing a quest](architecture/public-api.md#43-writing-a-quest)
- <a id="44-injecting-a-strategy"></a>[4.4 Injecting a strategy](architecture/public-api.md#44-injecting-a-strategy)

## 5. Strategy interfaces

Every role, layer by layer, with its members and its default. [Read it](architecture/strategy-interfaces.md).

- <a id="51-l1-world"></a>[5.1 L1 World](architecture/strategy-interfaces.md#51-l1-world)
- <a id="52-l2-steps"></a>[5.2 L2 Steps](architecture/strategy-interfaces.md#52-l2-steps)
- <a id="53-class-roles-l3-composed-from-the-profile"></a>[5.3 Class roles (L3, composed from the profile)](architecture/strategy-interfaces.md#53-class-roles-l3-composed-from-the-profile)
- <a id="54-item-town-and-survival-policies-l3"></a>[5.4 Item, town and survival policies (L3)](architecture/strategy-interfaces.md#54-item-town-and-survival-policies-l3)
- <a id="55-navigation-l3"></a>[5.5 Navigation (L3)](architecture/strategy-interfaces.md#55-navigation-l3)
- <a id="56-activities-and-goals-l4-l5"></a>[5.6 Activities and goals (L4, L5)](architecture/strategy-interfaces.md#56-activities-and-goals-l4-l5)
- <a id="57-cross-cutting"></a>[5.7 Cross-cutting](architecture/strategy-interfaces.md#57-cross-cutting)
- <a id="58-options-records-not-interfaces"></a>[5.8 Options records, not interfaces](architecture/strategy-interfaces.md#58-options-records-not-interfaces)
- <a id="59-defaults-per-class"></a>[5.9 Defaults per class](architecture/strategy-interfaces.md#59-defaults-per-class)

## 6. Any character class

The character profile, the builds of all eight classes, fighting and moving without Teleport. [Read it](architecture/any-class.md).

- <a id="61-the-profile"></a>[6.1 The profile](architecture/any-class.md#61-the-profile)
- <a id="62-builds-for-all-eight-classes-data-from-maxroll-s16"></a>[6.2 Builds for all eight classes (data, from Maxroll S16)](architecture/any-class.md#62-builds-for-all-eight-classes-data-from-maxroll-s16)
- <a id="63-combat-roles"></a>[6.3 Combat roles](architecture/any-class.md#63-combat-roles)
- <a id="64-movement-without-teleport"></a>[6.4 Movement without Teleport](architecture/any-class.md#64-movement-without-teleport)
- <a id="65-buffs-summons-mercenary"></a>[6.5 Buffs, summons, mercenary](architecture/any-class.md#65-buffs-summons-mercenary)

## 7. Supervisor and cancellation

Interrupts, cancellation, and when the class is known. [Read it](architecture/supervisor.md).

- <a id="71-the-pieces"></a>[7.1 The pieces](architecture/supervisor.md#71-the-pieces)
- <a id="72-interrupts-and-cancellation"></a>[7.2 Interrupts and cancellation](architecture/supervisor.md#72-interrupts-and-cancellation)
- <a id="73-scopes-and-when-the-class-is-known"></a>[7.3 Scopes and when the class is known](architecture/supervisor.md#73-scopes-and-when-the-class-is-known)

## 8. State

What lives for the process, the character and one game. [Read it](architecture/state.md).

- <a id="81-process-singletons"></a>[8.1 Process singletons](architecture/state.md#81-process-singletons)
- <a id="82-character-state-outlives-a-game"></a>[8.2 Character state (outlives a game)](architecture/state.md#82-character-state-outlives-a-game)
- <a id="83-the-games-cleared-on-entering-a-new-one-unit-ids-are-only-valid-within-one-game"></a>[8.3 The game's (cleared on entering a new one; unit ids are only valid within one game)](architecture/state.md#83-the-games-cleared-on-entering-a-new-one-unit-ids-are-only-valid-within-one-game)

## 9. The SampleBot after

The bot that is left when the library knows how. [Read it](architecture/samplebot.md).

## 10. The whole system

The full diagram, and how a run goes. [Read it](architecture/whole-system.md).

## 11. Docs site and README

What the site and the README hold. [Read it](architecture/docs-site.md).

## 12. Migration plan

The rules for every stage, and the log of all of them. [Read it](architecture/migration.md).

- <a id="121-rules-for-every-stage"></a>[12.1 Rules for every stage](architecture/migration.md#121-rules-for-every-stage)
- <a id="122-stages"></a>12.2 Stages:
  [1 to 6, safety net](architecture/log/a-safety-net.md),
  [7 to 13, projects and facts](architecture/log/b-projects-and-facts.md),
  [14 to 16, plumbing that removes statics, behaviour unchanged](architecture/log/c-plumbing.md),
  [17 to 22, input and steps](architecture/log/d-input-and-steps.md),
  [23 to 39, actions](architecture/log/e-actions.md),
  [40 to 50, any class](architecture/log/f-any-class.md),
  [51 to 64, activities and goals](architecture/log/g-activities-and-goals.md),
  [65 to 71, host, tools, overlay, cleanup](architecture/log/h-host-tools-overlay.md)
- <a id="123-order-and-parallel-work"></a>[12.3 Order and parallel work](architecture/migration.md#123-order-and-parallel-work)

## 13. What changed from the proposals

Each flaw found in the proposals, and its fix. [Read it](architecture/proposals.md).
