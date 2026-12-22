# Duriel

*The Seven Tombs, Act 2. Code: [`SevenTombs`](xref:D2Dotnet.Automation.Quests.Act2.SevenTombs).*

## The problem

They stand a few steps from where the character lands, in a small room, with nothing between them. Their cold aura slows them and theirs
charge takes most of a caster's life. There is no room to fight from afar, and leaving the game would heal them.

## How it is done

1. **The true tomb.** Six of the seven tombs are dead ends. The [map generator](../../maps.md) knows which level places the
   Horadric Orifice, so the character goes to that one at once. No tomb is searched.
2. **The staff.** The orifice is clicked, the Horadric Staff put in its panel, and the way down opens beside it. In a later
   try the staff is in already, and the character walks to the orifice and waits for the way down.
3. **A portal first.** The first thing the character does in the lair is open a town portal where the character lands. A flight is then one
   click under their blows, not a cast, and the way back leads to a Duriel as hurt as the character left them: a level with no player in
   it stands still.
4. **The fight**, up to three minutes, by the normal [`FightEngine`](xref:D2Dotnet.Automation.Combat.FightEngine). When their life runs low, the [`ISurvivalPolicy`](xref:D2Dotnet.Automation.Survival.ISurvivalPolicy) takes them
   out through the portal. The lair is one of the hit-and-run levels ([`RetreatOptions`](xref:D2Dotnet.Automation.Survival.RetreatOptions)' `HitAndRunAreas`), so it is never
   avoided after a retreat, and the visit to town is a quick one: healed, the belt and the tome of town portals refilled, their mercenary brought back if they died, back.
5. **The speeches.** Tyrael behind the lair, then Jerhyn in town, both let run in full. Cut short, the quest was not done and
   Duriel had to be fought again.

## When it goes wrong

A try that ends in town begins with the portal: if it still stands, the character returns through it and goes on from step 4. If not,
the character travels to the tomb again.

## Change it

The general rule "a portal before the fight" is [`PortalFirstBossTactic`](xref:D2Dotnet.Automation.Combat.PortalFirstBossTactic). To fight them another way, write
[a quest](../../how-to/quest.md) of your own for `QuestId.Act2TheSevenTombs`.
