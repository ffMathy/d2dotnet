# Baal's waves

*Eve of Destruction, Act 5. Code: [`BaalWavesTactic`](xref:D2Dotnet.Automation.Quests.Act5.BaalWavesTactic), held by [`EveOfDestruction`](xref:D2Dotnet.Automation.Quests.Act5.EveOfDestruction).*

## The problem

Baal sits on their throne and laughs while five waves of minions come out before it. Only when the last is dead does they leave,
through a portal to the Worldstone Chamber. Most of the work is knowing *where* to stand and *what state* the waves are in:
nothing in the game says it.

## Where the character stands

Beside the throne, 26 subtiles east and 15 south of it, or the nearest open ground to that. The waves appear in front of it:
waiting there, the fourth came out on top of them and killed them.

Between the waves the character does not pick anything up, for the same reason: the loot lies where the next wave comes out. It is
collected when the portal is open.

## Knowing the state

| Question | How it is answered |
| --- | --- |
| Have the waves begun? | A wave's leader (a superunique) was seen, alive or dead. Kept for a quarter of an hour, so over a trip to town. |
| No wave yet? | After 8 quiet seconds the character clears the throne room: a monster left there holds the first wave back. |
| A wave not over? | After 20 quiet seconds the character seeks out the nearest straggler, however far it went. |
| Monsters near, but nothing happens? | No input for 8 seconds means they are out of reach: the character walks up to them. |
| Is their portal open? | The portal is there from the start, closed. It counts as open when Baal is not on their throne, seen from close by. |

The third answer comes from minions that followed them to their town portal and stayed there; the fourth from a leader behind a
pillar, beside whom the character stood for 90 seconds. Their life is no sign of a fight, as it comes back; their own input is.

The waves get twelve minutes. Then the try is given up as stuck.

## Baal themselves

Through the portal, the Worldstone Chamber is explored until they are in sight, and the [`BossFighter`](xref:D2Dotnet.Automation.Combat.BossFighter) fights them. Both levels are
hit-and-run levels, so a town portal stands first, and a retreat keeps what they lost. If the character comes back to the chamber, the
waves are skipped.

## State

The tactic remembers when a wave was last seen, which makes it one of the few with state of its own. The quest keeps the one
instance for the whole run.
