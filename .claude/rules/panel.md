# The panel speaks to people

Everything the overlay shows (the step, the why, the hints) is read by a person watching: name things as a player
would ("walking to Akara", "the way into the Tower Cellar", "a Meteor on the Flayers at the next landing"), never by a
coordinate, a unit id or an internal enum dump. When code knows only a position, find what is there (an NPC, an object,
a warp and where it leads, a map preset) and name that.

What the user has decided about what it shows (28 December 2026):

- The level's map is on the game, part of the overlay, never a window of its own.
- The belt's potions are right over the game's own belt, in line with its columns, not among the cards at the side.
- No list of the last events (kills, loot, potions): it was removed to make room, and is not brought back.

And on 1 January 2027:

- The bot's hotkeys are shown, each with what it does, and on or off for one that switches (End, Insert). A new hotkey is an `IHotkey`, so the card has it.

And on 29 December 2026:

- The cards on the left stay at the left edge: with an ally present they go one row down, under the game's portraits, and never
  aside, so any number of allies has room.
- No count of the stash's items.
- No life or mana, neither round the character nor in a card: the game's own orbs show them.
- The card of the runewords and gear the character wants is called "Wishlist", with clear space between one item of it and the next.
- The map writes the monsters' names, once for a group of the same name; every name in sight is on it.
- The map zooms out so that the whole way ahead is in sight, and in as the character comes nearer, between a nearest and a farthest.
- While a path is followed, the character is not the map's middle: the path is, as large as it goes without hiding the character or the
  destination, which stand near its edges.
