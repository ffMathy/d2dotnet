# Operating the bot: stop and fix every issue, at its root

While the bot runs, every problem it shows is yours to fix there and then, not to note and watch go by: a stop, a
death, a loop, a quest not counted as done, a retreat that should not happen, an item kept or sold wrongly, an idle
stretch, a wrong log line. Stop what you are doing, find why it happened, fix it, swap the fix in, and check it live.

- Fix the root cause, not the symptom. Ask why until the answer is the actual defect (a wrong map, a misread flag, a
  rule that misses a case), and fix that. A retry, a longer wait or a bigger limit is not a fix unless the cause
  really is timing; a fallback that hides the failure is not a fix at all.
- Prove the cause before fixing it: the log, the screenshots, the recording of the last 10 seconds (the
  `screen-recording` skill: written at every death, and by any watch that asks), the game's memory or a diagnostic log
  line added for it. Screenshots every 3 seconds are not always enough: when what matters happens between them, ask for a
  recording at the moment it happens.
  Never fix a guess; if the evidence is missing, add the logging first, swap it in and read it.
- Prefer the fix that holds for every case of its kind (every act, difficulty, NPC, item, level) over one for the
  case seen.
- After the fix is in, watch for the same problem again; if it comes back, the root cause was not found.

## Watch for loops, not only for the process

A bot that leaves the game and starts again over the same error is alive, and a watch on its process sees nothing: while
it runs, a watch on its log also runs that ends when the same failure (an unexpected error, a death, a stop) comes three
times within 15 minutes, or the bot starts four times within 15 minutes. When it ends, the loop is the next task, before
any other; the watch is started again once the fix is in. What the watch looks for (handled failures, repeated tries, no progress, not only crashes) and how often the log is read
by hand are in `failure-discovery.md`. (A Lam Esen's Tome error left 28 games unseen, 17 December 2026.)

## Never swap in the middle of a boss try

The user, 21 December 2026, after a swap restarted the bot in town between two Diablo fights and the new game gave Diablo theirs
life back: "Don't swap while the character's mid-Diablo try". A swap restarts the bot, and a restart is a new game: a boss's lost life,
opened seals and a portal left standing for the fight are gone with it. So a swap waits, however long, until the game the character is
in has nothing of a boss fight under way (no portal standing for a boss, no seal opened, no boss found or hurt since the game
began), and then for their town stop at the stash or a shop. A fix waiting for that is swapped at the next such stop.
