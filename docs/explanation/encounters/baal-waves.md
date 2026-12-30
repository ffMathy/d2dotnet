# Baal's waves

*Eve of Destruction, Act 5. Code: [`BaalWavesTactic`](xref:D2Dotnet.Automation.Quests.Act5.BaalWavesTactic), held by [`EveOfDestruction`](xref:D2Dotnet.Automation.Quests.Act5.EveOfDestruction).*

## The problem

Baal sits on their throne and laughs while five waves of minions come out before it. Only when the last is dead do they leave,
through a portal to the Worldstone Chamber. Most of the work is knowing *where* to stand and *what state* the waves are in:
nothing in the game says it.

## Where the character stands

In the open aisle straight south of the throne, 27 subtiles from it, or the nearest open ground to that: some ten behind where the
waves come out, with no pillar between. Right where they come out, a wave would stand on top of the character. One who fights
from afar stands a cast's reach off instead, 32 south of the throne: the second wave's cold mages shoot the moment they are out.

Between the waves the character does not pick anything up, for the same reason: the loot lies where the next wave comes out. It is
collected when the portal is open.

## Out of Baal's curse

Who fights in sight of the throne is cursed by Baal: slower, and hit half as hard again. So as a wave comes out the character
goes back down the aisle, 50 subtiles from the throne, lets the wave come there and fights it with the corridor behind. One who
fights from afar lays the area skill on the wave first. With one of them on the character already they fight where they stand,
and a wave that the mercenary or a summon holds up at the throne is gone up to after two seconds, not waited for.

## Ready for the next wave

The fifth wave, Lister and their Minions of Destruction, is the hardest: their blows stun, and a stunned character casts nothing. So the
quiet after each wave is used. The belt is refilled from the bag, the area skill is laid where the next wave comes out the moment Baal calls it (traps, which last, before that), and the
character looks once whether they are ready for it. If their mercenary is dead and can be paid for, or too few healing potions
or too little mana are left, they go to town through a portal and come back by it. The waves wait meanwhile.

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
hit-and-run levels, so a town portal stands first, and a retreat keeps what they lost. The copy Baal makes of themselves is left be: what
it loses Baal does not, another takes its place, and it is gone after a trip to town. If the character comes back to the chamber, the
waves are skipped.

## State

The tactic remembers when a wave was last seen, which makes it one of the few with state of its own. The quest keeps the one
instance for the whole run.
