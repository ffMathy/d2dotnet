# Duriel

*The Seven Tombs, Act 2. Code: [`SevenTombs`](xref:D2Dotnet.Automation.Quests.Act2.SevenTombs).*

## The problem

He stands a few steps from where she lands, in a small room, with nothing between them. His cold aura slows her and his
charge takes most of a caster's life. There is no room to fight from afar, and leaving the game would heal him.

## How it is done

1. **The true tomb.** Six of the seven tombs are dead ends. The [map generator](../../maps.md) knows which level places the
   Horadric Orifice, so she goes to that one at once. No tomb is searched.
2. **The staff.** The orifice is clicked, the Horadric Staff put in its panel, and the way down opens beside it. In a later
   try the staff is in already, and she walks to the orifice and waits for the way down.
3. **A portal first.** The first thing she does in the lair is open a town portal where she lands. A flight is then one
   click under his blows, not a cast, and the way back leads to a Duriel as hurt as she left him: a level with no player in
   it stands still.
4. **The fight**, up to three minutes, by the normal [`FightEngine`](xref:D2Dotnet.Automation.Combat.FightEngine). When her life runs low, the [`ISurvivalPolicy`](xref:D2Dotnet.Automation.Survival.ISurvivalPolicy) takes her
   out through the portal. The lair is one of the hit-and-run levels ([`RetreatOptions`](xref:D2Dotnet.Automation.Survival.RetreatOptions)' `HitAndRunAreas`), so it is never
   avoided after a retreat, and the visit to town is a quick one: healed, the belt and the tome of town portals refilled, her mercenary brought back if he died, back.
5. **The speeches.** Tyrael behind the lair, then Jerhyn in town, both let run in full. Cut short, the quest was not done and
   Duriel had to be fought again.

## When it goes wrong

A try that ends in town begins with the portal: if it still stands, she returns through it and goes on from step 4. If not,
she travels to the tomb again.

## Change it

The general rule "a portal before the fight" is [`PortalFirstBossTactic`](xref:D2Dotnet.Automation.Combat.PortalFirstBossTactic). To fight him another way, write
[a quest](../../how-to/quest.md) of your own for `QuestId.Act2TheSevenTombs`.
