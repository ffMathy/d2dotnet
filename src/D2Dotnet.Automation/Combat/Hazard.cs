using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Memory;

namespace D2Dotnet.Automation.Combat;

/// <summary>What a dangerous patch is called, as a player would.</summary>
/// <param name="The">In a sentence: "the fire".</param>
/// <param name="Sentence">At its start: "Fire".</param>
internal sealed record HazardWords(string The, string Sentence)
{
    public static HazardWords Of(Element? element, MissileHazardKind kind) => (element, kind) switch
    {
        (Element.Fire, MissileHazardKind.Falling) => new("the meteor's way", "A meteor coming down"),
        (Element.Cold, MissileHazardKind.Falling) => new("the blizzard", "A blizzard"),
        (Element.Fire, _) => new("the fire", "Fire"),
        (Element.Cold, _) => new("the frost", "Frost"),
        (Element.Lightning, _) => new("the lightning", "Lightning"),
        (Element.Poison, _) => new("the poison cloud", "Poison"),
        (Element.Magic, _) => new("the magic", "Magic"),
        _ => new("harm's way", "Something that hurts"),
    };
}

/// <summary>A dangerous patch of ground near her.</summary>
internal sealed record Hazard(string Name, Point At, int Reach, HazardWords Words)
{
    // What InFire counts as in it.
    private const int Flame = 3;

    public bool Covers(Point p) => Cover().Any(c => c.DistanceTo(p) <= Flame);

    /// <summary>Points that cover it, each with <see cref="Flame"/> round it: the patch itself, and for a wide one a ring or two.</summary>
    public IEnumerable<Point> Cover()
    {
        yield return At;
        for (var ring = Reach - Flame; ring > 0; ring -= Flame)
        {
            var points = ring <= Flame ? 8 : 12;
            for (var i = 0; i < points; i++)
            {
                var angle = 2 * Math.PI * i / points;
                yield return new Point(At.X + (int)Math.Round(ring * Math.Cos(angle)), At.Y + (int)Math.Round(ring * Math.Sin(angle)));
            }
        }
    }
}

/// <summary>
/// Which missiles are dangerous ground to her, from the game's tables: those that hurt whoever stands in them, whatever their
/// element, not her own or a friend's, and not one whose damage is nothing to her.
/// </summary>
internal sealed class HazardReader
{
    // A patch that takes less than this much of her life a second is not worth a step.
    private const double WorthAStep = 0.003;

    private readonly GameReader _reader;
    private readonly ICharacterProfileProvider _profiles;
    private readonly Func<MonsterQueries?> _monsters;

    public HazardReader(GameReader reader, ICharacterProfileProvider profiles, Func<MonsterQueries?> monsters) =>
        (_reader, _profiles, _monsters) = (reader, profiles, monsters);

    private MissileHazards Table => _reader.Database.MissileHazards;

    /// <summary>The patch <paramref name="missile"/> makes dangerous to her, or null.</summary>
    public Hazard? Read(Missile missile, MainPlayer player)
    {
        ArgumentNullException.ThrowIfNull(missile);
        ArgumentNullException.ThrowIfNull(player);
        if (missile.Name is not { } name || !Table.Knows(name))
            // (No tables: fire that stays where it is, as missiles read it.)
            return missile.IsGroundFire && Hurts(missile, player)
                ? new Hazard(missile.Name ?? $"missile {missile.Class}", missile.Position, 3, HazardWords.Of(Element.Fire, MissileHazardKind.Lingering)) : null;
        return Table.Find(name) is { } hazard && Matters(hazard, player) && Hurts(missile, player)
            ? new Hazard(name, missile.Position, hazard.Reach, HazardWords.Of(hazard.Element, hazard.Kind)) : null;
    }

    /// <summary>
    /// True for lightning on its way to her: a bolt, a beam, a nova. Not the spark that stands where one struck (speed 0 in
    /// missiles.txt: a sentry's, a Charged Bolt's on a wall), which goes nowhere.
    /// </summary>
    public bool Strikes(Missile missile, MainPlayer player)
    {
        ArgumentNullException.ThrowIfNull(missile);
        return missile.IsLightning && !(missile.Velocity == 0 && missile.Name is { } name && Table.Knows(name)) && Hurts(missile, player);
    }

    /// <summary>
    /// False for her own and her friends' missiles. Monsters' fires are missiles of their own in the tables (a vampire's Meteor
    /// burns as <c>vampiremeteorfire</c>, hers as <c>meteorfire</c>), so one that a class's skill makes is hers; but for the few
    /// that both cast (Mephisto's Blizzard): a monster's, when she has no point in the skill and one that casts it is near.
    /// </summary>
    public bool Hurts(Missile missile, MainPlayer player)
    {
        if (missile.Name is not { } name)
            return true;
        if (_profiles.For(player).OwnGroundFire.Contains(name, StringComparer.OrdinalIgnoreCase))
            return false;
        var skills = Table.ClassSkillsOf(name);
        if (skills.Count == 0)
            return true;
        if (skills.Any(s => player.Skills.TryGetValue(s, out var points) && points.Level > 0))
            return false;
        var casters = Table.MonstersOf(name);
        return casters.Count > 0 && _monsters()?.Enemies(player.Position, 45).Any(m => casters.Contains(m.Class)) == true;
    }

    // (A monster's skill levels are not in the tables past its base: about 5 in Normal and 25 in Hell, which her level follows.)
    private static bool Matters(MissileHazard hazard, MainPlayer player)
    {
        if (player.GetStat(StatId.MaxLife) is not (> 0 and var life))
            return true;
        // (The stat before the difficulty's penalty, and taken at the usual cap: the patch is never made out to be nothing.)
        var resist = hazard.Resistance is { } stat ? Math.Min(player.GetStat(stat) ?? 0, GearValue.ResistCap) : 0;
        var level = 5 + (player.GetStat(StatId.Level) ?? 1) / 4;
        return hazard.Damage.PerSecond(level) * (100 - resist) / 100 >= life * WorthAStep;
    }
}
