# Inject an attack strategy

An [`IAttackStrategy`](xref:D2Dotnet.Automation.Combat.IAttackStrategy) decides what the character attacks a target with, and does it, once per call. The fight's loop
([`FightEngine`](xref:D2Dotnet.Automation.Combat.FightEngine)) asks it every time round; where to stand, when to flee and whom to fight first are other roles. Write one
when a [profile](class-profile.md)'s skill table cannot say what you want.

## Write it

The default, [`SkillTableAttack`](xref:D2Dotnet.Automation.Combat.SkillTableAttack), is sealed but registered by its class too, so a strategy can ask it for everything it does
not change itself:

[!code-csharp[](../samples/Roles/CombatRoles.cs#IAttackStrategy)]

- `Choose` tells the rest of the fight what comes next (whether a target is immune to it, whether it stops at the first
  monster it hits), so it must name the skill `AttackAsync` would cast.
- [`SkillCast`](xref:D2Dotnet.Automation.Combat.SkillCast) targets the unit through the game's memory, so the cast lands on it wherever the cursor is. Cast through it
  rather than aim and click yourself.
- `RequiredSkills` lists what the strategy cannot do without.
- A skill the character casts needs a key. The library binds the profile's skills; name yours in the profile's table too.

## Register it

Before `AddD2Automation`:

[!code-csharp[](../samples/HowTo/AttackStrategies.cs#Register)]

```text
services.AddMyAttack().AddD2Automation().AddCharacterProfiles();
```

[`IHurtCheck`](xref:D2Dotnet.Automation.World.IHurtCheck) ("can any of their attacks hurt this monster?") is asked outside a fight too, and is the [`SkillTableAttack`](xref:D2Dotnet.Automation.Combat.SkillTableAttack) as
well. When your strategy hurts what the table cannot, or the other way round, let your class implement both interfaces and
register it under both.

## Smaller changes

| To change | Replace |
| --- | --- |
| Which monster is next | [`ITargetSelector`](xref:D2Dotnet.Automation.Combat.ITargetSelector) |
| What the character does with an immune one | [`IImmunityPolicy`](xref:D2Dotnet.Automation.Combat.IImmunityPolicy), or the profile's [`ImmunityFallback`](xref:D2Dotnet.Automation.Characters.ImmunityFallback) |
| When buffs are cast | [`IBuffStrategy`](xref:D2Dotnet.Automation.Combat.IBuffStrategy) |
| What is cast at a pack before the character teleports to it | [`IPackOpener`](xref:D2Dotnet.Automation.Combat.IPackOpener) |
| One rule of the fight's loop | an [`IFightTactic`](xref:D2Dotnet.Automation.Combat.IFightTactic), with a [`FightEngine`](xref:D2Dotnet.Automation.Combat.FightEngine) registered around it |
