# Draw an overlay

`D2Dotnet.Overlay` lays a window over the game and draws on it: what the bot does and why, the monsters near
them, the act's quests. The level's map, with the ways the character takes, is in a window of its own beside it: the minimap. The window lets every click through, and the game is not touched.

![Lut Gholein with the overlay: the act's quests along the top, what the character does and why, their skills, their gear and their bag, as they sell at Fara's](images/town.webp)

What the character is at, the quest and its tree of tasks, is a card of its own at the top of the screen's middle, under the name of
the monster the character aims at; their life, their figures and what the character is after are on the left, and stay put while tasks begin and end.
What the character is after shows each thing a goal takes once, with how many the character has ("3" beside a jewel, not three jewels).

The panel speaks of the character in neutral words, whatever the class: "the character", "they", "their" ("What the
character is after", "Worn by them").

Up close:

![The overlay's panels: what the character does and why, their life and resistances, their skills, what they and the mercenary wear, their bag and belt, and what they are after](images/panels.webp)

## The minimap

![The minimap: the level's floor and walls, the monsters, the exits and the way the character takes, the character in the middle](images/minimap.webp)

The minimap opens with the overlay, beside the game where the screen has room and over its top right corner where it has
not. It is a window as any other: move it, size it, minimise it or close it, and turn the wheel over it to come closer or go farther off.
It opens again where it was left, and it never takes the focus from what you are doing.

- **The ground** is the whole level as the game's seed makes it, drawn before the character has seen any of it, with the outdoor
  levels that touch it dimmer round it.
- **The character** is the white dot in the blue ring, always in the middle.
- **The way walked** is the white dashed line, its end a cross; **the teleports** are the violet line, a diamond at each landing.
- **Monsters** show as soon as the library reads them from the game, however far off: red, champions blue, uniques and
  bosses gold with their name. The mercenary and the summons are green.
- **Exits** (with where they lead), **waypoints**, **shrines** not used yet, **chests** not opened yet, **portals** and the
  people of a town each have a mark; the line at the bottom says which is which.

The paths come from the [`IRouteSource`](xref:D2Dotnet.Overlay.IRouteSource) you register, else from the bot's own walk and teleports.

## Draw something of your own

A frame, about thirty a second, is an [`OverlayScene`](xref:D2Dotnet.Overlay.OverlayScene) that
[`IOverlayContributor`](xref:D2Dotnet.Overlay.IOverlayContributor)s fill, one after the other. Yours is one more. This one
adds a ring on every chest near them, and their gold to the step:

[!code-csharp[](samples/HowTo/Overlays.cs#Contributor)]

- `context.State` is the game read afresh for the frame, and `context.Player` is null while a game loads.
- Points are in the game window's pixels. [`IOverlayProjection`](xref:D2Dotnet.Overlay.IOverlayProjection) turns a place in
  the world into one.
- A contributor that throws is left out of that frame only.

## Show it

`AddOverlay` registers the overlay with its own seven contributors. Register yours after it, so that it adds to what they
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
| `Targets` | [`TargetLines`](xref:D2Dotnet.Overlay.Contributors.TargetLines): where the character aimed their last bolt, blow and area skill, from the [`AttackAimed`](xref:D2Dotnet.Automation.Diagnostics.AttackAimed) events, each drawn as a line from them with the skill's icon from the game ([`SkillArt`](xref:D2Dotnet.Data.SkillArt)) |
| `ActQuests` | [`ActQuests`](xref:D2Dotnet.Overlay.Contributors.ActQuests) |
| `Events` | [`EventFeed`](xref:D2Dotnet.Overlay.Contributors.EventFeed): the last events, each drawn whole, wrapped over as many lines as it needs, with no time |

The [renderer](xref:D2Dotnet.Overlay.OverlayRenderer) draws these parts and no others.
