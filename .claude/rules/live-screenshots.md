# Testing the SampleBot live: prove it with screenshots

When the SampleBot is tested against the running game (a boss such as Blood Raven, a quest, town chores, any claim
of progress), prove it with pictures, not only log lines:

- Run the bot with `--trail`. It saves a JPEG screenshot every 3 seconds and one at each key moment (arrival in an area,
  quest start and done, a boss or summoner found, fought and killed, a death, talking to a quest giver) in its own
  folder under `%LOCALAPPDATA%\D2Dotnet\screenshots\trail\<run>`. Trails older than two days are deleted, and all screenshots stay within 1 GB (the oldest go first).
- Look at the pictures yourself, and check that they show what the log claims.
- Show the relevant screenshots to the user **along the way**, as the run goes (start, mid-fight, the kill, the quest
  done, anything that went wrong), not only at the end. Send a few telling ones, not all of them.
