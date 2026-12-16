# Add a class profile

A [`CharacterProfile`](xref:D2Dotnet.Automation.Characters.CharacterProfile) is a build as data: the skills she attacks with, where her points go, her buffs, her mercenary, her
belt. The default roles read it, so most builds need no code.

## Write it

[!code-csharp[](../samples/HowTo/ClassProfiles.cs#Profile)]

- **`Skills`** is the attack table, strongest first. She casts the first one she has points in, can pay for, and that the
  target does not resist.
- **`Style`** is where she stands: [`CombatKind`](xref:D2Dotnet.Automation.Characters.CombatKind)`.Ranged` with a clear line within `CastRange`, `Melee` within reach, and so on.
- **`Plan`** spends her points: `Stats` up to their targets and the rest into one stat, `Skills` step by step, each to a
  level. `Respec` and `AfterRespec` describe a reset. Without a plan the points are left unspent.
- **`Belt`** is the columns of the belt, and the spare potions carried beside it.
- **`Immunity`** is what she does with a monster none of her attacks hurt; left out, it is left alone.
- **`GuideRunewords`** are the runewords the build's guides give her (runes.txt names): she makes and wears them before
  another runeword her gear's scoring alone would like as much. Left out, the scoring alone decides.

The [reference](xref:D2Dotnet.Automation.Characters.CharacterProfile) lists the rest: summons, auras, traps, phases (a build that changes as it
levels), the mana a teleport leaves for the fight.

## Register it

[!code-csharp[](../samples/HowTo/ClassProfiles.cs#Register)]

The profile is chosen when a game begins, by the class read from the game. The last profile registered for a class is the
one played.

## Change a built-in one

A profile is a record, so `with` changes one thing:

[!code-csharp[](../samples/HowTo/ClassProfiles.cs#Variation)]

## When data is not enough

A mechanic no table can say (hammers that spiral, a Meteor that lands late) is a role of its own: see
[an attack strategy](attack-strategy.md). The built-in profiles in
[`Profiles`](https://github.com/ffMathy/d2dotnet/tree/main/src/D2Dotnet.Automation/Characters/Profiles), a file per class, say
where each number comes from.
