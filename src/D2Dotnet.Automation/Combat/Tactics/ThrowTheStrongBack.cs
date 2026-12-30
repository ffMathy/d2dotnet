using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Combat;

/// <summary>
/// A champion or a named monster at arm's length that strikes hard and that the character cannot walk away from is thrown back with the build's skill for it
/// (<see cref="Characters.CharacterProfile.PushAside"/>): no stun holds one, and standing by it is a blow taken.
/// </summary>
// (Two steps from a unique Urdar, chilled to 35 % of their pace, Kessra stood by five traps at 88 % of their life, "no danger", and one blow left 50 %; run4505 08:53:30-08:53:32,
// 30 December 2026. In 40 looks after a Mind Blast it held no champion and no unique, and diablo.fandom.com's "Stuns" says uniques are immune; Psychic Hammer throws one back in 50 to 100 %
// of the casts by its level, a boss in 25 to 99 %: skills.txt's Param3 to Param6, strategywiki.org "Shadow Disciplines".)
public sealed class ThrowTheStrongBack : IFightTactic
{
    private readonly MonsterQueries _monsters;
    private readonly PushAside _push;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private DateTimeOffset _last;

    // The one thrown last and how far off it was, to tell once whether it went.
    private (UnitId Id, int Off)? _thrown;

    // Between two throws for a character who has to cast to hurt anything: most of their casts stay attacks. A trapper's traps fight meanwhile.
    private static readonly TimeSpan Between = TimeSpan.FromSeconds(2);

    // Within this of the character another strong one comes up as the first is thrown: thrown in turn at every tick, nothing else was done.
    // (A unique Venom Lord and its champions in the Chaos Sanctuary: nine throws in 6 s and no attack, the traps run out meanwhile and none of them hurt; run4509 09:24:11-09:24:16,
    // 30 December 2026.)
    private const int Others = 10;

    // When one thrown is looked at, for the log alone: 70 ms after the cast it had not moved yet.
    private static readonly TimeSpan Flown = TimeSpan.FromMilliseconds(300);

    /// <summary>Throws through <paramref name="push"/>.</summary>
    /// <param name="monsters">The enemies near the character.</param>
    /// <param name="push">The throw.</param>
    /// <param name="clock">The time of the last one.</param>
    /// <param name="logger">The log lines.</param>
    public ThrowTheStrongBack(MonsterQueries monsters, PushAside push, IGameClock clock, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(push);
        ArgumentNullException.ThrowIfNull(clock);
        (_monsters, _push, _time, _logger) = (monsters, push, clock.Time, logger ?? NullLogger.Instance);
    }

    /// <summary>Whether the character's traps fight a monster on their own (<see cref="TrapsAtWork"/>): one alone is thrown again at once then (null: never).</summary>
    public Func<MainPlayer, Monster, bool>? TrapsWork { get; init; }

    /// <inheritdoc/>
    // (After the stun of those it holds, 555.)
    public int Order => 556;

    // The nearest at arm's length that strikes hard, is no stun's and is not walked away from (one a summon or the mercenary holds strikes at them).
    // (One that will be there before the character's next cast is over counts too. A unique Maw Fiend, thrown to 9 off, was back at 3 as a round's third trap went down: 98 % to 31 % of Kessra's
    // life in one blow, and the game was left; run4511 10:20:03-10:20:05, 30 December 2026.)
    internal static Monster? Strong(MonsterQueries monsters, MainPlayer player) => monsters.AtArmsLengthWithin(player.Position, player.CastingFrames / 25.0)
        .Where(m => m.Type is MonsterType.Champion or MonsterType.Unique or MonsterType.SuperUnique && !DefaultSurvivalPolicy.ActBosses.Contains(m.Class) && monsters.StrikesHard(player, m)
            && (monsters.KeepsUp(m, player) || monsters.CatchesSlowed(m, player)) && !monsters.AllHeld([m], player.Position))
        .MinBy(m => m.Position.DistanceTo(player.Position));

    // With its guards about the character it is not alone: thrown, it comes back, and they strike on meanwhile.
    // (A Blood Clan's leader in the Halls of Pain, thrown eleven times in 6 s with four of its guards at the character: one attack and one round of traps, 95 % to 55 % of Kessra's life;
    // run4527 17:29:58-17:30:09, 30 December 2026.)
    private bool IsAmongACrowd(MainPlayer player, Monster strong) =>
        _monsters.Enemies(player.Position, StunTheCrowd.Close).Count(m => m.Id != strong.Id && !_monsters.AllHeld([m], player.Position)) >= StunTheCrowd.Crowd;

    /// <inheritdoc/>
    public async ValueTask<TacticResult> TryAsync(FightContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        var player = context.Player;
        if (_thrown is { } last && _time.GetUtcNow() - _last >= Flown)
        {
            _thrown = null;
            if (_monsters.Enemies(player.Position, 40).FirstOrDefault(m => m.Id == last.Id) is { } went)
                CombatLog.Line(_logger, $"{went.Class} thrown from {last.Off} to {player.Position.DistanceTo(went.Position):F0} off, mode {went.Mode}, {(_time.GetUtcNow() - _last).TotalMilliseconds:F0} ms after (life {player.LifePercent}%).");
        }

        if (Strong(_monsters, player) is not { } strong
            || _time.GetUtcNow() - _last < Between && (TrapsWork?.Invoke(player, strong) != true
                || _monsters.Enemies(player.Position, Others).Any(m => m.Id != strong.Id && Engagement.IsPrize(m) && _monsters.StrikesHard(player, m)) || IsAmongACrowd(player, strong))
            || !await _push.TryAsync(player, strong, cancellationToken).ConfigureAwait(false))
            return TacticResult.Pass;
        (_last, _thrown) = (_time.GetUtcNow(), (strong.Id, (int)player.Position.DistanceTo(strong.Position)));
        return TacticResult.Handled;
    }
}
