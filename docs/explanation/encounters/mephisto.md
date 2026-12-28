# Mephisto's moat

*The Guardian, Act 3. Code: [`MephistoMoatTactic`](xref:D2Dotnet.Automation.Quests.Act3.MephistoMoatTactic), held by [`TheGuardian`](xref:D2Dotnet.Automation.Quests.Act3.TheGuardian).*

## The problem

Face to face, their lightning took a Sorceress from full life to dead in five seconds. But the third level of the Durance of
Hate is a fixed map with a moat in it, and they do not cross water.

## The trick

The character shows themselves at the near end of the moat and goes round it. They follow the straight way, ends at the water's edge, and
stands there, in reach of their spells, their melee and most of their spells not in reach of them.

```mermaid
flowchart LR
    A["Mana to 80%, short of their reach"] --> B["Shown at the bait"]
    B --> C["Round the moat in four hops"]
    C --> D["Portal cast on the far side"]
    D --> E{"Within reach?"}
    E -- yes --> F["Fought from the far side"]
    E -- "no, up to five rounds" --> B
    E -- "never lured" --> G["The plain fight"]
```

1. **Mana first.** The round is all teleports. Started with a fifth of their mana, the character walked it, and they stayed where they were.
2. **The round.** The spots are the same in every game, and so are the pauses between the hops: they need the time to follow.
3. **The portal** is cast while they are still coming, not under their lightning.
4. **The fight** is from the stand on the far side, and the character returns to the stand whenever the character has drifted from it. If the character
   comes back through their portal with them still at the water, the fight goes on at once, without a new lure.
   While the character fights there, the stand is held ([`HeldGround`](xref:D2Dotnet.Automation.Combat.HeldGround)): the character casts at them
   across the water and never walks closer or round the wall to them. Walking round to them led them into their Blood Lords
   and the Council's hydras, and the character died. Those that come over to them are still fought, and the character still steps out of fire
   and hydras.

## Who can do it

`CanUse` asks for a blink that crosses water and that the character has (Teleport), through [`IMobility`](xref:D2Dotnet.Automation.Movement.IMobility). Anyone else, and anyone they
would not follow in five rounds, has the plain fight, the [`ClearAreaQuest`](xref:D2Dotnet.Automation.Quests.ClearAreaQuest) shape.

## Why the quest holds it

The [`BossFighter`](xref:D2Dotnet.Automation.Combat.BossFighter) asks its tactics once the character has walked up to the boss, and by then they can no longer be lured. So the quest
asks this one itself, before it travels.

## The Hell Gate in a later game

The bridge rises and the red portal to Act 4 opens when Mephisto dies; once the quest is done it stands open in later games
too. [`HellGate`](xref:D2Dotnet.Automation.Quests.Act3.HellGate) walks to it, past what
stands on the way rather than through it for a character who cannot hop, and clicks it. Should no gate be there, it kills
them first (the same fight, the moat trick first). The character is counted through only when the game reads them in another area or
shows the loading screen, and only then waits for the act's closing cinematic; with no gate taken the character is stuck, and the
errand is tried again.
