using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Memory;

namespace D2Dotnet.Automation.Combat;

/// <summary>Whether a trapper's traps fight a monster on their own: as many as the character lays stand within reach of it, so nothing of the character's own is missed by walking meanwhile.</summary>
// (Kessra, five Lightning Sentries round Andariel, stood 3 off them from 100 % to 23 % of their life waiting by the traps, and was driven to
// town three times; run4095 14:17:47, 14:18:43 and 14:19:30, 25 December 2026. Five on top of the target, and running in circles while
// they shoot: maxroll.gg's Lightning Sentry and Assassin levelling guides.)
public sealed class TrapsAtWork
{
    private readonly GameReader _reader;
    private readonly SkillMana _mana;
    private readonly ICharacterProfileProvider _profiles;

    /// <summary>Reads the character's traps by <paramref name="reader"/>.</summary>
    /// <param name="reader">The traps standing, and how far each kind looks for a target.</param>
    /// <param name="mana">Whether the character has the mana to lay another.</param>
    /// <param name="profiles">Whether the character is a trapper, and how many traps they lay.</param>
    public TrapsAtWork(GameReader reader, SkillMana mana, ICharacterProfileProvider profiles)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(mana);
        ArgumentNullException.ThrowIfNull(profiles);
        (_reader, _mana, _profiles) = (reader, mana, profiles);
    }

    /// <summary>The ground, for the traps a wall keeps from the monster (null: every trap in reach counts).</summary>
    public IPlayerGrid? Grid { get; init; }

    /// <summary>True when the traps within reach of <paramref name="monster"/> are all the character lays, or all their mana pays for.</summary>
    /// <param name="player">The character.</param>
    /// <param name="monster">The monster they are to hit.</param>
    public bool On(MainPlayer player, Monster monster)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(monster);
        var profile = _profiles.For(player);
        if (profile.Style.Kind != CombatKind.Trapper
            || TrapPlacement.SkillFrom(profile.Skills.Attacks, s => player.Skills.TryGetValue(s, out var p) && p.Learned > 0) is not { } trap)
            return false;
        var missing = TrapPlacement.Missing(trap, monster.Position, TrapPlacement.Seeing(_reader.ReadTraps(), monster.Position, Grid?.GridHere()), profile.Style.Traps, TrapPlacement.Reach(_reader.Database, trap));
        return missing == 0 || missing < profile.Style.Traps && !_mana.CanCast(player, trap, false);
    }
}
