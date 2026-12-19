# Draw an overlay

`D2Dotnet.Overlay` lays a window over the game and draws on it: what the bot does and why, the route, the monsters near
her, the act's quests. The window lets every click through, and the game is not touched.

![Lut Gholein with the overlay: the act's quests along the top, what she does and why, her skills and her items](images/town.webp)

What she is at, the quest and its tree of tasks, is a card of its own at the top of the screen's middle, under the name of
the monster she aims at; her life, her figures and what she is after are on the left, and stay put while tasks begin and end.
What she is after shows each thing a goal takes once, with how many she has ("3" beside a jewel, not three jewels).

The panel speaks of the character as the game draws them: "she" and "her" for the Amazon, the Sorceress and the Assassin,
"he" and "his" for the Barbarian, the Paladin, the Necromancer, the Druid and the Warlock ("What he is after", "Worn by
him"). `Pronouns.Say` puts any text written of her in a man's words for a male class.

Up close:

![The overlay's panels: what she does and why, her skills, and what she carries](images/panels.webp)

## Draw something of your own

A frame, about thirty a second, is an [`OverlayScene`](xref:D2Dotnet.Overlay.OverlayScene) that
[`IOverlayContributor`](xref:D2Dotnet.Overlay.IOverlayContributor)s fill, one after the other. Yours is one more. This one
adds a ring on every chest near her, and her gold to the step:

[!code-csharp[](samples/HowTo/Overlays.cs#Contributor)]

- `context.State` is the game read afresh for the frame, and `context.Player` is null while a game loads.
- Points are in the game window's pixels. [`IOverlayProjection`](xref:D2Dotnet.Overlay.IOverlayProjection) turns a place in
  the world into one.
- A contributor that throws is left out of that frame only.

## Show it

`AddOverlay` registers the overlay with its own eight contributors. Register yours after it, so that it adds to what they
filled in:

[!code-csharp[](samples/HowTo/Overlays.cs#Register)]

Once the bot is in a game, start it on the game's window. It closes with the game:

[!code-csharp[](samples/HowTo/Overlays.cs#Start)]

Without fonts given, it uses one of the system's; the SampleBot gives it the game's own, read from your install.

## What a scene holds

| Part | Filled by |
| --- | --- |
| `Quest`, `Step`, `Why`, `Rewards`, `Vitals`, `Character` | [`CharacterPanel`](xref:D2Dotnet.Overlay.Contributors.CharacterPanel) |
| `Items` | [`Possessions`](xref:D2Dotnet.Overlay.Contributors.Possessions) |
| `Me`, `Enemies` | [`WorldMarkers`](xref:D2Dotnet.Overlay.Contributors.WorldMarkers) |
| `Wishes` | [`Wishes`](xref:D2Dotnet.Overlay.Contributors.Wishes) |
| `Route`, `Teleports` | [`MovementTrace`](xref:D2Dotnet.Overlay.Contributors.MovementTrace) |
| `Targets` | [`TargetLines`](xref:D2Dotnet.Overlay.Contributors.TargetLines): where she aimed her last bolt, blow and area skill, from the [`AttackAimed`](xref:D2Dotnet.Automation.Diagnostics.AttackAimed) events, each drawn as a line from her with the skill's icon from the game ([`SkillArt`](xref:D2Dotnet.Data.SkillArt)) |
| `ActQuests` | [`ActQuests`](xref:D2Dotnet.Overlay.Contributors.ActQuests) |
| `Events` | [`EventFeed`](xref:D2Dotnet.Overlay.Contributors.EventFeed): the last events, each drawn whole, wrapped over as many lines as it needs, with no time |

The [renderer](xref:D2Dotnet.Overlay.OverlayRenderer) draws these parts and no others.
