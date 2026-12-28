# The panel speaks to people

Everything the overlay shows (the step, the why, the hints) is read by a person watching: name things as a player
would ("walking to Akara", "the way into the Tower Cellar", "a Meteor on the Flayers at the next landing"), never by a
coordinate, a unit id or an internal enum dump. When code knows only a position, find what is there (an NPC, an object,
a warp and where it leads, a map preset) and name that.

What the user has decided about what it shows (28 December 2026):

- The level's map is on the game, part of the overlay, never a window of its own.
- The belt's potions are right over the game's own belt, in line with its columns, not among the cards at the side.
- No list of the last events (kills, loot, potions): it was removed to make room, and is not brought back.
