# Neutral words for the character, everywhere

The user, 22 December 2026: "Use gender neutral language everywhere instead of he/she. Like they, or "the bot", or "the
character"." And later that day: "Turn the gender neutral phrases into a Claude rule so it's remembered." (Before it, he or
she by class was asked for; this replaces it.)

Never "he", "she", "him", "her", "his", "hers", "himself" or "herself" for the character, the mercenary or a player, whatever
the class (a Druid is "they", a Sorceress is "they"). It holds in everything: chat with the user, screenshot captions, the
wrap-up, commit messages, the bot's log, the overlay, the code's strings, names of types, members, parameters, variables and
tests, comments, doc comments, the site, the READMEs, these rules and the memory notes.

| Not | But |
|---|---|
| she casts, he is dead | the character casts, they cast; the mercenary is dead, they are dead |
| at her, beside him | at them, beside them, beside the character |
| her life, his gear | their life, the character's life; the mercenary's gear |
| a trap of hers | a trap of theirs |
| her own feet, herself | their own feet, themselves |
| worn by him, in her bag | worn by them, in their bag |
| `ReadHer`, `HisGear`, `She_drinks_her_potion` | `ReadCharacter`, `MercenaryGear`, `The_character_drinks_their_potion` |

- "They" takes the plural verb: "they stand and cast", not "they stand and casts".
- Name who is meant when "they" could be more than one: with the character, the mercenary and monsters in one sentence, say
  "the character", "the mercenary", "the monsters", "the boss". A name ("Thornwyn") is always fine.
- "Her" is two words in one: "their" before what is theirs ("their first point"), "them" otherwise ("got them nowhere"). A
  search and replace gets it wrong: read each place, also where a line ends between the two words.
- Nothing converts texts by class: a new text is written neutral from the start.
- Left as they are: words of the game itself and a quotation of the user.

Before sending a message or a commit that speaks of a character, read it once for these words.
