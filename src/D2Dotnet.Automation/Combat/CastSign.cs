using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Combat;

/// <summary>
/// Whether a cast clicked for has gone, looked for at each click: their mana fell by its cost, or the game began to make them wait for it
/// (<see cref="StateId.Cooldown"/>), which a mana potion drunk at the same moment does not hide; or a missile of the spell's own is there that was not; or, for a
/// spell without such a wait, the character began a cast and stood again with more mana than before it.
/// </summary>
// (7 of the 13 Meteors "not cast, their mana did not fall" of run4028, 24 December 2026, had gone: the wait was on from the click the mana
// potion's gift showed at. Taken for uncast, the next was clicked for in vain, 13 clicks and 1.6 s before Lord De Seis at 21:59:08.)
internal sealed class CastSign
{
    private readonly double _cost;
    private readonly bool _cools;
    private readonly Func<bool>? _made;
    private bool _cooling;
    private bool _stood;
    private int _mana;
    private int? _manaAsBegun;

    /// <summary>The mode of a character casting.</summary>
    internal const uint Casting = 10;

    /// <summary>Looks from <paramref name="player"/>, as read before the first click, on.</summary>
    /// <param name="player">Them before the first click.</param>
    /// <param name="cost">What the cast costs.</param>
    /// <param name="cools">Whether the game makes them wait after it.</param>
    /// <param name="made">Whether a missile of the spell's own has come (<see cref="NewMissileOf"/>); null: not looked for.</param>
    public CastSign(MainPlayer player, double cost, bool cools, Func<bool>? made = null) =>
        (_made, MostMana, _mana, _cost, _cools, _cooling, _stood) = (made, player.GetStat(StatId.Mana) ?? 0, player.GetStat(StatId.Mana) ?? 0, cost, cools, Cooling(player), player.IsIdle);

    /// <summary>Tells whether a missile <paramref name="trait"/>'s skill makes is there that was not as this was called; null for a skill without a wait of its own or a missile.</summary>
    // (Fourteen Meteors "not cast" in run4272-run4275 whose three missiles were falling on the very spot: the mana regained is shown in steps as big as the cost, and the game
    // was making them wait for a Blizzard already. Each was clicked for half a second more, the last with the three Ancients running up, a second before the character's
    // death; 20:24:48, 27 December 2026.)
    public static Func<bool>? NewMissileOf(SkillTrait? trait, Func<IReadOnlyList<Missile>> missiles)
    {
        if (trait is not { Missiles.Count: > 0, Cooldown.Ticks: > 0 })
            return null;
        IEnumerable<UnitId> Own() => missiles().Where(m => m.Name is { } name && trait.Missiles.Contains(name, StringComparer.OrdinalIgnoreCase)).Select(m => m.Id);
        var before = Own().ToHashSet();
        return () => Own().Any(id => !before.Contains(id));
    }

    /// <summary>The most mana they had meanwhile: what they regain hides the cost from the mana they began with.</summary>
    public int MostMana { get; private set; }

    /// <summary>True when the cast has gone by <paramref name="now"/>.</summary>
    // (An eighth of the cost: a potion and the mercenary's Meditation gave back 18 of 26 between two looks, and Meditation alone 7 of Static Field's 9. Four of
    // the last five Static Fields "not cast" of run4228 had gone, mana 371 to 369, and two such in a row put the spell aside for 20 s; 27 December 2026.)
    public bool Went(MainPlayer now)
    {
        var mana = now.GetStat(StatId.Mana) ?? 0;
        MostMana = Math.Max(MostMana, mana);
        var began = _cools && !_cooling && Cooling(now);
        _cooling = Cooling(now);
        return Through(now, mana) || began || MostMana - mana >= _cost / 8 || _made?.Invoke() == true;
    }

    // Whether a cast of its own, begun from standing, is over with the mana risen meanwhile: what they regain is shown in steps of 20 and more, as the cast's cost is, and
    // hides Static Field's 9. (Not for a spell with a wait of its own: that shows, and one the game refuses begins and ends as well. Eleven times in twenty runs two
    // such in a row put Static Field aside for 20 s in the middle of a pack; run4233 08:24:16, 27 December 2026.)
    private bool Through(MainPlayer now, int mana)
    {
        var through = now.IsIdle && _manaAsBegun is { } had && !_cools && mana > had;
        if (now.Mode != Casting)
            _manaAsBegun = null;
        else if (_stood)
            _manaAsBegun ??= _mana;
        _stood |= now.IsIdle;
        _mana = mana;
        return through;
    }

    private static bool Cooling(MainPlayer player) => player.States.Contains(StateId.Cooldown);
}
