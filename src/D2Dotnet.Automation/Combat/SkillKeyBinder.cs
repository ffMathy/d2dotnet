using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Movement;
using D2Dotnet.Automation.Session;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Game;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Combat;

// Moved verbatim from the SampleBot's Bot.BindSkillKeysAsync, SkillKeyFailedAsync and _keysCheckedAt (Bot.Core.cs) and
// its SkillKeysOnEntry handler (Bot.Session.cs) at stage 69 of the architecture's migration (step 2), with their comments. The
// hotkeys, the key bindings, their profile and their movement (read at each ask: they are built after this) are given to it;
// the time is the TimeProvider's (the system's in the bot, so the same as DateTime.UtcNow), the line goes through ILogger
// in the same words.

/// <summary>
/// Binds the skills the character casts to the game's skill hotkeys, again after each game entered and when a key did not select
/// its skill.
/// </summary>
public sealed partial class SkillKeyBinder : IGameLifecycleHandler
{
    private readonly ISkillHotkeys _hotkeys;
    private readonly KeyBindingsCache _keys;
    private readonly Func<CharacterProfile> _profile;
    private readonly Func<IMovement> _movement;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;

    private DateTime _keysCheckedAt = DateTime.MinValue;

    /// <summary>The character, whose points tell which skills go first where the keys do not go round (null: as the build lists them).</summary>
    public Func<MainPlayer?>? Player { get; init; }

    /// <summary>Binds <paramref name="profile"/>'s skills and their movement's through <paramref name="hotkeys"/>.</summary>
    /// <param name="hotkeys">Binds the skills to the hotkeys (through the game's memory).</param>
    /// <param name="keys">The game's key bindings, read again around a binding.</param>
    /// <param name="profile">The profile the character plays with: the skills their build casts.</param>
    /// <param name="movement">Their movement: the skills their ways of moving cast.</param>
    /// <param name="time">The time a failed key is checked at (at most every 10 s).</param>
    /// <param name="logger">Where a failed key's line goes.</param>
    public SkillKeyBinder(ISkillHotkeys hotkeys, KeyBindingsCache keys, Func<CharacterProfile> profile, Func<IMovement> movement,
        TimeProvider? time = null, ILogger<SkillKeyBinder>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(hotkeys);
        ArgumentNullException.ThrowIfNull(keys);
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(movement);
        (_hotkeys, _keys, _profile, _movement) = (hotkeys, keys, profile, movement);
        _time = time ?? TimeProvider.System;
        _logger = (ILogger?)logger ?? NullLogger.Instance;
    }

    /// <summary>
    /// Reads the game's skill hotkeys again and binds the skills the bot casts (the class's attack skills, Teleport and
    /// the town portal tome) where one has lost its key: a new game loads the character's saved hotkeys (IceBolt on F1,
    /// FireBolt on F2), undoing the bot's bindings, and a key read before then pressed something else (Teleport's F5
    /// selected nothing for a day and a half: 13,000 "teleports" that never moved them). Returns how many were bound.
    /// </summary>
    /// <param name="cancellationToken">Ends the binding's waits early.</param>
    public async Task<int> BindAsync(CancellationToken cancellationToken = default)
    {
        _keys.Refresh();
        var bound = await _hotkeys.EnsureBoundAsync(SkillTableAttack.SkillsToBind(_profile(), _movement().RequiredSkills, Player?.Invoke()), cancellationToken: cancellationToken).ConfigureAwait(false);
        _keys.Refresh();
        return bound;
    }

    /// <summary>A skill key that did not select its skill: the bindings are read again and bound anew, at most every 10 s.</summary>
    /// <param name="skill">The skill whose key selected nothing.</param>
    /// <param name="cancellationToken">Ends the binding's waits early.</param>
    public async Task KeyFailedAsync(SkillId skill, CancellationToken cancellationToken = default)
    {
        var now = _time.GetUtcNow().UtcDateTime;
        if (now - _keysCheckedAt < TimeSpan.FromSeconds(10))
            return;
        _keysCheckedAt = now;
        var bound = await BindAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        LogBoundAnew(_logger, skill, bound);
    }

    // The skill cast last with a key lent to it: it gives the key on, as a summon does.
    private SkillId? _lentTo;

    /// <summary>
    /// The skill whose key <paramref name="skill"/>, one of the build's without a key of its own, may take over for a cast: the last of the build's that has a
    /// key and waits for one of its own when it is cast again (a summon not called in a fight, or the skill the key was lent to last); null: none.
    /// </summary>
    // (The game has eight skill keys as it comes, and the wind Druid casts nine skills with their wolves; run4387 22:35:16, 28 December 2026: "No key left for SummonSpiritWolf".)
    internal SkillId? LenderFor(MainPlayer player, SkillId skill)
    {
        bool Has(SkillId s) => player.Skills.TryGetValue(s, out var points) && points.Learned > 0;
        // (Everyone's from the start, without a point; no build has a key for it.)
        var everyones = skill == SkillId.Unsummon && player.Skills.ContainsKey(skill);
        if (!Has(skill) && !everyones)
            return null;
        var profile = _profile();
        var quiet = profile.Summons.Where(s => !s.InFight).SelectMany(s => s.AllSkills).Where(s => s != skill && Has(s)).ToHashSet();
        // (The one that throws back who stands in the way is wanted once in a while, the trap by the dead in every fight: it borrows that one's key for the throw. The other way
        // round no Death Sentry was laid in eight runs, a dozen Soul Killers round their own dead and only Fire Blast to hurt them: "No key left for DeathSentry", run4446-4453, 29 December 2026.)
        if ((skill == profile.PushAside || profile.Summons.Any(s => !s.InFight && s.AllSkills.Contains(skill))) && profile.Immunity.AtCorpse is { } blast && Has(blast))
        {
            // (The spell that blows up a corpse is cast every second of a fight: a summon takes the key of a curse kept for the few that are immune. Osmund's golem and that spell took slot 5 from
            // each other 49 times in fourteen minutes; run4588, 31 December 2026.)
            var curses = profile.CorpseFollowUp == blast ? (profile.Immunity.Curses ?? []).Where(s => s != skill && Has(s) && IsOnKey(s)).ToList() : [];
            quiet.UnionWith(curses.Count > 0 ? curses : [blast]);
        }

        // (Of two buffs that cannot stand together, the one put on takes the key of the other.)
        if (profile.Buffs.FirstOrDefault(b => b.ForRuns && b.IsReplacedFor(player) && (b.Skill == skill || b.Until == skill)) is { } pair)
            quiet.Add(pair.Skill == skill ? pair.Until!.Value : pair.Skill);
        if (_lentTo is { } last && last != skill)
            quiet.Add(last);
        if (quiet.Count == 0)
            return null;
        var wanted = SkillTableAttack.SkillsToBind(profile, _movement().RequiredSkills, player);
        return (everyones || wanted.Contains(skill)) && wanted.LastOrDefault(s => quiet.Contains(s) && IsOnKey(s)) is var lender && lender != default ? lender : null;
    }

    private bool IsOnKey(SkillId skill) => _keys.Keys.Skills.Any(b => b.Skill == skill && b.Keys.VirtualKey() is not null);

    /// <summary>Puts <paramref name="skill"/> on the key of the skill that lends it one (<see cref="LenderFor"/>); false when none does.</summary>
    internal async Task<bool> LendAsync(MainPlayer player, SkillId skill, CancellationToken cancellationToken = default)
    {
        if (LenderFor(player, skill) is not { } lender)
            return false;
        // (Ahead of the lender in the list, it takes the lender's key; the others keep theirs.)
        var list = SkillTableAttack.SkillsToBind(_profile(), _movement().RequiredSkills, player)
            .Where(s => s != skill && s != lender && IsOnKey(s)).Append(skill).Append(lender).ToList();
        await _hotkeys.EnsureBoundAsync(list, cancellationToken).ConfigureAwait(false);
        _keys.Refresh();
        _lentTo = skill;
        return IsOnKey(skill);
    }

    // The game loads the character's saved hotkeys with a new game: the bot's own bound again, after every entry (a new
    // game, and a start from the character selection), as GameSession did. (Was the SampleBot's SkillKeysOnEntry: order
    // 100, after the portal of the old game is forgotten, before their corpse is picked up.)

    /// <inheritdoc/>
    public int Order => 100;

    /// <inheritdoc/>
    public ValueTask BeforeLeavingAsync(GameLifecycleContext context, CancellationToken cancellationToken = default) => default;

    /// <inheritdoc/>
    public async ValueTask AfterEnteringAsync(GameLifecycleContext context, CancellationToken cancellationToken = default) =>
        await BindAsync(cancellationToken: cancellationToken).ConfigureAwait(false);

    [LoggerMessage(Level = LogLevel.Information, Message = "{Skill}'s key did not select it: the game's hotkeys read again, {Bound} skills bound anew.")]
    private static partial void LogBoundAnew(ILogger logger, SkillId skill, int bound);
}
