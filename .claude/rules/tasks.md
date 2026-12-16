# Every instruction becomes a task

Whatever the user asks, put it on the task list before starting on it, so nothing is forgotten when many things are
asked at once:

- One task for each separate instruction, also when several come in one message, when one is only an observation of
  something wrong ("it waited too long at the waypoint"), and when one arrives in the middle of other work.
- New instructions are added to the list; they never replace what is still open on it. Replacing the list, handing work
  to an agent or a summary of the conversation carries every open task over.
- A task is done only when it is done and checked. Work handed to an agent stays open until its result has been checked.
- The list always shows the truth: a task is marked in progress when work on it starts and completed the moment it is done
  and checked, not later in a batch. One that waits for an agent or a live check says so. Never completed early, never
  left open once done.
- Before ending a turn, go through the user's messages and the list: each instruction is done, still open on the list, or
  the user has been told why it is not being done.

## Never idle while a change is tested live

- While a change waits for its check in the game (the next Countess run, the next trip to a level), start the next task
  at once: one task is always in progress. The waiting one says on the list what it waits for, and a background waiter
  on the bot's log brings its moment back; it is checked then, between steps of the other work.
- Ending a turn only to wait for the bot is idling. Work goes on in this session, one task at a time, with no subagents.
