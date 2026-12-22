# Find failures within minutes, not hours

The user, 19 December 2026, after a new Barbarian ran into the Sisters' Burial Grounds and back to town 28 times in an
hour (theirs never-hired mercenary taken for dead) while nobody looked: "Why did it take so long to discover and fix this?
Correct the cause of that and improve checking."

Why it went unseen: the loop watch looked only for errors, deaths, stops and restarts, and this loop had none (every try
ended in a handled "Could not resurrect" and a calm walk home). The turn ended after a swap with nothing reading the log
but that watch, and "How's it going?" from the user was what found it.

- **The watch beside the bot looks for loops of every kind** (`operating-the-bot.md`), not only crashes. It ends on:
  - the same unexpected error, death, stop or hang 3 times in 15 minutes;
  - the same handled failure (a "Could not ...", a "... gave up", a retreat, a reward not collected) 3 times in 15 minutes;
  - one activity tried 5 times in 15 minutes (the log's "<activity>: try N");
  - no progress for 40 minutes: no goal met and no new level;
  - two runs that stopped on their own, or four starts, in 15 minutes.

  A new kind of loop seen live, that it missed, is added to it the same day.
- **Every failure the bot logs as handled is still a failure.** A `Proof.Failure` line, a retry, a "could not", a "not
  collected" is read when it first shows, not only when it repeats: is it the game saying no for a reason the bot does not
  know (a quest not done, a level too low, a menu without that row)? Then the bot is wrong, and it is fixed.
- **Never leave the bot unread for long.** While it plays, read the log's last half hour of failures and tries at least
  every 20 minutes, whatever else is being worked on (it goes with the 30-minute screenshot of
  `screenshot-every-30-minutes.md`), and after every swap check its first minutes. A turn never ends with the bot
  unread since the last swap.
- **The watch is what wakes the session, so it is always running, always tracked, and ends within 20 minutes.** The user,
  20 December 2026, after the bot played eleven hours unread (06:27 to 17:18, a Barbarian levelling for Diablo unseen):
  "never stop reading the log again". The watch had been restarted with `&` inside a foreground command, so its end woke
  nobody, and nothing else ends a turn's silence. So:
  - the watch (`readtick.sh`: the loop watch, cut off after 20 minutes) is started only as a tracked background task
    (`run_in_background`), never with `&` or `nohup`;
  - every time it ends, on a loop or on its 20 minutes, the log since the last read is read, and the watch is started
    again in the same turn, before anything else is done;
  - a turn never ends without that watch running.
- **A new character, class or difficulty is watched closely for its first hour**: its first town visit, first quest and first
  boss are checked one by one, as they meet the game's rules for the first time (hiring before a quest opens it, levels
  required to wear, skills not yet learned).
