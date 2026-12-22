# Add a class profile

A [`CharacterProfile`](xref:D2Dotnet.Automation.Characters.CharacterProfile) is a build as data: the skills the character attacks with, where their points go, their buffs, their mercenary, their
belt. The default roles read it, so most builds need no code.

## Write it

[!code-csharp[](../samples/HowTo/ClassProfiles.cs#Profile)]

- **`Skills`** is the attack table, strongest first. The character casts the first one the character has points in, can pay for, and that the
  target does not resist.
- **`Style`** is where the character stands: [`CombatKind`](xref:D2Dotnet.Automation.Characters.CombatKind)`.Ranged` with a clear line within `CastRange`, `Melee` within reach, and so on.
- **`Plan`** spends their points: `Stats` up to their targets and the rest into one stat, `Skills` step by step, each to a
  level. `Respec` and `AfterRespec` describe a reset. Without a plan the points are left unspent.
- **`Belt`** is the columns of the belt, and the spare potions carried beside it.
- **`Immunity`** is what the character does with a monster none of their attacks hurt; left out, it is left alone.
- **`GuideRunewords`** are the runewords the build's guides give them (runes.txt names): the character makes and wears them before
  another runeword their gear's scoring alone would like as much. Left out, the scoring alone decides.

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
