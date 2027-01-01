# SampleBot

The repository's own bot: it plays every quest of the five acts, side quests included, in each difficulty in turn. It
levels where a minute gives the most experience (Baal's waves once it reaches them), farms gold when it is broke or saving
for their mercenary, and the Countess for a runeword's runes. What it does and why: [How the character plays](https://ffmathy.github.io/d2dotnet/explanation/how-the-character-plays.html).

> [!CAUTION]
> Do not use this online. On Battle.net it will most likely get your account banned at once. Use it only offline, in single player, where no other player can be hurt or cheated.

```
dotnet run -c Release --project src/SampleBot [-- [<flag>] [<the game's folder>]]

  (no flag)        plays; with the game's window in front, the End key stops it, and Insert switches
                   whether the computer and its screen are kept from sleeping (on from the start)
  --allow-sleep    starts with that switched off: they sleep as Windows is set to, until Insert is pressed
  --plan           only lists the quests and their state, and sends no input
  --trail          plays, with a screenshot every three seconds and at each key moment, and a recording of
                   the last ten seconds written out at each death and when asked
  --town           goes to town and does the town chores
  --spend-points   spends the unspent stat and skill points, and stops
  --new-game       saves and exits, and starts a new game with the same character
  --screenshot     saves a picture of the game window, and stops
  --quest-log      pictures the quest log, and stops
  --record         writes down what it reads and sends, for replaying in tests
  --hell-respec    the Sorceress keeps to fire through Nightmare and resets once, for good, to Frozen Orb and Fire Ball at Hell's Den of Evil
  --this-difficulty-only  every quest of the difficulty the character plays, then stops (not on to the next one)
  --character=<name>     plays the offline character of that name (when not given, the one played last);
                         from a game with another character, it saves and exits to choose that one
  --new-class=<class>    with --character, makes a new offline character of that class (Amazon,
                         Sorceress, Necromancer, Paladin, Barbarian, Druid, Assassin or Warlock) when this
                         computer has no save of that name; it starts on Normal
  --difficulty=<difficulty>  starts on Normal, Nightmare or Hell (when not given, the one played last); a game
                         on another difficulty is saved and left for it
  --last=<quests>  does the quests of these names after all the others, divided by commas
                         (--last="Hell's Forge,The Search for Cain")
  --help           this text
```

Two settings come from the environment: `D2_RUN`, a script or a command of `d2dotnet run` to play instead of the quests
(`act 2`, `quest X`), and `D2_HANG`, seconds to stand sending nothing before playing.

The game's folder is `C:\Program Files (x86)\Diablo II Resurrected` when none is named. The pictures are kept under
`%LOCALAPPDATA%\D2Dotnet\screenshots`.

With `--trail` the bot also keeps the game window's last ten seconds in memory, one frame a second (`GameRecordingOptions.FramesPerSecond`), at a quarter of its size, and writes
them out under `screenshots\recordings\<time>-<reason>`: a second after each death, and whenever the file
`%LOCALAPPDATA%\D2Dotnet\dump-recording` appears (its text is the reason; the bot deletes it). A watch on the log writes
that file to keep the seconds before the line it waited for.
