using System.Globalization;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Combat;

/// <summary>
/// What each pack was said to take of them (<see cref="IThreatAssessment"/>, a fight to the end) beside what it took, one line a
/// pack in the log: their life is read at every heartbeat and each fall of it added up, so what a potion, leech or regeneration
/// gives back is not taken off. It only reads and tells; nothing asks it.
/// </summary>
/// <remarks>
/// A pack is those that were near them together (within <see cref="ThreatTracker.FightRange"/>), as many as there were at the most
/// while one of them still was: it is over when others alone are there, when nobody has been for <see cref="Quiet"/>, when the character
/// leaves the level, and when the character dies. (Counted until nobody was near, one "pack" was 148 monsters in 79 s of hopping, and
/// what was said of it was said of 16, 14 December 2026, 22:54:58.) Who hit them the
/// game does not say: a fall is shared among those that were seen striking within <see cref="StruckWithin"/> before it. Between
/// two beats a gain and a loss are seen as one, so what is added up is the least the character lost; the longest such gap is told.
/// </remarks>
/// <param name="threats">What the pack is said to take, asked late (it reads them through the heartbeat this guard is in).</param>
/// <param name="logger">The line a pack.</param>
public sealed class PackLedger(Lazy<IThreatAssessment> threats, ILogger<PackLedger>? logger = null) : IHeartbeatGuard
{
    /// <summary>How long nobody is near them before a pack is over.</summary>
    public static readonly TimeSpan Quiet = TimeSpan.FromSeconds(1.5);

    /// <summary>How long after a strike was seen a fall of their life is laid to who struck (a shot flies about a second).</summary>
    public static readonly TimeSpan StruckWithin = TimeSpan.FromSeconds(1);

    // The monsters are looked at this often, and whenever their life fell.
    private static readonly TimeSpan Look = TimeSpan.FromMilliseconds(100);

    // A beat later than this after the last belongs to another stretch (a load, a new game).
    private static readonly TimeSpan Lost = TimeSpan.FromSeconds(5);

    // Farther than anybody runs between two beats: a hop. An arm's length. How far off a living monster is read for certain. The share of their life from which a fall is a blow, not a trickle (poison, burning ground).
    private const int Hop = 7, Arm = 4, Loaded = 25;
    private const double Blow = 0.01;

    // The share of their life from which a fall can be a burst's.
    private const double BurstTakes = 0.05;

    private readonly Lock _gate = new();
    private readonly BurstWitness _bursts = new();
    private readonly ILogger _logger = logger ?? (ILogger)NullLogger.Instance;
    private Pack? _pack;

    /// <summary>What flies and burns near them, and which monsters blow up as they die: told who was about one that did beside them (null: not told).</summary>
    public (Func<IReadOnlyList<Missile>> Missiles, Func<Monster, bool> Bursts)? Bursting { get; init; }

    /// <summary>
    /// Told of each pack fought out, and of each that took more than it was said to: where, what it was said to take of them, and
    /// what it took (null: nobody is told).
    /// </summary>
    public Action<AreaId, double, double>? Fought { get; init; }

    /// <summary>
    /// Told of each kind in such a pack: what those of it were said to take of them, and what they took (null: nobody is told). A fall of life nobody was seen
    /// striking for is shared as what was said is.
    /// </summary>
    public Action<MonsterId, double, double>? FoughtKind { get; init; }

    /// <summary>
    /// Told of each super unique (superuniques.txt's row) that fell near them, whoever killed them and whatever was shot at (null:
    /// nobody is told).
    /// </summary>
    // (The Grand Vizier of Chaos died in the stream sent at a guard before them, and was looked for until the game was left; run3872,
    // 21:01:17, 22 December 2026.)
    public Action<int>? SuperUniqueFell { get; init; }

    /// <summary>Those lying dead near the character (null: not read): a super unique among them fell, however far off it stood.</summary>
    // (Lord De Seis stood behind their Doom Knights, beyond the reach the living are looked at in, as an Abyss went at one of those; not seen to fall,
    // the character went home a second later, and De Seis was looked for by an open seal in try after try; run4164 12:06:18-12:13:40, 26 December 2026.)
    public Func<IReadOnlyList<Monster>>? Dead { get; init; }

    /// <summary>Told after each fight, for each kind in it: its seconds near them and striking, and whether the character died or fled (null: nobody is told).</summary>
    public Action<MonsterId, double, double, bool>? Struck { get; init; }

    /// <summary>Told of a kind that alone struck as a tenth of their whole life or more fell at once (null: nobody is told).</summary>
    // (By monstats.txt an Ancient's blow is 4 to 7: what they hit with is in the weapon they carry. Measured, 247 of 1,037; run4257 14:00:28, 27 December 2026.)
    public Action<MonsterId>? HitHard { get; init; }

    // The share of their life in one fall that is a hard blow (as MonsterQueries.StrikesHard has it of the tables).
    private const double Hard = 0.1;

    /// <summary>
    /// What the character is doing, told with the longest gap between two beats of a pack (null: not told): which step held their life
    /// unlooked at (the gaps of 0.4 to 1.1 s in the Chaos Sanctuary and the River of Flame, December 2026).
    /// </summary>
    public Func<string>? Doing { get; init; }

    /// <summary>After the stop key, before the death (which ends the beat): the blow that killed them belongs to the pack.</summary>
    public int Order => DeathGuard.DefaultOrder - 10;

    /// <inheritdoc/>
    public void Check(HeartbeatContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Note(context.Now, context.Player, () => context.State.Monsters);
    }

    /// <summary>The character is <paramref name="character"/> at <paramref name="now"/>, with <paramref name="monsters"/> about.</summary>
    /// <param name="now">When the character was read.</param>
    /// <param name="character">Them, as read.</param>
    /// <param name="monsters">The monsters, read only when they are looked at.</param>
    public void Note(DateTimeOffset now, MainPlayer character, Func<IReadOnlyList<Monster>> monsters)
    {
        ArgumentNullException.ThrowIfNull(character);
        ArgumentNullException.ThrowIfNull(monsters);
        lock (_gate)
        {
            if (_pack is { } old && (old.Area != character.Area || now - old.LastBeat > Lost))
                End("left");
            if (character.Area == AreaId.None || character.Area.IsTown())
                return;
            var dead = DeathGuard.IsDead(character);
            if (_pack is null && dead)
                return;
            var fell = _pack?.Beat(now, character, Doing) ?? 0;
            if (fell > 0 || now - _looked >= Look || now < _looked)
            {
                _looked = now;
                var all = monsters();
                // (The dead are read only when a super unique of the last look is not among the living.)
                if (_superUniques.Exists(id => all.All(m => m.Id != id)))
                {
                    foreach (var body in Dead?.Invoke() ?? [])
                    {
                        if (body.SuperUniqueId is { } row)
                            SuperUniqueFell?.Invoke(row);
                    }
                }

                _superUniques = [.. all.Where(m => m.IsEnemy && m.SuperUniqueId is not null).Select(m => m.Id)];

                if (Bursting is { } about)
                {
                    if (fell >= BurstTakes * (character.GetStat(StatId.MaxLife) ?? 0) && _bursts.Burst(all, fell) is { } burst)
                        _logger.Log(LogLevel.Information, "{Line}", burst);
                    _bursts.Look(character.Position, all, about.Bursts, about.Missiles);
                }

                var near = all.Where(m => m.IsEnemy && m.Position.DistanceTo(character.Position) <= ThreatTracker.FightRange).ToList();
                // (What the character lost in this beat is the old pack's still.)
                if (_pack is { } last && near.Count > 0 && !last.Has(near))
                {
                    last.Fallen(character, all, SuperUniqueFell);
                    last.Seen(now, character, [], fell, null, HitHard);
                    End("others came");
                    fell = 0;
                }

                if (_pack is null && near.Count > 0)
                    _pack = new Pack(now, character);
                _pack?.Fallen(character, all, SuperUniqueFell);
                _pack?.Seen(now, character, near, fell, dead ? null : threats, HitHard);
            }

            if (dead)
                End("the character died");
            else if (_pack is { } pack && now - pack.LastNear > Quiet)
                End("over");
        }
    }

    private DateTimeOffset _looked = DateTimeOffset.MinValue;
    private List<UnitId> _superUniques = [];
    private string _them = "";

    private void End(string how)
    {
        if (_pack is { Said: not null } pack)
        {
            _logger.Log(LogLevel.Information, "{Line}", pack.Told(how));
            // (What it was said of, for the fights that tell something: the assessment can be asked again of the very same.)
            // (One broken off was said of whole and took a part: it counts when it took more than that, or lasted half the time it was
            // said to. What is said counts up to their life: one wild guess does not make good for many too low.)
            // (What the tables said, not what was scaled by the tries before: else each try's measure would be of the last.)
            var said = Math.Min(pack.Said.Value.Report.LifeShare / pack.Said.Value.Report.Measured, 1) * pack.Said.Value.Life;
            if ((pack.Killed && how is ("over" or "the character died")) || pack.Lost > said || (pack.Killed && pack.Seconds >= pack.Said.Value.Report.Seconds / 2))
            {
                Fought?.Invoke(pack.Area, said, pack.Lost);
                foreach (var (kind, share) in pack.Said.Value.Report.ByKind)
                    FoughtKind?.Invoke(kind, said * share, pack.TakenBy.GetValueOrDefault(kind) + (pack.Unseen * share));
            }

            // (Each kind's time near them and striking; the character fled when the character left it hurt.)
            foreach (var (kind, (near, striking)) in pack.ByKind)
                Struck?.Invoke(kind, near, striking, how == "the character died" || (how == "left" && pack.Lost > 0));
            if (pack.Counts)
            {
                if (pack.Character != _them)
                    _logger.Log(LogLevel.Information, "{Line}", $"Pack met by: {_them = pack.Character}");
                _logger.Log(LogLevel.Information, "{Line}", $"Pack made of: {pack.Made}");
            }
        }

        _pack = null;
    }

    // One pack, from the first of them near them to the last.
    private sealed class Pack(DateTimeOffset began, MainPlayer character)
    {
        private readonly double _most = Math.Max(1, character.GetStat(StatId.MaxLife) ?? 1), _first = character.GetStat(StatId.Life) ?? 0;
        private readonly Dictionary<UnitId, (MonsterId Class, DateTimeOffset Struck)> _met = [];
        private readonly Dictionary<MonsterId, double> _by = [];
        private readonly HashSet<UnitId> _killed = [];
        private HashSet<UnitId> _of = [];
        private Dictionary<UnitId, (Point At, int? SuperUnique, int? Life)> _near = [];
        private double _all = character.GetStat(StatId.MaxLife) ?? 0;
        private double _life = character.GetStat(StatId.Life) ?? 0, _lowest = character.GetStat(StatId.Life) ?? 0;
        private double _lost, _trickled, _hardest, _seconds, _nearSeconds, _armSeconds, _strikingSeconds;
        private int _blows, _hops, _largest;
        private Point _at = character.Position;
        private TimeSpan _gap;
        private string? _gapIn;

        // Each kind's seconds near them and seconds striking, summed over those of it (how much of the time a kind strikes, 15 December
        // 2026: of ten near them about one).
        private readonly Dictionary<MonsterId, (double Near, double Striking)> _byKind = [];
        private Dictionary<MonsterId, (int Near, int Striking)> _kinds = [];
        private DateTimeOffset _sampled = began;
        private (int Near, int Arm, int Striking) _sample;

        public AreaId Area { get; } = character.Area;

        public DateTimeOffset LastBeat { get; private set; } = began;

        public DateTimeOffset LastNear { get; private set; } = began;

        // What was said when the pack was at its largest, and the life the character had then.
        public (ThreatReport Report, double Life)? Said { get; private set; }

        // Some of them died, or the character was hurt.
        public bool Killed => _killed.Count > 0;

        public double Lost => _lost;

        // What each kind took, and what fell with nobody seen striking.
        public IReadOnlyDictionary<MonsterId, double> TakenBy => _by;

        public double Unseen { get; private set; }

        public double Seconds => _seconds;

        public IReadOnlyDictionary<MonsterId, (double Near, double Striking)> ByKind => _byKind;

        public bool Counts => _killed.Count > 0 || _lost > 0;

        // Them as the character was when it was said, what changes with every blow left out; and each of them: its kind, rank and modifiers,
        // how far off it stood each way, its life in percent, what it was doing and its pace in the game's percent.
        public string Character { get; private set; } = "";

        public string Made { get; private set; } = "";

        // Whether one of those it was said of is among them.
        public bool Has(List<Monster> near) => _of.Count == 0 || near.Exists(m => _of.Contains(m.Id));

        public double Beat(DateTimeOffset now, MainPlayer character, Func<string>? doing)
        {
            var since = now - LastBeat;
            if (since > _gap)
                (_gap, _gapIn) = (since, doing?.Invoke());
            LastBeat = now;
            if (since < TimeSpan.FromMilliseconds(500) && _at.DistanceTo(character.Position) >= Hop)
                _hops++;
            _at = character.Position;
            var life = (double)(character.GetStat(StatId.Life) ?? 0);
            // (All of their life changed, as an Oak Sage died or came: the game keeps the share, so what goes with it is no blow; LifeShares.)
            var all = (double)(character.GetStat(StatId.MaxLife) ?? 0);
            var fell = (_all > 0 && all > 0 ? _life * all / _all : _life) - life;
            _all = all;
            (_life, _lowest) = (life, Math.Min(_lowest, life));
            if (fell <= 0)
                return 0;
            _lost += fell;
            _hardest = Math.Max(_hardest, fell);
            if (fell >= _most * Blow)
                _blows++;
            else
                _trickled += fell;
            return fell;
        }

        public void Seen(DateTimeOffset now, MainPlayer character, List<Monster> near, double fell, Lazy<IThreatAssessment>? threats, Action<MonsterId>? hitHard)
        {
            // (What was there at the last look held until this one.)
            var since = (now - _sampled).TotalSeconds;
            _seconds += since;
            _nearSeconds += since * _sample.Near;
            _armSeconds += since * _sample.Arm;
            _strikingSeconds += since * _sample.Striking;
            foreach (var (kind, (n, s)) in _kinds)
            {
                var sum = _byKind.GetValueOrDefault(kind);
                _byKind[kind] = (sum.Near + (since * n), sum.Striking + (since * s));
            }

            _kinds = near.GroupBy(m => m.Class).ToDictionary(g => g.Key, g => (g.Count(), g.Count(Strikes)));
            _sampled = now;
            _sample = (near.Count, near.Count(m => m.Position.DistanceTo(character.Position) <= Arm), near.Count(Strikes));
            foreach (var monster in near)
                _met[monster.Id] = (monster.Class, Strikes(monster) ? now : _met.TryGetValue(monster.Id, out var was) ? was.Struck : DateTimeOffset.MinValue);
            if (fell > 0)
            {
                var struck = _met.Values.Where(m => now - m.Struck <= StruckWithin).ToList();
                foreach (var one in struck)
                    _by[one.Class] = _by.GetValueOrDefault(one.Class) + fell / struck.Count;
                if (struck.Count == 0)
                    Unseen += fell;
                else if (fell >= _most * Hard && struck.TrueForAll(m => m.Class == struck[0].Class))
                    hitHard?.Invoke(struck[0].Class);
            }

            _near = near.DistinctBy(m => m.Id).ToDictionary(m => m.Id, m => (m.Position, m.SuperUniqueId, m.LifePercent));
            if (near.Count > 0)
                LastNear = now;
            if (near.Count > _largest && threats is not null)
            {
                _largest = near.Count;
                _of = [.. near.Select(m => m.Id)];
                Character = F($"{character.Class}; {string.Join(' ', character.Stats.Where(s => s.Id is not (StatId.Life or StatId.Mana or StatId.Stamina or StatId.Experience or StatId.Gold)).Select(s => F($"{s.Id}={s.Value}")))}; ")
                    + string.Join(' ', character.Skills.Select(s => F($"{s.Key}={s.Value.Level}")));
                Made = string.Join(' ', near.Select(m => F($"{m.Class}/{m.Type}/{string.Join('+', m.Mods)}/{m.Position.X - character.Position.X},{m.Position.Y - character.Position.Y}/{m.LifePercent ?? 100}/{m.Mode}/{m.GetStat(StatId.VelocityPercent) ?? 0}")));
                Said = (threats.Value.Assess(character, character.Position, near, ThreatStay.Fighting), character.GetStat(StatId.Life) ?? 0);
            }
        }

        // Those near them at the last look and no longer among the living, where the character would still see them: a pack passed by has
        // none, one fought to the end all. (The game's list of monsters has the living alone.)
        // (Nor a super unique gone with more than half of their life: no blow takes that between two looks. The Ancients turned to stone for other modifiers nineteen times in a
        // minute and a half were nineteen fights won for a hundredth of the character's life, and what is met is judged by such fights; run4543 20:44-20:51, 30 December 2026.)
        public void Fallen(MainPlayer character, IReadOnlyList<Monster> living, Action<int>? superUniqueFell)
        {
            foreach (var (id, (at, superUnique, life)) in _near)
            {
                if (superUnique is not null && life > 50)
                    continue;
                if (at.DistanceTo(character.Position) <= Loaded && living.All(m => m.Id != id) && _killed.Add(id) && superUnique is { } row)
                    superUniqueFell?.Invoke(row);
            }
        }

        // Their blows, shots and spells: A1, A2, the cast, S1 to S4 and a sequence of them.
        private static bool Strikes(Monster monster) => monster.Mode is 4 or 5 or 7 or 8 or 9 or 10 or 11 or 14;

        public string Told(string how)
        {
            var (report, life) = Said!.Value;
            var parts = report.Parts;
            var seconds = Math.Max(0.1, _seconds);
            string Of(IEnumerable<KeyValuePair<string, double>> all) => string.Join(", ", all.Where(p => p.Value >= 0.5).OrderByDescending(p => p.Value).Select(p => F($"{p.Key} {p.Value:0}")));
            return F($"Pack measured in {Area}, {how}: met {_met.Count}, killed {_killed.Count}, most near {_largest}, still near {_near.Count}.")
                + F($" Said: {report.LifeShare * life:0} life ({report.LifeShare * 100:0}%) in {report.Seconds:0.0} s")
                + (parts is null ? "" : F($", at once {parts.AtOnce}, hits a second {parts.HitsPerSecond:0.0}, to kill {parts.KillSeconds:0.0} s, held {parts.Held * 100:0}%, striking {parts.Striking * 100:0}%, blasts {parts.Blasts:0}, healed {parts.Healed:0}, a second: {Of(parts.PerSecond)}"))
                + F($". Was: {_lost:0} life ({_lost / _most * 100:0}% of {_most:0}) in {seconds:0.0} s, blows {_blows}, hardest {_hardest:0}, trickled {_trickled:0}, from {_first:0} to lowest {_lowest:0}, hops {_hops}, near {_nearSeconds / seconds:0.0}, at arm's length {_armSeconds / seconds:0.0}, striking {_strikingSeconds / seconds:0.0}, longest gap {_gap.TotalMilliseconds:0} ms{(_gapIn is null ? "" : F($" (in {_gapIn})"))}, by who struck: {Of([.. _by.Select(b => KeyValuePair.Create(b.Key.ToString(), b.Value)), KeyValuePair.Create("nobody seen striking", Unseen)])}; by kind, seconds near and striking: {string.Join(", ", _byKind.Where(k => k.Value.Near >= 0.05).OrderByDescending(k => k.Value.Near).Select(k => F($"{k.Key} {k.Value.Near:0.0}/{k.Value.Striking:0.0}")))}.");
        }

        private static string F(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
    }
}
