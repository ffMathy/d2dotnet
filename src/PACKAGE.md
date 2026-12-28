# D2Dotnet

Diablo II: Resurrected for .NET: its files, its maps, a snapshot of the running game, and automation that plays it offline, in
the background, without touching your mouse or keyboard.

**Do not use this online. On Battle.net it will most likely get your account banned at once. Use it only offline, in single player, where no other player can be hurt or cheated.**

| Package | What it gives you |
| --- | --- |
| `D2Dotnet` | The game's files and tables, the map generator, and a snapshot of a running game. No dependencies. |
| `D2Dotnet.Automation` | Five layers from reading the world to goals, every strategy a role you can replace. |
| `D2Dotnet.Automation.Windows` | Input to the game as window messages and an in-game hook, never the real mouse or keyboard. |
| `D2Dotnet.Extensions.DependencyInjection` | `AddD2Automation` and the other registrations. |
| `D2Dotnet.Overlay` | The panel over the game: what the bot does and why; and the minimap beside it. |

```csharp
using var game = GameInstall.Open(@"C:\Program Files (x86)\Diablo II Resurrected");
GeneratedAct act = game.Maps.Generate(seed: 0x3607656c, Difficulty.Hell, ActId.Act2);
Console.WriteLine($"Tal Rasha's true tomb is {act.StaffTomb}.");
```

The automation packages are previews. You need your own install of the game: no game
data is in the packages. Not affiliated with Blizzard Entertainment.

The [documentation](https://ffmathy.github.io/d2dotnet/) starts with a whole bot; the code is on
[GitHub](https://github.com/ffMathy/d2dotnet).
