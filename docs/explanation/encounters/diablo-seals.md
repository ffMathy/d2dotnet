# Diablo's seals

*Terror's End, Act 4. Code: [`DiabloSealsTactic`](xref:D2Dotnet.Automation.Quests.Act4.DiabloSealsTactic), held by [`TerrorsEnd`](xref:D2Dotnet.Automation.Quests.Act4.TerrorsEnd); his beam: [`DiabloBeamDodge`](xref:D2Dotnet.Automation.Combat.DiabloBeamDodge).*

## The problem

Diablo comes only when the five seals are open *and* the three seal bosses (the Grand Vizier of Chaos, Lord De Seis and the
Infector of Souls) are dead. The sanctuary's layout differs per game, and a seal boss does not always appear beside its seal.

## How it is done

1. **The seals, nearest first.** The map says where they are. At each she clears round it, clicks it until it is open, and
   watches five seconds, within 60 subtiles, for a boss. One second within 45 missed Lord De Seis.
2. **Each seal boss** is fought with the [`BossFighter`](xref:D2Dotnet.Automation.Combat.BossFighter), then what is left of his pack, then the loot.
3. **Mana before Diablo.** She fills it to 70% and goes to the star. Once she met him with 2%, after the teleports between the
   seals.
4. **The wait**, up to 20 seconds. If he does not come, a seal boss is alive: she goes round the seals again and fights
   whoever is there, twice at most, then gives up the try.
5. **The fight**, in a hit-and-run level, so with a town portal standing first ([`PortalFirstBossTactic`](xref:D2Dotnet.Automation.Combat.PortalFirstBossTactic)).

## The lightning

His Red Lightning Hose is a beam along the line from him to her. Standing in it took her from 76% to 24% in four seconds.
[`DiabloBeamDodge`](xref:D2Dotnet.Automation.Combat.DiabloBeamDodge) is a rule of the fight's loop (order 700). When her life fell by six points or more within a second near
him, she blinks *sideways*: at least 6 subtiles off the line, 14 to 24 from him, with a clear line for her next cast. Away
along the line, the beam would still reach her. A character without a blink has no such rule, and relies on potions and the
portal.

## Change it

The seals are `VisitAllPresets` of [`QuestSteps`](xref:D2Dotnet.Automation.Quests.QuestSteps), with a callback at each: the same step does any round of objects in a
[quest](../../how-to/quest.md) of yours.
