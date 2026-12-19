# He or she, by the character's class

The user, 19 December 2026: "The warlock is always a male character. Differentiate between he or she where it's mentioned
in documentation or the ui."

- The Amazon, the Sorceress and the Assassin are "she"; the Barbarian, the Paladin, the Necromancer, the Druid and the
  Warlock are "he" (`Pronouns.IsMale`, in `src/D2Dotnet/Game`).
- The overlay writes its texts with "she" and "her", and every text it draws (cards, headings, tooltips) passes through
  `Pronouns.Say` with the class of the character playing: a new piece of text drawn another way does the same.
- The docs say "she" for the character in general (the bot's own is a Sorceress); where a page speaks of a male class,
  it says "he". Flags and settings that apply to any class name "the character", not "her".
