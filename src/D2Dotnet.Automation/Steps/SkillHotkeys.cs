using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;

namespace D2Dotnet.Automation.Steps;

// Moved verbatim from the SampleBot's SkillBinder.Bind at stage 20 of the architecture's migration: the bot's reader, memory
// writer, player, clock, panels, key cache and failure screenshot given to it; its "Bound ..." line in the same words
// through [LoggerMessage]. The skills to bind come from one list (BindList: what the class casts, the mobility skills
// and the Tome of Town Portal), which replaces the three lists of Bot.cs:70, Quests.cs:916 and Program.cs:1746.
// Making the plain attack the left skill (SkillBinder.MakeLeftAttack, section 5.2's SetLeftSkillAsync) is not here: it
// clicks icons found in pictures of the game's window, which this OS-neutral project cannot take (stage 69, step 5:
// Steps.ISkillSelection, implemented by D2Dotnet.Automation.Windows' SkillSelection).
// At stage 60 EnsureBound became EnsureBoundAsync (its wait after each write awaited on the clock).

/// <summary>Binds skills to the game's skill hotkeys by writing its key binding table.</summary>
/// <remarks>
/// Default <see cref="SkillHotkeys"/>. Register one of your own before <c>AddD2Automation</c>, and every consumer
/// takes it.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/StepRoles.cs" region="ISkillHotkeys"/></example>
public interface ISkillHotkeys
{
    /// <summary>
    /// Binds every skill of <paramref name="skills"/> the character has and has not bound yet to a free hotkey slot.
    /// Returns how many were bound.
    /// </summary>
    /// <param name="skills">The skills to bind.</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    Task<int> EnsureBoundAsync(IEnumerable<SkillId> skills, CancellationToken cancellationToken = default);
}

/// <summary>
/// The skill hotkeys bound through the game's memory: each skill's slot entry written (the skill id, and the button it goes on),
/// then read back.
/// </summary>
public sealed partial class SkillHotkeys : ISkillHotkeys
{
    private readonly GameReader _reader;
    private readonly IProcessMemoryWriter? _memory;
    private readonly Func<MainPlayer> _player;
    private readonly IGameClock _clock;
    private readonly Action _closePanels;
    private readonly Action _keysChanged;
    private readonly Action<string> _failed;
    private readonly ILogger _logger;
    private readonly HashSet<string> _toldWithout = [];

    /// <summary>Skill hotkeys over the game's key binding table.</summary>
    /// <param name="reader">Reads the key bindings and finds each slot's entry.</param>
    /// <param name="memory">Writes the entries (the hook's writer); null without the hook, and then nothing is bound.</param>
    /// <param name="player">Reads the player afresh (the skills the character has).</param>
    /// <param name="clock">The waits.</param>
    /// <param name="closePanels">Closes the game's panels once the skills are bound.</param>
    /// <param name="keysChanged">Tells the bot's cached key bindings they changed (read again on next use).</param>
    /// <param name="failed">Reports a skill that could not be bound (logged with a screenshot).</param>
    /// <param name="logger">Where the bindings are logged.</param>
    public SkillHotkeys(GameReader reader, IProcessMemoryWriter? memory, Func<MainPlayer> player, IGameClock clock,
        Action closePanels, Action keysChanged, Action<string> failed, ILogger<SkillHotkeys>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(closePanels);
        ArgumentNullException.ThrowIfNull(keysChanged);
        ArgumentNullException.ThrowIfNull(failed);
        (_reader, _memory, _player, _clock, _closePanels, _keysChanged, _failed) = (reader, memory, player, clock, closePanels, keysChanged, failed);
        _logger = logger ?? (ILogger)Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;
    }

    /// <summary>
    /// Which skills their key puts on the left button (<see cref="Characters.CharacterProfile.OnLeft"/>: the attacks of a build that
    /// holds an aura on the right one); none unless given.
    /// </summary>
    public Func<SkillId, bool> OnLeft { get; init; } = _ => false;

    /// <summary>
    /// The one list of skills to bind, in the order the free keys go: the skills their ways of moving need
    /// (<paramref name="mobilitySkills"/>: Teleport), the Tome of Town Portal, then the skills the class casts
    /// (<paramref name="castSkills"/>; the profile's <c>SkillsToBind</c>), each once. A skill the character does not have is skipped
    /// when bound. (The way round and the way home first: with their keys reset, three skills of one point each took the last
    /// free keys before Teleport, and the character walked Travincal on foot into the High Council, 17 December 2026.)
    /// </summary>
    public static IReadOnlyList<SkillId> BindList(IEnumerable<SkillId> castSkills, IEnumerable<SkillId> mobilitySkills)
    {
        ArgumentNullException.ThrowIfNull(castSkills);
        ArgumentNullException.ThrowIfNull(mobilitySkills);
        return mobilitySkills.Append(SkillId.TomeOfTownPortal).Concat(castSkills).Distinct().ToList();
    }

    /// <inheritdoc/>
    public async Task<int> EnsureBoundAsync(IEnumerable<SkillId> skills, CancellationToken cancellationToken = default)
    {
        var player = _player();
        var keys = _reader.ReadKeyBindings();
        var had = skills.Where(s => player.Skills.ContainsKey(s)).Distinct().ToList();
        // (A key for an item's charges names the item: without it the key selects a skill the character does not have, and does nothing. The wand of Lower Resistance was taken in
        // hand twice against Talic and no curse cast: "LowerResist's key did not select it", run4542 20:33:23 and 20:33:33, 30 December 2026.)
        UnitId? ItemOf(SkillId s) => player.Skills[s] is { Charges: > 0 } charges ? charges.Item : null;
        bool Right(SkillBinding b, SkillId s) => b.Skill == s && b.Left == OnLeft(s) && b.Item == ItemOf(s);
        if (had.All(s => keys.Skills.Any(b => Right(b, s))))
            return 0;

        // Binding a skill to a key takes it off its old key, so probing the icons undoes earlier bindings: each skill
        // goes back to the slot it had, the new ones to slots that have a key and no skill.
        var slotOf = new Dictionary<SkillId, int>();
        for (var i = 0; i < keys.Skills.Count; i++)
        {
            if (had.Contains(keys.Skills[i].Skill))
                slotOf.TryAdd(keys.Skills[i].Skill, i);
        }

        // Free: a slot with a key and no wanted skill (an earlier probe leaves a stray skill such as Attack in it).
        var free = Enumerable.Range(0, keys.Skills.Count)
            .Where(i => !had.Contains(keys.Skills[i].Skill) && keys.Skills[i].Keys.VirtualKey() is not null).ToList();
        // (Every one of them: one was kept back for the probes of the skill selection, which are no more, and Iron Maiden went without a
        // key beside a free one once Bone Spear had its point: no curse on Duriel in six rounds, run3911 11:14:30, 23 December 2026.) With none left, one earlier in the list takes the slot of the last one
        // later in it that has one: Teleport the key of a skill of one point, never the other way round.
        foreach (var skill in had.Where(s => !slotOf.ContainsKey(s)).ToList())
        {
            if (free.Count > 0)
            {
                slotOf[skill] = free[0];
                free.RemoveAt(0);
            }
            else if (had.Skip(had.IndexOf(skill) + 1).LastOrDefault(slotOf.ContainsKey) is { } later && slotOf.ContainsKey(later))
            {
                slotOf[skill] = slotOf[later];
                slotOf.Remove(later);
            }
        }

        // (Told, once for each set of them: Static Field went without for fourteen runs, and only two lost fights with Duriel showed it; run4204, 27 December 2026.)
        var without = string.Join(", ", had.Where(s => !slotOf.ContainsKey(s)));
        if (without.Length > 0 && _toldWithout.Add(without))
            LogNoKey(_logger, without);

        // Written into the game's binding table (the skill id, and the button, 0 for the right one and 1 for the left): the skill selection's way, a key on the
        // hovered icon, took nothing since the bot's hover is not seen in that menu (twelve seconds of probing at every
        // town visit, and the probes took Teleport, Fire Ball and the tome off their keys).
        if (_memory is not { } memory)
            return 0;
        var bound = 0;
        foreach (var (skill, slot) in slotOf.Where(p => !Right(keys.Skills[p.Value], p.Key)))
        {
            var address = _reader.SkillKeyBindingAddress(slot);
            var entry = _reader.Process.ReadBytes(address, 0x1c);
            BitConverter.TryWriteBytes(entry.AsSpan(0), (int)skill);
            BitConverter.TryWriteBytes(entry.AsSpan(4), ItemOf(skill)?.Value ?? uint.MaxValue);
            BitConverter.TryWriteBytes(entry.AsSpan(8), OnLeft(skill) ? 1 : 0);
            memory.Write(address, entry);
            // (Until the table reads it back; 50 ms, the fixed wait it was, caps a write the game undid.)
            if (await _clock.UntilAsync(() => _reader.ReadKeyBindings().Skills[slot].Skill == skill, TimeSpan.FromMilliseconds(50), "SkillBinder.Bind",
                    cancellationToken).ConfigureAwait(false))
            {
                LogBound(_logger, skill, slot + 1, OnLeft(skill) ? ", on the left button" : "");
                bound++;
            }
            else
            {
                _failed($"Could not bind {skill} to slot {slot + 1} (it holds {_reader.ReadKeyBindings().Skills[slot].Skill}).");
            }
        }

        _closePanels();
        _keysChanged();
        return bound;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "No key left for {Skills}: cast only with one lent.")]
    private static partial void LogNoKey(ILogger logger, string skills);

    [LoggerMessage(Level = LogLevel.Information, Message = "Bound {Skill} to slot {Slot}{Button}.")]
    private static partial void LogBound(ILogger logger, SkillId skill, int slot, string button);
}
