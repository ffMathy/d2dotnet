# D2Dotnet

A .NET library for Diablo II: Resurrected. It reads the game's files, generates its maps, reads a running game, and, in
packages of its own, plays it: offline, single player, in the background, without touching your mouse or keyboard.

| Package | What it gives you |
| --- | --- |
| `D2Dotnet` | The game's files and tables, the map generator, and a snapshot of a running game. No dependencies. |
| `D2Dotnet.Automation` | The automation: five layers from reading the world to goals, every strategy a role you can replace. |
| `D2Dotnet.Automation.Windows` | Input to the game as window messages and an in-game hook, never the real mouse or keyboard. |
| `D2Dotnet.Extensions.DependencyInjection` | `AddD2Automation` and the other registrations. |

One more serves a bot's author: `D2Dotnet.Overlay`, the panel over the game (what she does and why). The diagnostic commands
are no package: they are run from the repository, with `dotnet run --project src/D2Dotnet.Tools`.

## Where to start

- **[Getting started](getting-started.md)**: a bot that plays the quests with any class.
- **How-to guides**, one task each: [an attack strategy](how-to/attack-strategy.md), [a class profile](how-to/class-profile.md),
  [a quest](how-to/quest.md), [a town task](how-to/town-task.md), [a boss tactic](how-to/boss-tactic.md),
  [a script with `GameAgent`](how-to/game-agent.md).
- **Explanation**, how it works and why: [the layers](explanation/layers.md),
  [safe points and interrupts](explanation/safe-points-and-interrupts.md), [scopes and state](explanation/scopes-and-state.md),
  the encounters ([Duriel](explanation/encounters/duriel.md), [Mephisto's moat](explanation/encounters/mephisto.md),
  [Diablo's seals](explanation/encounters/diablo-seals.md), [the Ancients](explanation/encounters/ancients.md),
  [Baal's waves](explanation/encounters/baal-waves.md)), the [maps](maps.md), the [memory](memory.md) and the
  [library's design](design.md).
- **Reference**: the [API](xref:D2Dotnet.Automation), generated from the code. Every role interface names its default and
  shows an example.

Every sample on this site is compiled with the library (`docs/samples` in the repository).
