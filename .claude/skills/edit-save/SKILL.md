---
name: edit-save
description: Edit an offline Diablo II Resurrected character save (.d2s) to set up a scenario the bot must be tested in - rerun a quest, reset skills or stats (Akara's respec again), set gold or a stat. Use only when a live test of the SampleBot needs such a state and playing to it would take too long; never as part of the d2dotnet libraries or the bot itself.
---

# Editing a save to set up a test

The bot plays the game; it never writes the game's saves, and the d2dotnet libraries never reference save editing.
This skill is for the person or agent testing the bot, when a test needs a state that would take long to reach by
playing: a quest to run again, skills or stats to spend anew, more or less gold, a stat at a given value.

The script `edit-save.cs` beside this file does the edit with [D2SSharp](https://www.nuget.org/packages/D2SSharp)
(saves of version 96 to 105, the current one; reading and writing a save back gives the same bytes, checked on every
run before anything is changed).

## Before editing

1. **The character must not be in a game**: the game writes the save every few seconds while the character plays and would overwrite the
   edit. Stop the bot with the supervisor's hold file, or wait until the character is at the menu between games; best, close the
   game. The script refuses when the game wrote the save in the last 30 s and the game is running.
2. Only offline characters (a `<name>.d2s` in `%USERPROFILE%\Saved Games\Diablo II Resurrected`). Never an online one.
3. Every write first copies the save to `%LOCALAPPDATA%\D2Dotnet\save-backups\<name>-<time>.d2s`. To undo, copy that
   file back while the character is out of the game.

## Commands

Run from the repository's root (the first run restores D2SSharp from NuGet; later runs take a few seconds):

```bash
export DOTNET_ROOT=~/.dotnet
~/.dotnet/dotnet run .claude/skills/edit-save/edit-save.cs -- info Testing
```

| Command | Does |
|---------|------|
| `info <name>` | Prints level, class, gold, stats, skills and every quest by difficulty (`done`, `open`, `-` not started). Writes nothing. |
| `gold <name> inventory\|stash <amount>` | Sets their gold, within the game's caps (10,000 a level carried, 2,500,000 in the stash). |
| `stat <name> <StatId> <value>` | Sets any player stat by D2SSharp's `StatId` name: `Strength`, `StatPoints`, `SkillPoints`, `Experience`... Derived stats (life from vitality) are not recomputed: prefer `respec` for stats. |
| `reset-skills <name>` | Every skill point back to unspent. |
| `respec <name> [normal\|nightmare\|hell\|all]` | Akara's free reset of skills and stats offered again (the game recomputes everything when the character takes it). |
| `quest <name> <difficulty> <act> <Quest> reset\|done` | A quest not started again, or done. Names as `info` prints them: `quest Testing Hell 2 RadamentsLair reset`. |

`D2_SAVE_FOLDER` points the script at another folder, to try an edit on copies first.

## After editing

Start the bot again (remove the hold file) and check in its log and `--trail` screenshots that the game took the edit:
the quest offered again, the gold shown, the points to spend. If the game refuses the character, put the backup back.
