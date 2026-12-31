using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Combat;

/// <summary>Takes down a piece of the character's own Bone Wall or Bone Prison with Unsummon, which every character has from the start and which costs no mana.</summary>
// (The user, 31 December 2026: "There's an unsummon skill that all necromancers have that can remove bone walls again. Maybe that could be useful when stuck." The bones stand 24 s, and in a
// narrow way each of those was waited out. No guide read says whether the game takes a piece for a target: the log line below tells.)
public sealed class BonesTakenDown
{
    // After so many casts that took nothing down it is not tried again.
    private const int Vain = 3;

    // (A cap: the cast's frames and the click's way to the game; it ends as the piece is gone.)
    private static readonly TimeSpan Falls = TimeSpan.FromMilliseconds(1000);

    private readonly SkillCast _cast;
    private readonly MonsterQueries _monsters;
    private readonly HeartbeatPlayer _player;
    private readonly IGameClock _clock;
    private readonly ILogger _logger;
    private int _vain;

    /// <summary>Casts it through <paramref name="cast"/>.</summary>
    /// <param name="cast">The cast at the piece, held as the hovered unit.</param>
    /// <param name="monsters">The bones that stand.</param>
    /// <param name="player">The character, read afresh.</param>
    /// <param name="clock">The wait for the piece to be gone.</param>
    /// <param name="logger">The log lines.</param>
    public BonesTakenDown(SkillCast cast, MonsterQueries monsters, HeartbeatPlayer player, IGameClock clock, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(cast);
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(clock);
        (_cast, _monsters, _player, _clock, _logger) = (cast, monsters, player, clock, logger ?? NullLogger.Instance);
    }

    /// <summary>Takes <paramref name="piece"/> down; false when it still stands.</summary>
    /// <param name="piece">The piece of bone.</param>
    /// <param name="cancellationToken">Ends it early.</param>
    public async Task<bool> TryAsync(Monster piece, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(piece);
        // (A monster's prison is of other pieces, which are broken out of.)
        if (piece.Class != MonsterId.BoneWall || _vain >= Vain)
            return false;
        var player = _player.Player();
        var before = Standing(piece).Count;
        if (!await _cast.OnOwnUnitAsync(player, piece, SkillId.Unsummon, "BonesTakenDown", cancellationToken).ConfigureAwait(false))
        {
            _vain++;
            CombatLog.Line(_logger, $"No Unsummon at the bones in the way: {(player.Skills.ContainsKey(SkillId.Unsummon) ? "no key for it" : "not among the character's skills")}.");
            return false;
        }

        // (Cast at 13:57:31, 31 December 2026, and the piece stood on: whether the game took the click or the skill was not told.)
        var (gone, modes) = await WatchAsync(() => !Standing(piece).Contains(piece.Id), cancellationToken).ConfigureAwait(false);
        _vain = gone ? 0 : _vain + 1;
        CombatLog.Line(_logger, $"Unsummon at a piece of bone {piece.Position.DistanceTo(player.Position):0} off: {(gone ? "gone" : "it still stands")}, {Standing(piece).Count} of {before} left about it; the character's modes after the click: {modes}; the piece's mode {piece.Mode}, life {piece.LifePercent}%.");
        if (!gone && !_compared && Summoned?.Invoke() is { } summoned)
        {
            _compared = true;
            if (await _cast.OnOwnUnitAsync(_player.Player(), summoned, SkillId.Unsummon, "BonesTakenDown", cancellationToken).ConfigureAwait(false))
            {
                var (left, did) = await WatchAsync(() => Summoned.Invoke()?.Id != summoned.Id, cancellationToken).ConfigureAwait(false);
                CombatLog.Line(_logger, $"The same Unsummon at the {summoned.Class}, {summoned.Position.DistanceTo(player.Position):0} off: {(left ? "gone" : "it still stands")}; the character's modes after the click: {did}.");
            }
        }

        return gone;
    }

    /// <summary>A summon of the character's near them, to tell by whether it is the bones the game takes no Unsummon for or the click (none: not told).</summary>
    // (Bones clicked as any unit is, and still the cast never began; run4596 14:24:09, 31 December 2026. Tried once in a run: a summon is cast again for a little mana.)
    public Func<Monster?>? Summoned { get; init; }

    private bool _compared;

    private async Task<(bool Gone, string Modes)> WatchAsync(Func<bool> gone, CancellationToken cancellationToken)
    {
        var modes = new List<string>();
        var went = await _clock.UntilAsync(() =>
        {
            var now = _player.Player();
            var did = $"{now.Mode} with {now.RightSkill}";
            if (modes.Count == 0 || modes[^1] != did)
                modes.Add(did);
            return gone();
        }, Falls, "BonesTakenDown", cancellationToken).ConfigureAwait(false);
        return (went, string.Join(", ", modes));
    }

    private HashSet<UnitId> Standing(Monster piece) => [.. _monsters.StandingBones(piece.Position, 10).Select(b => b.Id)];
}
