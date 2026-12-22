# Timings come from the game, not from constants

How long something takes in the game (a cast, an attack, a hit recovery, a block, a potion, a click being taken, a
purchase, a level loading, a missile's flight, a door opening) is read from the game wherever it can be, never a fixed
number guessed or measured once:

- Wait for the thing itself in the game's memory (their mode leaving casting, the item gone from the ground, the gold
  going down, the loading screen gone), not for a time.
- Where a length is needed ahead of time, work it out from the game's tables and their stats: frames per skill and
  faster cast rate (`Players.CastingFrames`), animation data, missile speeds and ranges, the game's frame rate (25 a
  second). Not `TimeSpan.FromMilliseconds(400)`.
- A constant is left only as a cap on a wait that ends on the game's own signal, and its comment says what it caps and
  why the game cannot tell it.
- When one such wait is found, look for every other wait of its kind (`DelayAsync` with a fixed time, `const` and
  `static readonly TimeSpan` timings) and change them all (see `fix-everywhere.md`).
