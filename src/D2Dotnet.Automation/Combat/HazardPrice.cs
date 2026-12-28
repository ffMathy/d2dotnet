using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Combat;

/// <summary>
/// What dangerous ground takes of them, whoever the character is: its damage by the tables less their resistance as the character screen
/// shows it, as a share of the life the character has now; and how many steps the character would rather walk than take it.
/// </summary>
/// <remarks>
/// Sources: the damage of a missile is what the tables give it shifted by its HitShift, 8 as it is (d2mods' missiles.txt guide),
/// at 25 frames a second (Maxroll); poison goes on for its length once out of the cloud and does not stack (Maxroll's "Poison Damage"); a Fire Enchanted
/// one's corpse blows up within 2 2/3 yards (the Arreat Summit's monster bonuses).
/// </remarks>
internal sealed class HazardPrice(Func<Difficulty> difficulty)
{
    /// <summary>The game's difficulty.</summary>
    public Difficulty Difficulty => difficulty();

    /// <summary>
    /// The steps all of their life is worth: 1.7 for each percent. Life lost is potions drunk: a belt heals them some three times
    /// over and filling it again is a minute in town, 540 steps at a run. By the life the character has now, not their full one: at half
    /// life the same fire is worth twice the way round.
    /// </summary>
    public const double StepsPerLife = 170;

    // The run of every class, in subtiles a second (charstats.txt's RunVelocity 9).
    private const double RunSpeed = 9;

    // Past this a step more or less in it decides nothing: the shortest crossing, or none.
    private const double MostPerStep = 60;

    /// <summary>The share of all their life (not of what the character has now) that standing in it takes a second.</summary>
    public double OfFullLife(MissileHazard hazard, MainPlayer character) =>
        character.GetStat(StatId.MaxLife) is > 0 and var life ? hazard.Damage.PerSecond(LevelOf(character)) * Through(hazard.Resistance, character) / life : 1;

    /// <summary>Whether the character's resistance takes at least half off lightning.</summary>
    public bool ResistsLightning(MainPlayer character) => Through(StatId.LightningResist, character) <= 0.5;

    /// <summary>Whether the character's resistance takes a quarter at least off lightning: enough for the sparks a lightning enchanted one throws when hit, not for a beam.</summary>
    public bool StandsSparks(MainPlayer character) => Through(StatId.LightningResist, character) <= 0.75;

    /// <summary>Whether the character's resistance takes at least half off fire.</summary>
    public bool ResistsFire(MainPlayer character) => Through(StatId.FireResist, character) <= 0.5;

    /// <summary>What each step in it is worth, in steps.</summary>
    public float PerStep(MissileHazard hazard, MainPlayer character)
    {
        var (level, through) = (LevelOf(character), Through(hazard.Resistance, character));
        // One crossing takes one burst of what is coming down, or leaves them poisoned once: spread over the steps across it.
        var across = 2 * hazard.Reach + 1;
        var lost = hazard.Kind == MissileHazardKind.Falling
            ? hazard.Damage.PerHit(level) / across
            : hazard.Damage.PerSecond(level) * (SecondsPerStep(character) + hazard.PoisonedFor / across);
        return Steps(lost * through, character);
    }

    /// <summary>A corpse about to blow up, the same.</summary>
    /// <remarks>
    /// The measured one: four undead Stygian Dolls dying beside them took 58% of their life within a second (run 2697, the Durance
    /// of Hate); the Arreat Summit has 11 to 19% of a monster's life for a Fire Enchanted one.
    /// </remarks>
    public float OfBlast(int reach, MainPlayer character) => Steps(0.15 * (character.GetStat(StatId.MaxLife) ?? 0) / (2 * reach + 1), character);

    /// <summary>What each step near a corpse that an enemy may blow up is worth: a blast half fire, half physical.</summary>
    /// <param name="blast">What it does, before the character's resistance.</param>
    /// <param name="reach">How far it reaches.</param>
    /// <param name="character">The character.</param>
    public float OfCorpse(double blast, int reach, MainPlayer character) => Steps(blast * (1 + Through(StatId.FireResist, character)) / 2 / (2 * reach + 1), character);

    private static float Steps(double life, MainPlayer character)
    {
        var has = character.GetStat(StatId.Life) is > 0 and var now ? now : character.GetStat(StatId.MaxLife) ?? 0;
        return has <= 0 ? 1 : (float)Math.Min(MostPerStep, life / has * StepsPerLife);
    }

    private static double SecondsPerStep(MainPlayer character)
    {
        // (Faster Run/Walk counts less the more there is of it: 150 x it / (150 + it) percent.)
        var faster = Math.Max(0, character.GetStat(StatId.FasterRunWalk) ?? 0);
        return 1 / (RunSpeed * (1 + 150.0 * faster / (150 + faster) / 100));
    }

    // (A monster's skill levels are not in the tables past its base: about 5 in Normal and 25 in Hell, which their level follows.)
    private static int LevelOf(MainPlayer character) => 5 + (character.GetStat(StatId.Level) ?? 1) / 4;

    private double Through(StatId? resistance, MainPlayer character)
    {
        if (resistance is not { } stat)
            return 1;
        var raised = stat switch
        {
            StatId.FireResist => StatId.MaxFireResist,
            StatId.ColdResist => StatId.MaxColdResist,
            StatId.LightningResist => StatId.MaxLightningResist,
            StatId.PoisonResist => StatId.MaxPoisonResist,
            _ => (StatId?)null,
        };
        var shown = raised is { } cap
            ? GearValue.ShownResist(character.GetStat(stat) ?? 0, character.GetStat(cap) ?? 0, difficulty())
            : Math.Min(GearValue.ResistCap, character.GetStat(stat) ?? 0);
        return 1 - Math.Clamp(shown, -100, 95) / 100.0;
    }
}
