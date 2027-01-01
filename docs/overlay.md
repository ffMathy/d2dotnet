# Draw an overlay

`D2Dotnet.Overlay` lays a window over the game and draws on it: what the bot does and why, the monsters near
them, the act's quests, and the level's map with the ways the character takes. The window lets every click through, and the game is not touched.

![Harrogath with the overlay: the act's quests along the top, what the character does and why, the bot's hotkeys, the map with the smith beside the character, their skills, their gear and their bag](images/town.webp)

What the character is at, the quest and its tree of tasks, is a card of its own at the top of the screen's middle, under the name of
the monster the character aims at; their figures and what is worn are on the left, and stay put while tasks begin and end; the wishlist is on the right, under the bag.
With a mercenary or summons they stand under the row of portraits the game shows of them, however long it is.
The wishlist is what the character is after. It shows each thing a goal takes once, with how many the character has ("3" beside a jewel, not three jewels).

Life and mana are not drawn: the game's own orbs show them. The game shows the bottom row of the belt; the potions in the rows above it are right over it, each in line with its column. What
the character holds is beside them.

The panel speaks of the character in neutral words, whatever the class: "the character", "they", "their" ("Worn by them", "In
their bag").

While the game loads, from the first moment of its loading screen, and between two games, the overlay hides; it is back with the character.

Up close:

![The overlay's panels: what the character does and why, their figures and resistances, the bot's hotkeys, their skills, what they and the mercenary wear, their bag, the belt with the rows the game does not show, the wishlist, and the map](images/panels.webp)

## The hotkeys

A card under the character's figures lists the keys that tell the bot something. They are read while the game's window is the one in front,
so click the game first; typing in another program does nothing.

| Key | Does |
| --- | --- |
| End | Stops the bot. |
| Insert | Switches whether the computer is kept from sleeping and its screen from turning off. The card says whether it is on. |

The second is [`KeepAwake`](xref:D2Dotnet.Automation.Windows.KeepAwake), added with `AddKeepAwake`. It is on from the start unless told otherwise, and
ends with the bot. The power button and a closed lid still put the computer to sleep. A key of your own is one more
[`IHotkey`](xref:D2Dotnet.Automation.Windows.IHotkey) in the container.

## The minimap

![The Jail, the minimap in the top right corner: the way ahead with the character at one end of it and the destination at the other, the monsters with their names, a champion among them, and the portal left standing](images/minimap.webp)

The minimap is in the top right corner of the game, see-through, with the skills, the bag and the wishlist under it. It makes way while a panel of
the game's own, such as the inventory, is open there.

- **The ground** is the whole level as the game's seed makes it, drawn before the character has seen any of it, with the outdoor
  levels that touch it dimmer round it.
- **The character** is the white dot in the blue ring.
- **The way walked** is the white dashed line, its end a cross; **the teleports** are the violet line, a diamond at each landing.
- **What it shows** goes by the way ahead: while the character follows one, the map holds that way from where they stand to
  its end, one near one edge and the other near the other, as large as it goes with both in sight, so it draws near as
  they come nearer. Else the character is in the middle and the map at its nearest, 100 subtiles from top to bottom. It
  shows 1600 at most.
- **Monsters** show as soon as the library reads them from the game, however far off: red, champions blue, uniques and
  bosses gold. Those of one name that stand together have it written once, and every name in sight is written. The
  mercenary and the summons are green.
- **Exits** (with where they lead), **waypoints**, **shrines** not used yet, **chests** not opened yet, **portals** and the
  people of a town each have a mark; the line at the bottom says which is which.

The paths come from the [`IRouteSource`](xref:D2Dotnet.Overlay.IRouteSource) you register, else from the bot's own walk and teleports.

## Draw something of your own

A frame, about thirty a second, is an [`OverlayScene`](xref:D2Dotnet.Overlay.OverlayScene) that
[`IOverlayContributor`](xref:D2Dotnet.Overlay.IOverlayContributor)s fill, one after the other. Yours is one more. This one
adds a ring on every chest near them, and their gold to the step:

[!code-csharp[](samples/HowTo/Overlays.cs#Contributor)]

- `context.State` is the game read afresh for the frame. No contributor is asked while the game loads; `context.Player` can still be null for a moment as a load begins.
- Points are in the game window's pixels. [`IOverlayProjection`](xref:D2Dotnet.Overlay.IOverlayProjection) turns a place in
  the world into one.
- A contributor that throws is left out of that frame only.

## Show it

`AddOverlay` registers the overlay with its own contributors. Register yours after it, so that it adds to what they
filled in:

[!code-csharp[](samples/HowTo/Overlays.cs#Register)]

Once the bot is in a game, start it on the game's window. It closes with the game:

[!code-csharp[](samples/HowTo/Overlays.cs#Start)]

Without fonts given, it uses one of the system's; the SampleBot gives it the game's own, read from your install.

## What a scene holds

| Part | Filled by |
| --- | --- |
| `Quest`, `Step`, `Why`, `Rewards`, `Character` | [`CharacterPanel`](xref:D2Dotnet.Overlay.Contributors.CharacterPanel) |
| `Items` | [`Possessions`](xref:D2Dotnet.Overlay.Contributors.Possessions) |
| `Me`, `Enemies` | [`WorldMarkers`](xref:D2Dotnet.Overlay.Contributors.WorldMarkers) |
| `Wishes` | [`Wishes`](xref:D2Dotnet.Overlay.Contributors.Wishes) |
| `Targets` | [`TargetLines`](xref:D2Dotnet.Overlay.Contributors.TargetLines): where the character aimed their last bolt, blow and area skill, from the [`AttackAimed`](xref:D2Dotnet.Automation.Diagnostics.AttackAimed) events, each drawn as a line from them with the skill's icon from the game ([`SkillArt`](xref:D2Dotnet.Data.SkillArt)) |
| `ActQuests` | [`ActQuests`](xref:D2Dotnet.Overlay.Contributors.ActQuests) |
| `Hotkeys` | [`Hotkeys`](xref:D2Dotnet.Overlay.Contributors.Hotkeys): the stop key, and every [`IHotkey`](xref:D2Dotnet.Automation.Windows.IHotkey) registered |

The [renderer](xref:D2Dotnet.Overlay.OverlayRenderer) draws these parts and no others.
