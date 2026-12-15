using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Combat;

/// <summary>The numbers of an act boss's fight (<see cref="ThreatAssessment.AssessBoss"/>).</summary>
internal sealed record BossFightOptions
{
    /// <summary>
    /// The share of a stream's hits that meet her: she steps or hops out of it once it begins (the red lightning
    /// hose, <c>DiabloBeamDodge</c>; every guide has the player step out of it: gamerguides "Run", segmentnext "keep circling").
    /// An estimate, some 10 of its 40 frames, until a fight's log holds it.
    /// </summary>
    public double StreamCaught { get; init; } = 0.25;

    /// <summary>The longest fight looked ahead to, in seconds: what takes longer she cannot win (her belt is empty by then).</summary>
    public double LongestFight { get; init; } = 180;
}

/// <summary>An act boss's own fight, skill by skill.</summary>
public sealed partial class ThreatAssessment
{
    private readonly BossFightOptions _boss = new();

    /// <summary>
    /// What a fight with the act boss <paramref name="boss"/> is to her, to his death: each thing he does weighed by how often he
    /// chooses it (<see cref="BossHabits"/>, or each alike) and the frames it and his pause take (monstats.txt's <c>aidel</c>),
    /// what each takes of her at her resistances, the time his walls hold her (Bone Prison: as long as she needs to break
    /// one), and how long she needs to kill him by her own skills against his resistances, the skill that takes a share of his
    /// life first while it beats her attack. <see cref="ThreatReport.Seconds"/> is the fight's length; a boss she cannot kill
    /// within <see cref="BossFightOptions.LongestFight"/> is deadly.
    /// </summary>
    /// <param name="her">Her, as she would be there.</param>
    /// <param name="boss">The boss.</param>
    public ThreatReport AssessBoss(MainPlayer her, MonsterId boss)
    {
        ArgumentNullException.ThrowIfNull(her);
        var difficulty = _acts.KnownAct?.Difficulty ?? Difficulty.Normal;
        if (_strength.Of(boss, difficulty, 0, MonsterType.Normal) is not { } might)
            return ThreatReport.None;
        var target = new Target(her, difficulty, might.LowersResistances, might.LowersPhysical);
        var him = new Monster { Id = new UnitId(1), Class = boss, Type = MonsterType.Normal, Position = new Point(her.Position.X + OpensAt(her), her.Position.Y) };
        var afar = FromAfar(her);

        // Her side: the skill that takes a share of his life while a cast of it beats her attack, then her best attack.
        var (_, best) = BestOn(her, him);
        var cast = _options.AttackSeconds / (afar ? _options.ShotsLanding : 1);
        double life = might.Life, killing = 0, sharing = 0;
        if (_profiles.For(her).LifeShare is { } share && her.Skills.TryGetValue(share, out var points) && points.Level > 0 && ShareOfLife.Of(_data, share) is { } kind)
        {
            var part = kind.Percent / 100.0 * (100 - Math.Clamp(_monsters.Resistance(her, him, LifeShare.ResistanceTo(kind.Element)), -100, 100)) / 100.0;
            var floor = might.Life * ShareOfLife.Floor(_data, difficulty) / 100.0;
            while (life > floor && Math.Min(life * part, life - floor) > best && sharing < _boss.LongestFight)
                (life, sharing) = (life - Math.Min(life * part, life - floor), sharing + _options.AttackSeconds);
        }

        killing = best > 0 ? Math.Ceiling(life / best) * cast : double.PositiveInfinity;
        var kills = sharing + killing <= _boss.LongestFight;

        // His side: what he does a second, by how often he chooses each move and how long each takes.
        var moves = MovesOf(her, might, target, difficulty, afar);
        var weights = moves.Sum(m => m.Weight);
        var cycle = weights <= 0 ? 1 : moves.Sum(m => m.Weight * (might.PauseFrames + m.Frames)) / weights / 25.0;
        double Each(Func<BossTurn, double> of) => weights <= 0 ? 0 : moves.Sum(m => m.Weight * of(m)) / weights / cycle;
        var perSecond = Each(m => m.Takes);
        var heldShare = Math.Min(0.8, Each(m => m.Holds));
        var seconds = Math.Min(_boss.LongestFight, sharing + killing) / (1 - heldShare);
        var lost = perSecond * seconds;
        var eased = Math.Max(lost * 0.3, lost - _healing(her) * seconds);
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
        var reason = $"{(kills ? $"{seconds:F0} s to kill him" : $"she cannot kill him in {_boss.LongestFight:F0} s")}"
            + (sharing > 0 ? $" ({sharing:F0} s of {SkillWords.Of(_profiles.For(her).LifeShare!.Value)} first)" : "")
            + $", {Math.Min(999, taken * 100):F0}% of her life"
            + (parts.Count > 0 ? ": " + string.Join(", ", parts.Select(p => $"{p.Named} {p.Share * 100:F0}%")) : "")
            + (heldShare > 0.02 ? $", held {heldShare * seconds:F0} s in his walls" : "")
            + (target.Cursed ? ", cursed" : "");
        return new ThreatReport(grade, kills ? taken : Math.Max(taken, _options.Deadly), perSecond, seconds, reason)
        {
            MetAtOnce = perSecond * seconds / life0,
            Parts = new ThreatParts(1, 0, sharing + killing, heldShare, 1, 0, lost - eased,
                moves.SelectMany(m => m.Made.Select(p => (p.Of, PerSecond: weights <= 0 ? 0 : m.Weight * p.Points / weights / cycle)))
                    .GroupBy(p => p.Of).ToDictionary(g => g.Key, g => g.Sum(p => p.PerSecond))),
        };
    }

    // One thing he does, as it meets her: its weight, frames, what one use of it takes of her and by what, how long it holds her.
    private sealed record BossTurn(string Named, double Weight, int Frames, double Takes, double Hardest, double Holds, IReadOnlyList<(string Of, double Points)> Made);

    private List<BossTurn> MovesOf(MainPlayer her, MonsterMight might, Target target, Difficulty difficulty, bool afar)
    {
        var byName = might.Moves.ToDictionary(m => m.Of, StringComparer.OrdinalIgnoreCase);
        var habit = BossHabits.Of(might.Ai) is { } known ? afar ? known.Afar : known.Near
            : [.. might.Moves.Where(m => m.Blow is not null || m.Summons is not null).Select(m => new BossMove(m.Of, 1, 0, m.Of))];
        int Shown(StatId stat, StatId raised) => GearValue.ShownResist(her.GetStat(stat) ?? 0, her.GetStat(raised) ?? 0, difficulty);
        var (fire, lightning) = (Shown(StatId.FireResist, StatId.MaxFireResist), Shown(StatId.LightningResist, StatId.MaxLightningResist));
        var turns = new List<BossTurn>();
        foreach (var choice in habit)
        {
            if (!byName.TryGetValue(choice.Of, out var move))
            {
                // (A walk, or what he does not have: time passes, nothing meets her.)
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
                // (A stream is stepped out of from afar and from his side alike: the Diablo Wiki has his hose no longer touch who
                // fights him at melee range.)
                var met = move.Hits * (move.Hits > 1 ? _boss.StreamCaught : 1);
                var hits = met * chance * _options.TakesHerself;
                takes = hits * target.Takes(blow);
                hardest = met * target.Takes(blow);
                made.AddRange(target.Parts(blow).Select(p => (p.Of, p.Points * hits)));
            }

            // A wall raised round her holds her until she has broken through it: its life by her best attack on it.
            var holds = move.Summons is { } wall && _strength.Of(wall, difficulty, 0, MonsterType.Normal) is { Life: > 0 } bones
                ? _options.AttackSeconds * Math.Ceiling(bones.Life / Math.Max(1, BestOn(her, new Monster { Id = new UnitId(2), Class = wall, Position = her.Position }).Damage)) + _options.PerKillSeconds
                : 0;
            turns.Add(new BossTurn(choice.Named, Math.Max(0, choice.Weight + lean * choice.Leans), move.Frames, takes, hardest, holds, made));
        }

        return turns;
    }
}
