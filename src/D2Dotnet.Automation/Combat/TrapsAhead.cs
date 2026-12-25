using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Combat;

/// <summary>
/// A trapper's traps laid where monsters are about to come: before the Ancients' altar is touched, by a seal just opened, where Baal's next
/// wave comes out. They shoot from the first moment, and the character is free to walk.
/// </summary>
// (Kessra laid the first five with the three Ancients already on them: 43 % of their life gone in those 2 s, one Ancient dead and another at
// 44 % when the potions ran out; run4103 17:16:10-17:16:31, 25 December 2026.)
public sealed class TrapsAhead
{
    private readonly GameReader _reader;
    private readonly HeartbeatPlayer _player;
    private readonly IPlayerGrid _grid;
    private readonly SkillMana _mana;
    private readonly SkillCast _cast;
    private readonly ICharacterProfileProvider _profiles;
    private readonly StepScope _steps;
    private readonly ILogger _logger;

    /// <summary>Lays through <paramref name="cast"/>.</summary>
    /// <param name="reader">The traps standing, and how far each kind looks for a target.</param>
    /// <param name="player">The character.</param>
    /// <param name="grid">The ground.</param>
    /// <param name="mana">What a trap costs.</param>
    /// <param name="cast">The casts at the spot.</param>
    /// <param name="profiles">Whether the character is a trapper, and how many traps they lay.</param>
    /// <param name="steps">The step told.</param>
    /// <param name="logger">The log lines.</param>
    public TrapsAhead(GameReader reader, HeartbeatPlayer player, IPlayerGrid grid, SkillMana mana, SkillCast cast, ICharacterProfileProvider profiles, StepScope steps, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(mana);
        ArgumentNullException.ThrowIfNull(cast);
        ArgumentNullException.ThrowIfNull(profiles);
        ArgumentNullException.ThrowIfNull(steps);
        (_reader, _player, _grid, _mana, _cast, _profiles, _steps) = (reader, player, grid, mana, cast, profiles, steps);
        _logger = logger ?? NullLogger.Instance;
    }

    /// <summary>Lays the traps missing by <paramref name="at"/>; false when none was laid (no trapper, none missing, out of reach, no mana).</summary>
    /// <param name="at">Where they will come.</param>
    /// <param name="why">What for, in a player's words.</param>
    /// <param name="until">Ends it early, asked between two traps (they are there).</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    public async Task<bool> LayAsync(Point at, string why, Func<bool>? until = null, CancellationToken cancellationToken = default)
    {
        var player = _player.Player();
        var profile = _profiles.For(player);
        if (profile.Style.Kind != CombatKind.Trapper || player.Position.DistanceTo(at) > RangedPositioning.CastRange
            || TrapPlacement.SkillFrom(profile.Skills.Attacks, s => player.Skills.TryGetValue(s, out var p) && p.Learned > 0
                && _mana.CanCast(player, s, false) && _cast.CanSelect(player, s)) is not { } trap)
            return false;
        var missing = TrapPlacement.Missing(trap, at, _reader.ReadTraps(), profile.Style.Traps, TrapPlacement.Reach(_reader.Database, trap));
        if (_mana.ManaCostOf(player, trap) is > 0 and var cost)
            missing = Math.Min(missing, (int)Math.Floor((player.GetStat(StatId.Mana) ?? 0) / cost));
        if (missing <= 0)
            return false;
        // (An altar or a seal is no ground to lay on, nor to see across: then where the character stands.)
        var spot = TrapPlacement.Spot(player.Position, at, _grid.GridHere()) ?? player.Position;
        var name = SkillWords.Of(trap);
        await _steps.MarkAsync($"laying {name} traps {why}", cancellationToken).ConfigureAwait(false);
        var laid = 0;
        while (laid < missing && until?.Invoke() != true && await _cast.AtSpotAsync(player, spot, trap, "TrapsAhead", cancellationToken).ConfigureAwait(false))
            laid++;
        CombatLog.Line(_logger, $"{laid} {name} trap{(laid == 1 ? "" : "s")} laid ahead, {why}.");
        return laid > 0;
    }
}
