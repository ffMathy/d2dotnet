# Add a boss tactic

An [`IBossTactic`](xref:D2Dotnet.Automation.Combat.IBossTactic) is how one boss is fought. The [`BossFighter`](xref:D2Dotnet.Automation.Combat.BossFighter) asks its tactics from the highest `Priority` down and takes the
first whose `CanUse` holds. The library registers two:

| Tactic | Priority | When |
| --- | --- | --- |
| [`PortalFirstBossTactic`](xref:D2Dotnet.Automation.Combat.PortalFirstBossTactic) | 10 | In the act bosses' levels, and with a `Tracker` in every level: a town portal opened first, a way out that keeps the boss hurt |
| [`PlainBossTactic`](xref:D2Dotnet.Automation.Combat.PlainBossTactic) | 0 | Everywhere: walked up to and fought until dead |

Both fight three or more guards about the boss before the boss themselves.

## Write it

[!code-csharp[](../samples/HowTo/BossTactics.cs#Tactic)]

Return true only when the boss is dead. Do not catch an interrupt (low life, a death): the goal runner brings them back and
the quest asks again, so a tactic must also work with the boss half dead or their portal already standing.

## Register it

The tactics are a fixed list of the [`BossFighter`](xref:D2Dotnet.Automation.Combat.BossFighter)'s registration, so register the class with your list, before
`AddD2Automation`:

[!code-csharp[](../samples/HowTo/BossTactics.cs#Register)]

## Encounters that are more than a fight

The [`BossFighter`](xref:D2Dotnet.Automation.Combat.BossFighter) is asked once the character is there. An encounter where getting the boss is the work belongs beside its quest, which
holds the tactic and calls it itself: [Mephisto's moat](../explanation/encounters/mephisto.md),
[Diablo's seals](../explanation/encounters/diablo-seals.md), [the Ancients](../explanation/encounters/ancients.md) and
[Baal's waves](../explanation/encounters/baal-waves.md).
