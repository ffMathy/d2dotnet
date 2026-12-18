# Mephisto's moat

*The Guardian, Act 3. Code: [`MephistoMoatTactic`](xref:D2Dotnet.Automation.Quests.Act3.MephistoMoatTactic), held by [`TheGuardian`](xref:D2Dotnet.Automation.Quests.Act3.TheGuardian).*

## The problem

Face to face, his lightning took a Sorceress from full life to dead in five seconds. But the third level of the Durance of
Hate is a fixed map with a moat in it, and he does not cross water.

## The trick

She shows herself at the near end of the moat and goes round it. He follows the straight way, ends at the water's edge, and
stands there, in reach of her spells, his melee and most of his spells not in reach of her.

```mermaid
flowchart LR
    A["Mana to 80%, short of his reach"] --> B["Shown at the bait"]
    B --> C["Round the moat in four hops"]
    C --> D["Portal cast on the far side"]
    D --> E{"Within reach?"}
    E -- yes --> F["Fought from the far side"]
    E -- "no, up to five rounds" --> B
    E -- "never lured" --> G["The plain fight"]
```

1. **Mana first.** The round is all teleports. Started with a fifth of her mana, she walked it, and he stayed where he was.
2. **The round.** The spots are the same in every game, and so are the pauses between the hops: he needs the time to follow.
3. **The portal** is cast while he is still coming, not under his lightning.
4. **The fight** is from the stand on the far side, and she returns to the stand whenever she has drifted from it. If she
   comes back through her portal with him still at the water, the fight goes on at once, without a new lure.
   While she fights there, the stand is held ([`HeldGround`](xref:D2Dotnet.Automation.Combat.HeldGround)): she casts at him
   across the water and never walks closer or round the wall to him. Walking round to him led her into his Blood Lords
   and the Council's hydras, and she died. Those that come over to her are still fought, and she still steps out of fire
   and hydras.

## Who can do it

`CanUse` asks for a blink that crosses water and that she has (Teleport), through [`IMobility`](xref:D2Dotnet.Automation.Movement.IMobility). Anyone else, and anyone he
would not follow in five rounds, has the plain fight, the [`ClearAreaQuest`](xref:D2Dotnet.Automation.Quests.ClearAreaQuest) shape.

## Why the quest holds it

The [`BossFighter`](xref:D2Dotnet.Automation.Combat.BossFighter) asks its tactics once she has walked up to the boss, and by then he can no longer be lured. So the quest
asks this one itself, before it travels.

## The Hell Gate in a later game

The bridge rises and the red portal to Act 4 opens when Mephisto dies; once the quest is done it stands open in later games
too. [`HellGate`](xref:D2Dotnet.Automation.Quests.Act3.HellGate) walks to it and clicks it. Should no gate be there, it kills
him first (the same fight, the moat trick first). She is counted through only when the game reads her in another area or
shows the loading screen, and only then waits for the act's closing cinematic; with no gate taken she is stuck, and the
errand is tried again.
