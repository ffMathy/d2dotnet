# Save files

An offline character is one file, `<name>.d2s`, and what the characters share in the stash is another, a `.d2i`. Both can be
read while no game runs, and changed: to look through a stash, or to put a character where a test of a bot needs them (a quest
to run again, points to spend anew, gold).

D2Dotnet finds the characters and tells how far each may go. It never writes a save, and neither does the bot: they play the game.
For what is inside, this page uses [D2SSharp](https://www.nuget.org/packages/D2SSharp) (MIT), a library of its own:

```bash
dotnet add package D2SSharp
```

> [!WARNING]
> Only offline characters can be read or changed. An online character's save is on Battle.net's servers; it leaves only
> `.ctlo` and `.keyo` files here, with nothing of the character in them. Copy a save before you change it: a mistake can cost
> the character.

## Find the files

They are in `%USERPROFILE%\Saved Games\Diablo II Resurrected`:

| File | Holds |
| --- | --- |
| `<name>.d2s` | The character: level, stats, skills, quests, waypoints, items, the mercenary and their gear |
| `ModernSharedStashSoftCoreV2.d2i`, `SharedStashSoftCoreV2.d2i` | The shared stash |
| `<name>.key`, `<name>.ctl` | Their controls: keyboard and controller |
| `<name>.map`, `<name>.ma0`... | What they have seen of the maps |

[`SavedCharacters`](xref:D2Dotnet.Game.SavedCharacters) knows the folder and reads the start of a save itself, also while the
game runs:

[!code-csharp[](samples/HowTo/SaveFiles.cs#Find)]

Both libraries have a `Difficulty` and a `StatId`. Where a file uses both, say which is meant
(`using StatId = D2SSharp.Enums.StatId;`); below they are D2SSharp's.

## Read a character

Read the whole file at once, then check two things before you trust it: that its checksum is right, and that writing it back gives
the same bytes. A save that passes the second holds nothing the library does not know, so an edit loses nothing.

[!code-csharp[](samples/HowTo/SaveFiles.cs#Open)]

Then everything is a property:

[!code-csharp[](samples/HowTo/SaveFiles.cs#Read)]

### Their items

`save.Items` holds what the character wears and carries, and their own stash; `save.MercItems` the mercenary's gear. Where an item
is stands in its `Position`:

[!code-csharp[](samples/HowTo/SaveFiles.cs#Items)]

An item is named by its code in the game's tables (`lbl` is a Sash). [`GameInstall`](xref:D2Dotnet.Files.GameInstall) opens those
tables, so a code or a skill's id can be shown by its name: see [Game files](../src/D2Dotnet/Files/README.md).

## Read the shared stash

[!code-csharp[](samples/HowTo/SaveFiles.cs#Stash)]

## Change a save

1. **Close the game**, or at least leave the game the character is in. While they play, the game writes the save every few
   seconds from its own memory, and the edit is gone.
2. Open the save as above, and change it:

   [!code-csharp[](samples/HowTo/SaveFiles.cs#Edit)]

3. Write it, with a copy of the old one kept:

   [!code-csharp[](samples/HowTo/SaveFiles.cs#Write)]

4. Start the game and look at the character. If the game refuses them, put the copy back.

### Change an item

[!code-csharp[](samples/HowTo/SaveFiles.cs#EditItems)]

What to keep in mind:

- **Life, mana and stamina are kept in 256ths**, on an item too: 43 life on an amulet is `MaxLife` 11008.
- **A stat has room for only so many bits**, and an item's stats have to be ones the game knows for it. Read the written file again and
  look at the value.
- **Two items cannot share a place.** An item moved into a taken place, or one that reaches over another's cells, is not one the game accepts.
- **The game's caps hold.** A character carries 10,000 gold a level, and the stash takes 2,500,000.
- **Derived stats do not follow.** Life, mana and stamina are saved as they are: more vitality in the file is no more life.
  To move stat points, offer Akara's reset again (`ActV.AkaraRespec = QuestFlags.None` of a difficulty's quests) and take it in the
  game, which works everything out.
- **A quest is several flags.** `QuestFlags.None` is a quest never started; one that is done has `RewardGranted`. A quest that opens the
  next act has more to it than its own flag: play those.

## The format

All numbers are little-endian. These are the offsets of save version 105; a header from version 104 on has this layout, an older one
another.

| Offset | Bytes | Holds |
| --- | --- | --- |
| 0 | 4 | `0xAA55AA55`: a save |
| 4 | 4 | The version |
| 8 | 4 | The file's length |
| 12 | 4 | The checksum |
| 21 | 1 | How far they have come: 5 and up, Nightmare is open; 10 and up, Hell is |
| 24 | 1 | The class, 0 to 7: Amazon, Sorceress, Necromancer, Paladin, Barbarian, Druid, Assassin, Warlock |
| 27 | 1 | The level |
| 299 | | The name, ended by a zero byte |
| 403 | | `Woo!`: the quests of the three difficulties |
| 701 | | `WS`: the waypoints |
| 833 | | `gf`: the stats, packed in bits: a 9-bit stat id, then its value |

After the stats come the skills (`if`, a byte each), then the items (`JM`), those of a corpse, the mercenary's and the golem's.
From the stats on the places move with what comes before, so they are read in order and not by an offset.

The game refuses a save whose length or checksum is wrong. `ToBytes` sets both; if you change bytes yourself, this is the sum:

[!code-csharp[](samples/HowTo/SaveFiles.cs#Checksum)]
