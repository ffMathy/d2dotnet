# Learn by doing: try it live first

Favour trying a change in the running game over writing tests and verifying it beforehand. The game is the real test:

- Once a change builds and its own nearest tests pass, swap it in and watch it play. Don't hold it back for new tests,
  replays or the full suite first; a wrong change shows itself in the next minutes of play and is fixed then.
- Write tests after a behaviour has proven itself live, to keep it, not to predict it.
- The full suite still runs before the work is called finished, and a change must never stop the bot from running.
