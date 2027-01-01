using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Combat;

/// <summary>The numbers of an act boss's fight (<see cref="ThreatAssessment.AssessBoss"/>).</summary>
internal sealed record BossFightOptions
{
    /// <summary>
    /// The share of a stream's hits that meet them: the character steps or hops out of it once it begins (the red lightning
    /// hose, <c>DiabloBeamDodge</c>; every guide has the player step out of it: gamerguides "Run", segmentnext "keep circling").
    /// An estimate, some 10 of its 40 frames, until a fight's log holds it.
    /// </summary>
    public double StreamCaught { get; init; } = 0.25;

    /// <summary>The longest fight looked ahead to, in seconds: what takes longer the character cannot win (their belt is empty by then).</summary>
    public double LongestFight { get; init; } = 180;
}

/// <summary>An act boss's own fight, skill by skill.</summary>
public sealed partial class ThreatAssessment
{
    private readonly BossFightOptions _boss = new();

    /// <summary>
    /// What a fight with the act boss <paramref name="boss"/> is to them, to their death: each thing they do weighed by how often they
    /// chooses it (<see cref="BossHabits"/>, or each alike) and the frames it and their pause take (monstats.txt's <c>aidel</c>),
    /// what each takes of them at their resistances, the time their walls hold them (Bone Prison: as long as the character needs to break
    /// one), and how long the character needs to kill them by their own skills against their resistances, the skill that takes a share of theirs
    /// life first while it beats their attack. <see cref="ThreatReport.Seconds"/> is the fight's length; a boss the character cannot kill
    /// within <see cref="BossFightOptions.LongestFight"/> is deadly.
    /// </summary>
    /// <param name="character">Them, as the character would be there.</param>
    /// <param name="boss">The boss.</param>
    public ThreatReport AssessBoss(MainPlayer character, MonsterId boss)
    {
        ArgumentNullException.ThrowIfNull(character);
        var difficulty = _acts.KnownAct?.Difficulty ?? Difficulty.Normal;
        if (_strength.Of(boss, difficulty, 0, MonsterType.Normal) is not { } might)
            return ThreatReport.None;
        var target = new Target(character, Blocking.ChanceOf(_data, character) / 100, difficulty, might.LowersResistances, might.LowersPhysical);
        var them = new Monster { Id = new UnitId(1), Class = boss, Type = MonsterType.Normal, Position = new Point(character.Position.X + OpensAt(character), character.Position.Y) };
        var afar = FromAfar(character);

        // Their side: the skill that takes a share of their life while a cast of it beats their attack, then their best attack.
        var (sharing, killing) = Slaying(character, them, might.Life, difficulty, afar);
        var kills = sharing + killing <= _boss.LongestFight;

        // Their side: what they do a second, by how often they choose each move and how long each takes.
        var moves = MovesOf(character, might, target, difficulty, afar);
        var weights = moves.Sum(m => m.Weight);
        var cycle = weights <= 0 ? 1 : moves.Sum(m => m.Weight * (might.PauseFrames + m.Frames)) / weights / 25.0;
        double Each(Func<BossTurn, double> of) => weights <= 0 ? 0 : moves.Sum(m => m.Weight * of(m)) / weights / cycle;
        var perSecond = Each(m => m.Takes);
        var heldShare = Math.Min(0.8, Each(m => m.Holds));
        var seconds = Math.Min(_boss.LongestFight, sharing + killing) / (1 - heldShare);
        var lost = perSecond * seconds;
        var eased = Math.Max(lost * 0.3, lost - _healing(character) * seconds);
        var life0 = Math.Max(1, target.Life);
        var taken = eased / life0;
        var hardest = moves.Select(m => m.Hardest).DefaultIfEmpty(0).Max();
        var grade = !kills || taken >= _options.Deadly || hardest >= life0 ? ThreatGrade.Deadly
            : taken >= _options.Danger ? ThreatGrade.Danger
            : taken >= _options.Nuisance ? ThreatGrade.Nuisance
            : ThreatGrade.Harmless;
        var parts = moves.Where(m => m.Takes > 0 && m.Named.Length > 0).GroupBy(m => m.Named)
            .Select(g => (Named: g.Key, Share: g.Sum(m => m.Weight * m.Takes) / weights / cycle * seconds / life0 * (eased / Math.Max(1, lost))))
            .OrderByDescending(p => p.Share).ToList();
        var reason = $"{(kills ? $"{seconds:F0} s to kill them" : $"the character cannot kill them in {_boss.LongestFight:F0} s")}"
            + (sharing > 0 ? $" ({sharing:F0} s of {SkillWords.Of(_profiles.For(character).LifeShare!.Value)} first)" : "")
            + $", {Math.Min(999, taken * 100):F0}% of their life"
            + (parts.Count > 0 ? ": " + string.Join(", ", parts.Select(p => $"{p.Named} {p.Share * 100:F0}%")) : "")
            + (heldShare > 0.02 ? $", held {heldShare * seconds:F0} s in their walls" : "")
            + (target.Cursed ? ", cursed" : "");
        return new ThreatReport(grade, kills ? taken : Math.Max(taken, _options.Deadly), perSecond, seconds, reason)
        {
            MetAtOnce = perSecond * seconds / life0,
            Parts = new ThreatParts(1, 0, sharing + killing, heldShare, 1, 0, lost - eased,
                moves.SelectMany(m => m.Made.Select(p => (p.Of, PerSecond: weights <= 0 ? 0 : m.Weight * p.Points / weights / cycle)))
                    .GroupBy(p => p.Of).ToDictionary(g => g.Key, g => g.Sum(p => p.PerSecond))),
        };
    }

    /// <summary>
    /// How long the character needs to kill <paramref name="monster"/> from the life it has now, in seconds, at the resistances it has here, its modifiers' included: the
    /// skill that takes a share of its life first, while a cast of it beats their attack, then their best attack. Infinite for one nothing of theirs hurts.
    /// </summary>
    /// <param name="character">Them.</param>
    /// <param name="monster">The monster.</param>
    public double SecondsToKill(MainPlayer character, Monster monster)
    {
        ArgumentNullException.ThrowIfNull(character);
        ArgumentNullException.ThrowIfNull(monster);
        var difficulty = _acts.KnownAct?.Difficulty ?? Difficulty.Normal;
        // (Its area's level, as IsBeyond has it: only an act's boss keeps its own.)
        var level = _data.Monsters.Find(monster.Class)?.IsBoss == true ? 0 : _data.Levels.Find(character.Area)?.MonsterLevelIn(difficulty) ?? 0;
        if (_strength.Of(monster.Class, difficulty, level, monster.Type) is not { } might)
            return 0;
        var (sharing, killing) = Slaying(character, monster, might.Life, difficulty, FromAfar(character));
        return sharing + killing;
    }

    // Seconds of the skill that takes a share of the life, then of their best attack.
    private (double Sharing, double Killing) Slaying(MainPlayer character, Monster them, double full, Difficulty difficulty, bool afar)
    {
        var (_, best) = BestOn(character, them);
        var cast = _options.AttackSeconds / (afar ? _options.ShotsLanding : 1);
        var life = full * Math.Clamp(them.LifePercent ?? 100, 1, 100) / 100.0;
        var sharing = 0.0;
        if (_profiles.For(character).LifeShare is { } share && character.Skills.TryGetValue(share, out var points) && points.Learned > 0 && ShareOfLife.Of(_data, share) is { } kind)
        {
            var part = kind.Percent / 100.0 * (100 - Math.Clamp(_monsters.Resistance(character, them, LifeShare.ResistanceTo(kind.Element)), -100, 100)) / 100.0;
            var floor = full * ShareOfLife.Floor(_data, difficulty) / 100.0;
            while (life > floor && Math.Min(life * part, life - floor) > best && sharing < _boss.LongestFight)
                (life, sharing) = (life - Math.Min(life * part, life - floor), sharing + _options.AttackSeconds);
        }

        return (sharing, best > 0 ? Math.Ceiling(life / best) * cast : double.PositiveInfinity);
    }

    // One thing they do, as it meets them: its weight, frames, what one use of it takes of them and by what, how long it holds them.
    private sealed record BossTurn(string Named, double Weight, int Frames, double Takes, double Hardest, double Holds, IReadOnlyList<(string Of, double Points)> Made);

    private List<BossTurn> MovesOf(MainPlayer character, MonsterMight might, Target target, Difficulty difficulty, bool afar)
    {
        var byName = might.Moves.ToDictionary(m => m.Of, StringComparer.OrdinalIgnoreCase);
        var habit = BossHabits.Of(might.Ai) is { } known ? afar ? known.Afar : known.Near
            : [.. might.Moves.Where(m => m.Blow is not null || m.Summons is not null).Select(m => new BossMove(m.Of, 1, 0, m.Of))];
        int Shown(StatId stat, StatId raised) => GearValue.ShownResist(character.GetStat(stat) ?? 0, character.GetStat(raised) ?? 0, difficulty);
        var (fire, lightning) = (Shown(StatId.FireResist, StatId.MaxFireResist), Shown(StatId.LightningResist, StatId.MaxLightningResist));
        var turns = new List<BossTurn>();
        foreach (var choice in habit)
        {
            if (!byName.TryGetValue(choice.Of, out var move))
            {
                // (A walk, or what they do not have: time passes, nothing meets them.)
                turns.Add(new BossTurn("", choice.Weight, 16, 0, 0, 0, []));
                continue;
            }

            var element = move.Blow?.Elemental.Select(e => e.Element).FirstOrDefault(e => e is Element.Fire or Element.Lightning);
            var lean = element switch
            {
                Element.Fire => Math.Sign(lightning - fire),
                Element.Lightning => Math.Sign(fire - lightning),
                _ => 0,
            };
            double takes = 0, hardest = 0;
            var made = new List<(string, double)>();
            if (move.Blow is { } blow)
            {
                var chance = blow.IsSpell ? 0.8 : target.HitChance(blow.AttackRating, might.Level);
                // (A stream is stepped out of from afar and from their side alike: the Diablo Wiki has their hose no longer touch who
                // fights them at melee range.)
                var met = move.Hits * (move.Hits > 1 ? _boss.StreamCaught : 1);
                var hits = met * chance * _options.TakesCharacter;
                takes = hits * target.Takes(blow);
                hardest = met * target.Takes(blow);
                made.AddRange(target.Parts(blow).Select(p => (p.Of, p.Points * hits)));
            }

            // A wall raised round them holds them until the character has broken through it: its life by their best attack on it.
            var holds = move.Summons is { } wall && _strength.Of(wall, difficulty, 0, MonsterType.Normal) is { Life: > 0 } bones
                ? _options.AttackSeconds * Math.Ceiling(bones.Life / Math.Max(1, BestOn(character, new Monster { Id = new UnitId(2), Class = wall, Position = character.Position }).Damage)) + _options.PerKillSeconds
                : 0;
            turns.Add(new BossTurn(choice.Named, Math.Max(0, choice.Weight + lean * choice.Leans), move.Frames, takes, hardest, holds, made));
        }

        return turns;
    }
}
