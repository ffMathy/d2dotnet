---
layout: home
title: D2Dotnet
description: A .NET library that reads Diablo II Resurrected, generates its maps and plays it, offline.
---
# ![D2Dotnet: Diablo II: Resurrected for .NET](images/cover.webp)

A .NET library that reads Diablo II: Resurrected's files, generates its maps, reads the running game, and plays it, in the
background, while you keep your mouse and keyboard.

> [!CAUTION]
> Do not use this online. On Battle.net it will most likely get your account banned at once. Use it only offline, in
> single player, where no other player can be hurt or cheated.

## What do you want to do?

<div class="tasks">

- <span>[Make a bot that plays](getting-started.md) Getting started</span>
- <span>[See what the character does](explanation/how-the-character-plays.md) How the character plays</span>
- <span>[Change how the character fights](how-to/attack-strategy.md) Inject an attack strategy</span>
- <span>[Play another class](how-to/class-profile.md) Add a class profile</span>
- <span>[Read the running game](memory.md) Player, monsters, items, stash</span>
- <span>[Read or change a save file](save-files.md) Characters and the shared stash, offline</span>
- <span>[Generate a map](maps.md) From its seed alone</span>
- <span>[Draw on the game](overlay.md) Your own overlay</span>

</div>

<div class="clips">
<figure><video src="videos/fight.webm" poster="images/fight-poster.webp" controls autoplay muted loop playsinline></video>
<figcaption>Meteors on a pack in Tal Rasha's Tomb, and Teleports out of its reach.</figcaption></figure>
<figure><video src="videos/runeword.webm" poster="images/runeword-poster.webp" controls autoplay muted loop playsinline></video>
<figcaption>Two runewords made, rune by rune. (Pictures a few seconds apart.)</figcaption></figure>
</div>

<div class="all-groups"></div>

## The packages

| Package | What it gives you |
| --- | --- |
| [`D2Dotnet`](design.md) | The game's files and tables, the map generator, and a snapshot of a running game. No dependencies. |
| [`D2Dotnet.Automation`](explanation/layers.md) | The automation: five layers from reading the world to goals, every strategy a role you can replace. |
| `D2Dotnet.Automation.Windows` | Input to the game as window messages and an in-game hook, never the real mouse or keyboard. |
| `D2Dotnet.Extensions.DependencyInjection` | `AddD2Automation` and the other registrations. |
| [`D2Dotnet.Overlay`](overlay.md) | The panel over the game: what the character does and why; and the minimap beside it. |

Every sample on this site is compiled with the library (`docs/samples` in the repository).
