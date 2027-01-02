using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Memory;

namespace D2Dotnet.Automation.Survival;

/// <summary>
/// While a quest asks for it (<see cref="During"/>), the character goes home through a portal before their mercenary dies: a healer heals them, and a dead one costs
/// up to 50,000 gold. Looked at by the heartbeat (<see cref="MercenaryGuard"/>), in the middle of a fight too.
/// </summary>
/// <param name="reader">The mercenary's life and the scrolls of Town Portal.</param>
/// <param name="monsters">The enemies about the character.</param>
/// <param name="clock">The time.</param>
// (The user, 2 January 2027, of Baal's quest: "portal out if the mercenary is about to die, so he is treated as a first class citizen". Dead in the Keep's second level from 49 % within four
// seconds, two potions given in them; run4718 21:10:33-21:10:37.)
public sealed class MercenarySaver(GameReader reader, MonsterQueries monsters, TimeProvider clock)
{
    /// <summary>The mercenary's life (percent) at which the character takes them home from monsters the character can kill too.</summary>
    internal const int SavedAt = 35;

    /// <summary>After one such trip, how long the character stays out and fights before the next: these are killed by staying.</summary>
    internal static readonly TimeSpan StaysAtLeast = TimeSpan.FromSeconds(12);

    // How near an enemy is for the mercenary's life to be in question, and how often it is looked at.
    private const int About = 25;
    private static readonly TimeSpan Every = TimeSpan.FromMilliseconds(100);

    private int _asked;
    private bool _tookHome;
    private DateTimeOffset? _outSince;
    private DateTimeOffset _lookedAt = DateTimeOffset.MinValue;

    /// <summary>The mercenary is taken home before they die until what is returned is disposed.</summary>
    public IDisposable During()
    {
        _asked++;
        return new Ends(this);
    }

    /// <summary>Whether the character goes home to save the mercenary.</summary>
    /// <param name="life">The mercenary's life, percent.</param>
    /// <param name="about">The enemies about.</param>
    /// <param name="portals">The town portals carried.</param>
    /// <param name="tookHome">Whether the character went home for it last time out too.</param>
    /// <param name="outFor">How long they have been out of town.</param>
    internal static bool GoesHome(int? life, int about, int portals, bool tookHome, TimeSpan outFor) =>
        life is > 0 and <= SavedAt && about > 0 && portals > 0 && !(tookHome && outFor < StaysAtLeast);

    /// <summary>A look at the mercenary at a beat; throws <see cref="NeedTownException"/> when they are about to die and a quest asked for it.</summary>
    /// <param name="player">The character.</param>
    public void Look(MainPlayer player)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (player.Area == AreaId.None || player.Area.IsTown())
        {
            _outSince = null;
            return;
        }

        var now = clock.GetUtcNow();
        _outSince ??= now;
        if (_asked == 0 || now - _lookedAt < Every)
            return;
        _lookedAt = now;
        var outFor = now - _outSince.Value;
        if (outFor >= StaysAtLeast)
            _tookHome = false;
        if (reader.ReadMonsters().FirstOrDefault(m => m.IsMercenary)?.LifePercent is not ({ } life and > 0 and <= SavedAt)
            || !GoesHome(life, monsters.Enemies(player.Position, About).Count(), reader.ReadInventory().TownPortalCharges(), _tookHome, outFor))
            return;
        _tookHome = true;
        throw new NeedTownException($"The mercenary is at {life}%, about to die: to the healer with them, and back") { Errand = true };
    }

    private sealed class Ends(MercenarySaver saver) : IDisposable
    {
        private bool _ended;

        public void Dispose()
        {
            if (!_ended)
                saver._asked--;
            _ended = true;
        }
    }
}
