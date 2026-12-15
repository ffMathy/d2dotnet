# Every improvement is general: all classes, all builds

An improvement asked for or found with one character (leading a moving target, dodging, potions, positions, gear, crafting)
is always built for every class and build it could apply to:

- Put it in the shared service or engine, driven by the game's tables (missile speeds, delays, radii, elements, item
  types) and by the character's profile; never by a check on one class, or numbers of one skill in the code.
- What truly differs per class or build goes into its profile as data, or into a small strategy behind a shared interface.
- When the architecture cannot carry it generally, extend the architecture first. If something can only ever apply to one
  build, say why beside it.
- Test it with at least one other class or build than the one it was found with.
