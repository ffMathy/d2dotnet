# Diablo's seals

*Terror's End, Act 4. Code: [`DiabloSealsTactic`](xref:D2Dotnet.Automation.Quests.Act4.DiabloSealsTactic), held by [`TerrorsEnd`](xref:D2Dotnet.Automation.Quests.Act4.TerrorsEnd); his beam: [`DiabloBeamDodge`](xref:D2Dotnet.Automation.Combat.DiabloBeamDodge).*

## The problem

Diablo comes only when the five seals are open *and* the three seal bosses (the Grand Vizier of Chaos, Lord De Seis and the
Infector of Souls) are dead. The sanctuary's layout differs per game, and a seal boss does not always appear beside its seal.

## How it is done

1. **A way out at the entrance.** A town portal is opened where she comes in, and left standing.
2. **The way fought clear.** Until the seals are done the level is fought as one cleared for its monsters
   ([`FieldMode.Clearing`](xref:D2Dotnet.Automation.Survival.FieldMode)): what is in reach is fought before the next hop, and half the mana is kept. Teleporting
   to the nearest seal took her through the middle, with 32 to 47 monsters awake at once.
3. **A side at a time**, with her mana at 70% first: Lord De Seis's seal, the Infector of Souls's two, then the Grand Vizier of
   Chaos's two. At each seal she clears round it, clicks it until it is open, and watches five seconds, within 60 subtiles,
   for a boss. One second within 45 missed Lord De Seis.
4. **Each seal boss** is fought with the [`BossFighter`](xref:D2Dotnet.Automation.Combat.BossFighter), then what is left of his pack, then the loot. One still alive
   after the fight is gone back to, twice at most, before Diablo is waited for.
5. **The Grand Vizier is fire enchanted**, and so are the Storm Casters about him: +75 fire resistance on a kind that resists 60%
   of fire in Normal and 75% in Nightmare, so no fire hurts any of them, in any game. A build whose attacks do not hurt him
   leaves him to the mercenary ([`MercenaryBossFight`](xref:D2Dotnet.Automation.Combat.MercenaryBossFight)): she fights his guards and stays near. Without a living
   mercenary she goes to town for him before that side, twice a game at most. A boss immune to her only by a modifier rolled
   for this game, whom the mercenary does not kill, is left with the game: the next one rolls him anew. One immune in every
   game is not, as another game would bring him back the same. The Trap Assassin takes up Lightning Sentry at 24 in Normal
   for this pack: her fire traps never hurt it.
6. **Mana before Diablo.** She fills it to 70% and goes to the star. Once she met him with 2%, after the teleports between the
   seals.
7. **The wait**, up to 20 seconds. If he does not come, a seal boss was missed: she goes round the seals of those not seen dead
   and fights whoever is there, twice at most, then gives up the try.
8. **The fight**, in a hit-and-run level, so with a town portal standing first ([`PortalFirstBossTactic`](xref:D2Dotnet.Automation.Combat.PortalFirstBossTactic)).

What is open and who is dead is kept for the game ([`ChaosSanctuaryProgress`](xref:D2Dotnet.Automation.Quests.Act4.ChaosSanctuaryProgress)), so a trip to town does not begin it anew.

## The lightning

His Red Lightning Hose is a beam along the line from him to her. Standing in it took her from 76% to 24% in four seconds.
[`DiabloBeamDodge`](xref:D2Dotnet.Automation.Combat.DiabloBeamDodge) is a rule of the fight's loop (order 700). When her life fell by six points or more within a second near
him, she blinks *sideways*: at least 6 subtiles off the line, 14 to 24 from him, with a clear line for her next cast. Away
along the line, the beam would still reach her. A character without a blink who shoots from 14 or more walks aside instead,
to the nearest such spot within 10 steps and within her reach; one who fights him up close relies on potions and the portal.

## Change it

The seals are `VisitAllPresets` of [`QuestSteps`](xref:D2Dotnet.Automation.Quests.QuestSteps), with a callback at each: the same step does any round of objects in a
[quest](../../how-to/quest.md) of yours.
