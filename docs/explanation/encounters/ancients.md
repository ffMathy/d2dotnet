# The Ancients

*Rite of Passage, Act 5. Code: [`AncientsTactic`](xref:D2Dotnet.Automation.Quests.Act5.AncientsTactic), held by [`RiteOfPassage`](xref:D2Dotnet.Automation.Quests.Act5.RiteOfPassage).*

## The problem

Three bosses at once, on a summit where the rules differ: a town portal resets the fight, so there is no way out that keeps
them hurt. All three must fall in one go.

## How it is done

1. **The altar.** The character walks to it and touches it, unless an Ancient is already awake. *Awake* means alive, not just there:
   on their pedestals they are in memory too, and a try that took that for a fight ended at once.
2. **The speech** is closed each second until the first of them comes down, 20 seconds at most.
3. **Easier ones, when they woke too hard.** Each time they wake they have other modifiers, and a town portal opened on the summit turns them back to stone, whole.
   So when one of them has rolled modifiers that make it immune to everything the character has, or the kill at least half as long again (a Lightning Enchanted one
   loses nothing to Static Field, one with Stone Skin little to any blow or Tornado), or in Hell, where each has two of them, one burns mana away (for one who fights with mana), one is Cursed (its blows make all three strike twice as hard), two of them teleport (they are beside the character together wherever a hop lands) or there is more than one Extra Strong or Extra Fast over the three, the character opens a portal, stays, and touches the altar again. With one portal left the character goes to town through it for more. In the fight, a teleport the blows hold up is tried again for as long as the character's life outlasts two more of the hardest blow of the last ten seconds, and is never below a quarter; nor does the character go home before that because the potions do not keep up: leaving would make all three whole again.
4. **One at a time, the one killed soonest first.** It is not left for a nearer one that takes at least twice as long to kill. What the character's skills do to each at its resistances decides it, so that fewer strike at the character early, and
   the mercenary has the hardest one meanwhile. Each is a fight of the [`BossFighter`](xref:D2Dotnet.Automation.Combat.BossFighter)'s; then the soonest of the rest.
   With one of them left that little but a Meteor hurts (Korlic, immune to cold), the character teleports so far off that it needs the Meteor's whole fall to run up, casts it on its way, stays until it has come down, and does the same again; no weaker spell is cast in between.
5. **Until the quest log says so.** The fight ends when the goal is met, not when none is in sight. For a moment after the
   altar none can be fought, so the character keeps looking before giving up the try.

## What is different here

Arreat Summit is *not* one of the hit-and-run levels ([`RetreatOptions`](xref:D2Dotnet.Automation.Survival.RetreatOptions)), as a portal would bring the Ancients back whole. For
the same reason no portal is left standing for the fight with them, as it is before every other boss, and none is brought along onto the summit. A
retreat leaves the fight, and the next try begins at the altar; should they turn to stone while the character is still there, they are woken again at once.

The level the character should have is the [`ILevellingPlan`](xref:D2Dotnet.Automation.Activities.ILevellingPlan)'s, and the [`EscalatingLevelPolicy`](xref:D2Dotnet.Automation.Goals.EscalatingLevelPolicy) asks for more after a try that drove them
out: here experience is the remedy, not a trick.

## Who they are

"An Ancient" is a test the quest passes along ([`BossContext`](xref:D2Dotnet.Automation.Combat.BossContext)), so the tactic has no list of its own.
