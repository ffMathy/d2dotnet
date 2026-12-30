# Diablo's seals

*Terror's End, Act 4. Code: [`DiabloSealsTactic`](xref:D2Dotnet.Automation.Quests.Act4.DiabloSealsTactic), held by [`TerrorsEnd`](xref:D2Dotnet.Automation.Quests.Act4.TerrorsEnd); their beam: [`DiabloBeamDodge`](xref:D2Dotnet.Automation.Combat.DiabloBeamDodge).*

## The problem

Diablo comes only when the five seals are open *and* the three seal bosses (the Grand Vizier of Chaos, Lord De Seis and the
Infector of Souls) are dead. The sanctuary's layout differs per game, and a seal boss does not always appear beside its seal.

## How it is done

1. **A way out at the entrance.** A town portal is opened where the character comes in, and left standing.
2. **The way fought clear.** Until the seals are done the level is fought as one cleared for its monsters
   ([`FieldMode.Clearing`](xref:D2Dotnet.Automation.Survival.FieldMode)): what is in reach is fought before the next hop, and half the mana is kept. Teleporting
   to the nearest seal took them through the middle, with 32 to 47 monsters awake at once.
3. **A side at a time**, with their mana at 70% first: Lord De Seis's seal, the Infector of Souls's two, then the Grand Vizier of
   Chaos's two. At each seal the character clears round it, clicks it until it is open, and at the seal that
   calls the side's boss (the game gives each of those an opening of its own) watches up to five seconds, within 60 subtiles,
   for them; from the other seal of a side the character walks on at once. One second within 45 missed Lord De Seis.
4. **Each seal boss** is fought with the [`BossFighter`](xref:D2Dotnet.Automation.Combat.BossFighter), then what is left of their pack, then the loot. One still alive
   after the fight is gone back to, twice at most, before Diablo is waited for.
5. **The Grand Vizier is fire enchanted**: +75 fire resistance on a kind that resists 60% of fire in Normal and 75% in Nightmare,
   so no fire hurts them, in any game. The Storm Casters about them do not get the +75, and fire takes them down, slowly. A build whose attacks do not hurt them
   leaves them to the mercenary ([`MercenaryBossFight`](xref:D2Dotnet.Automation.Combat.MercenaryBossFight)): the character fights their guards and stays near. Without a living
   mercenary the character goes to town for them before that side, twice a game at most. A boss immune to them only by a modifier rolled
   for this game, whom the mercenary does not kill, is left with the game: the next one rolls them anew. One immune in every
   game is not, as another game would bring them back the same. The Trap Assassin takes up Lightning Sentry at 24 in Normal
   for this pack: their fire traps never hurt the Vizier.
   A seal boss that only the blasts of the dead hurt is fought where it is met, on the way to another seal too, while its guards live to be blown up beside it.
6. **Mana before Diablo.** The character fills it to 70% and goes to the star: with Teleport to a spot 7 beside it, since Diablo comes up on it, and opens
   a town portal there as the way out before they come. Once the character met them with 2%, after the teleports between the
   seals.
7. **The wait**, up to 20 seconds. If they do not come, a seal boss was missed: the character goes round the seals of those not seen dead
   and fights whoever is there, twice at most, then gives up the try.
8. **The fight**, in a hit-and-run level, so with a town portal standing first ([`PortalFirstBossTactic`](xref:D2Dotnet.Automation.Combat.PortalFirstBossTactic)).

What is open and who is dead is kept for the game ([`ChaosSanctuaryProgress`](xref:D2Dotnet.Automation.Quests.Act4.ChaosSanctuaryProgress)), so a trip to town does not begin it anew.

## The lightning

Their Red Lightning Hose is a beam along the line from them to them. Standing in it took them from 76% to 24% in four seconds.
[`DiabloBeamDodge`](xref:D2Dotnet.Automation.Combat.DiabloBeamDodge) is a rule of the fight's loop (order 540), asked before anything is cast at them.
The moment Diablo casts it (their casting mode, which no other skill of theirs uses), or when the character's life fell by six points or more within a second near
them, the character blinks *sideways*: at least 6 subtiles off the line, 14 to 24 from them, with a clear line for their next cast. Away
along the line, the beam would still reach them. A character without a blink who shoots from 14 or more walks aside instead,
to the nearest such spot within 10 steps and within their reach; one who fights them up close goes *in*, to Diablo's
side, instead of out of the lightning ([`LightningDodge`](xref:D2Dotnet.Automation.Combat.LightningDodge) leaves them there within
12 steps of a boss): it is thrown at those further off, and the potions keep up with what Diablo deals up close.
On the way out to town it is the same: a few steps off the line before the portal is cast, and again while it rises.

## The Bone Prison

Diablo shuts the character in with a Bone Prison and turns the lightning on it. Its four pieces are walls, not monsters: they are
no guards of the boss, no pack and no danger. A character who cannot teleport out goes on casting at
Diablo when the skill lands over the bars (a Fissure, not a bolt), and else breaks the nearest piece before
anything else ([`BreakOut`](xref:D2Dotnet.Automation.Combat.BreakOut)); before either, the
character opens a town portal between the bars, unless theirs stands there already. No step aside is left in there, so once the lightning strikes they go home through it at
once, and come back to a Diablo who is still hurt.

## Change it

The seals are `VisitAllPresets` of [`QuestSteps`](xref:D2Dotnet.Automation.Quests.QuestSteps), with a callback at each: the same step does any round of objects in a
[quest](../../how-to/quest.md) of yours.
