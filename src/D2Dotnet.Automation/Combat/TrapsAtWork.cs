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

    /// <summary>Who stands about, for the traps that shoot at one nearer them whom they do nothing to (null: every trap in reach counts).</summary>
    public MonsterQueries? Monsters { get; init; }

    /// <summary>True when the traps within reach of <paramref name="monster"/> are all the character lays, or all their mana pays for.</summary>
    /// <param name="player">The character.</param>
    /// <param name="monster">The monster they are to hit.</param>
    public bool On(MainPlayer player, Monster monster)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(monster);
        var profile = _profiles.For(player);
        if (TrapOf(player, profile) is not { } trap)
            return false;
        var reach = TrapPlacement.Reach(_reader.Database, trap);
        var shooting = TrapPlacement.ShootingAt(TrapPlacement.Seeing(_reader.ReadTraps(), monster.Position, Grid?.GridHere()), monster, Monsters, player, trap, reach);
        var missing = TrapPlacement.Missing(trap, monster.Position, shooting, profile.Style.Traps, reach);
        return missing == 0 || missing < profile.Style.Traps && !_mana.CanCast(player, trap, false);
    }

    /// <summary>True when a trapper with the mana for a trap has none standing that shoots at <paramref name="monster"/>.</summary>
    /// <param name="player">The character.</param>
    /// <param name="monster">The monster the traps are to hit.</param>
    public bool NoneYet(MainPlayer player, Monster monster)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(monster);
        if (TrapOf(player, _profiles.For(player)) is not { } trap || !_mana.CanCast(player, trap, false))
            return false;
        var reach = TrapPlacement.Reach(_reader.Database, trap);
        return TrapPlacement.Seeing([.. _reader.ReadTraps().Where(t => t.Position.DistanceTo(monster.Position) <= reach)], monster.Position, Grid?.GridHere()).Count == 0;
    }

    /// <summary>
    /// Whether a spot is under the traps that shoot at <paramref name="monster"/> now: at least half of them, and two where two do, reach who stands there, with nothing between. Who walks there takes the
    /// monster along without taking it out of their fire. Null while none shoots at it, or only one of the several the character lays (<see cref="On"/>).
    /// </summary>
    /// <param name="player">The character.</param>
    /// <param name="monster">The monster the traps hit.</param>
    // (Kessra, four sentries beside Hephasto, walked 22 off and Hephasto came along: the traps stood 18 and 23 behind and one saw either of them, so that five were laid
    // anew at arm's length, 100 % to 57 % of the character's life in 2 s; run4484 02:43:14-02:43:18, 30 December 2026.)
    public Func<Point, bool>? Cover(MainPlayer player, Monster monster)
    {
        if (TrapOf(player, _profiles.For(player)) is not { } trap)
            return null;
        var (grid, reach) = (Grid?.GridHere(), TrapPlacement.Reach(_reader.Database, trap) - TrapPlacement.FromTarget);
        int Reaching(IReadOnlyList<Monster> traps, Point at) => TrapPlacement.Seeing([.. traps.Where(t => t.Position.DistanceTo(at) <= reach)], at, grid).Count;
        var traps = _reader.ReadTraps();
        var now = Reaching(traps, monster.Position);
        return IsWorthStayingUnder(now, () => On(player, monster)) ? spot => Reaching(traps, spot) >= Enough(now) : null;
    }

    // (With all of them only, one trap of five out of reach gave the other four up: Lister's eight come down the aisle at Baal's throne, seven steps back in 20 s and 65 steps on, three
    // sentries laid at 00:38:47 and 47 behind at 00:38:56, home at 53 % with two of the eight dead; run4556, 31 December 2026. The same eight, with four traps within 8 of the
    // one fought from the 18th second on, fell in 27 s; run4552 23:27:33-23:28:01.)
    internal static bool IsWorthStayingUnder(int reaching, Func<bool> all) => reaching >= AFew || reaching > 0 && all();

    private const int AFew = 2;

    // (Every one of them asked for, five of the first six steps back so told ended out of the traps' reach, at the Blackened Temple's gate: each trap has to see the spot, and the spot be
    // clear of the monsters; run4557 00:54:34-00:54:55, 31 December 2026.)
    internal static int Enough(int reaching) => Math.Max(Math.Min(reaching, AFew), (reaching + 1) / 2);

    private static SkillId? TrapOf(MainPlayer player, CharacterProfile profile) => profile.Style.Kind != CombatKind.Trapper ? null
        : TrapPlacement.SkillFrom(profile.Skills.Attacks, s => player.Skills.TryGetValue(s, out var p) && p.Learned > 0);
}
