using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Items;

/// <summary>Who is struck, without gear: what the worth of defence depends on.</summary>
/// <param name="Level">The level.</param>
/// <param name="Life">The life.</param>
/// <param name="Defense">The defence of Dexterity and level.</param>
/// <param name="FromAfar">True for one who fights from afar, whom swings reach less often than shots.</param>
internal readonly record struct Struck(int Level, double Life, double Defense, bool FromAfar);

/// <summary>
/// What defence is worth, as life saved: the blows of the act's monsters that miss by it (<see cref="HitChance"/>: their attack
/// ratings and levels against the wearer's defence and level). Blows that would have taken the whole of a life take a tenth less of
/// it: that tenth of the life is what the defence is worth. A spell takes what it takes whatever the defence.
/// </summary>
/// <remarks>
/// The formula is Maxroll's "Hit Chance Mechanics" (https://maxroll.gg/d2/resources/hit-chance-mechanics); that some attacks ignore
/// defence, and that a mercenary has their own by their level, PureDiablo's mercenary guide
/// (https://www.purediablo.com/?p=1133), checked against hireling.txt. No guide asks for defence for its own sake: they ask a
/// mercenary for leech, resistances and damage reduction, and get it with the heavy armour they put those on.
/// The same whatever is worn, as <see cref="ResistNeeds"/> is, so that no two outfits each look better while the other is worn:
/// the life and defence without gear, and no resistance.
/// </remarks>
internal sealed class DefenseNeeds
{
    // The defence weighed: past 5000 next to nothing lands that still can miss.
    private const int Step = 50, Steps = 100;

    private const int MostKept = 64;

    private readonly GameDatabase _data;
    private readonly MonsterStrength _strength;
    private readonly Hirelings _hirelings;
    private readonly ICharacterProfileProvider _profiles;
    private readonly double _caughtByMelee = new ThreatOptions().CaughtByMelee;
    // (Asked by their play and by the overlay's thread.)
    private readonly Lock _lock = new();
    private readonly Dictionary<(Struck, ActId?, Difficulty), DefenseWorth> _known = [];
    private readonly Dictionary<(ActId?, Difficulty), IReadOnlyList<Blow>> _blows = [];
    private readonly Dictionary<Difficulty, double> _life = [];

    public DefenseNeeds(GameDatabase data, ICharacterProfileProvider profiles) =>
        (_data, _strength, _hirelings, _profiles) = (data, new MonsterStrength(data), new Hirelings(data), profiles);

    /// <summary>The act of an area; null for none known.</summary>
    public ActId? ActOf(AreaId area) => area == AreaId.None ? null : _data.Levels.Find(area)?.Act;

    /// <summary>To them, in the act the character is in.</summary>
    public DefenseWorth For(MainPlayer character, Difficulty difficulty) => For(
        new Struck(Math.Max(1, character.Level), character.BaseStats.GetValue(StatId.MaxLife) is { } life and > 0 ? life : SkillWorth.UsualLife,
            (character.BaseStats.GetValue(StatId.Dexterity) ?? 0) / 4.0, _profiles.For(character).Style.FightsFromAfar), ActOf(character.Area), difficulty);

    /// <summary>To a character of the class who is as high as the difficulty's monsters.</summary>
    public DefenseWorth For(CharacterClass characterClass, Difficulty difficulty) =>
        For(new Struck(UsualLevel(difficulty), SkillWorth.UsualLife, 0, _profiles.For(characterClass).Style.FightsFromAfar), null, difficulty);

    /// <summary>To a mercenary of the kind at the level (0: not known), in the act.</summary>
    public DefenseWorth For(MonsterId mercenary, int level, ActId? act, Difficulty difficulty)
    {
        var at = level > 0 ? level : UsualLevel(difficulty);
        return _hirelings.Find(mercenary, at, difficulty) is { } them ? For(new Struck(at, them.Life, them.Defense, them.Shoots), act, difficulty) : DefenseWorth.None;
    }

    /// <summary>To <paramref name="who"/> among the monsters of the act (null: of the whole game).</summary>
    public DefenseWorth For(Struck who, ActId? act, Difficulty difficulty)
    {
        lock (_lock)
        {
            if (_known.TryGetValue((who, act, difficulty), out var known))
                return known;
            if (_known.Count >= MostKept)
                _known.Clear();
            return _known[(who, act, difficulty)] = Work(who, BlowsOf(act, difficulty));
        }
    }

    private DefenseWorth Work(Struck who, IReadOnlyList<Blow> blows)
    {
        double Taken(double defense) => blows.Sum(b => b.PerSecond * (b.Swung && who.FromAfar ? _caughtByMelee : 1)
            * (b.Rating <= 0 ? 1 : HitChance.Of(b.Rating, b.Level, who.Defense + defense, who.Level)));
        var without = Taken(0);
        return without <= 0 ? DefenseWorth.None
            : new DefenseWorth(Step, Enumerable.Range(0, Steps + 1).Select(n => who.Life * (1 - Taken(n * Step) / without)));
    }

    /// <summary>What one Crushing Blow takes on the average from a monster of the difficulty: a quarter of the half it has left, an eighth <paramref name="fromAfar"/>.</summary>
    // (maxroll.gg/d2/resources/attack-modifiers: a quarter of the life left in melee, an eighth by an arrow; half of either on a boss, whose life is many times theirs.)
    public double CrushedLife(Difficulty difficulty, bool fromAfar)
    {
        lock (_lock)
        {
            if (!_life.TryGetValue(difficulty, out var life))
            {
                // (Each area alike, each of its kinds alike.)
                _life[difficulty] = life = _data.Levels.Where(l => l.MonsterLevelIn(difficulty) > 0)
                    .Select(l => _strength.MonstersOf(l.Id, difficulty).Select(m => _strength.Of(m, difficulty, l.MonsterLevelIn(difficulty), MonsterType.Normal)?.Life ?? 0)
                        .Where(each => each > 0).DefaultIfEmpty(0).Average())
                    .Where(each => each > 0).DefaultIfEmpty(0).Average();
            }

            return life / 2 / (fromAfar ? 8 : 4);
        }
    }

    /// <summary>What one Crushing Blow of the mercenary's takes (<see cref="CrushedLife(Difficulty, bool)"/>).</summary>
    public double CrushedLife(MonsterId mercenary, int level, Difficulty difficulty) =>
        CrushedLife(difficulty, _hirelings.Find(mercenary, level > 0 ? level : UsualLevel(difficulty), difficulty)?.Shoots == true);

    private int UsualLevel(Difficulty difficulty) =>
        (int)Math.Round(_data.Levels.Select(l => l.MonsterLevelIn(difficulty)).Where(l => l > 0).DefaultIfEmpty(1).Average());

    // Every kind of blow in the act's areas: each area alike, each of its kinds alike, with those that follow it.
    private IReadOnlyList<Blow> BlowsOf(ActId? act, Difficulty difficulty)
    {
        if (_blows.TryGetValue((act, difficulty), out var known))
            return known;
        var blows = new List<Blow>();
        foreach (var area in _data.Levels.Where(l => (act is null || l.Act == act) && l.MonsterLevelIn(difficulty) > 0 && !KeyedAreas.Holds(l.Id)))
        {
            var kinds = _strength.MonstersOf(area.Id, difficulty);
            foreach (var pack in kinds.Select(_strength.PackOf))
            {
                var all = Math.Max(1, pack.Count + pack.Followers);
                Add(pack.Kind, (double)Math.Max(1, pack.Count) / all);
                if (pack.Followers > 0)
                    Add(pack.Follower, (double)pack.Followers / all);
            }

            void Add(MonsterId kind, double share)
            {
                if (_strength.Of(kind, difficulty, area.MonsterLevelIn(difficulty), MonsterType.Normal) is not { } might)
                    return;
                foreach (var blow in might.Blows)
                    blows.Add(new Blow(might.BlowsPerSecond / might.Blows.Length * share / kinds.Length * (blow.Physical + blow.Elemental.Sum(e => e.Damage)),
                        blow.AttackRating, might.Level, might.Reach <= MonsterStrength.SwingReach));
            }
        }

        // (Alike but for how often they fall: one.)
        return _blows[(act, difficulty)] = [.. blows.GroupBy(b => (Rating: b.Rating <= 0 ? 0 : b.Rating, b.Level, b.Swung)).Select(g => new Blow(g.Sum(b => b.PerSecond), g.Key.Rating, g.Key.Level, g.Key.Swung))];
    }

    private readonly record struct Blow(double PerSecond, double Rating, int Level, bool Swung);
}
