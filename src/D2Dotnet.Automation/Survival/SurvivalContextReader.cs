using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Town;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Memory;

namespace D2Dotnet.Automation.Survival;

// Moved verbatim from the SampleBot's ILegacySurvival.ReadSurvival (Bot.SurvivalCheck.cs) at stage 69 (step 5) of
// .claude/rules/design.md, with its comment: the read of a survival check. What it asked of the bot is given to it: the
// reader, the hit-and-run levels (the RetreatOptions' HitAndRunAreas, which equal the bot's HitAndRun table it read), their
// profile (the game scope's, as Game.ProfileOf read it), the act's difficulty, the retreat under way, the field's mode, their
// own portal, the monsters near them and the belt's surplus (the restock plan). The bot's seam forwarded to it until
// ILegacySurvival went (step 7): the SurvivalCheck takes it.

/// <summary>What a survival check reads: their vitals, the level, their potions and portals, the enemies near them.</summary>
public sealed partial class SurvivalContextReader
{
    private readonly GameReader _reader;
    private readonly RetreatOptions _retreatOptions;
    private readonly Func<MainPlayer, CharacterProfile> _profileOf;
    private readonly IActMap _actMap;
    private readonly Retreat _retreat;
    private readonly FieldMode _fieldMode;
    private readonly TownPortalService _portals;
    private readonly MonsterQueries _monsters;
    private readonly IRestockPlan _plan;

    /// <summary>The read of a check through <paramref name="reader"/>.</summary>
    /// <param name="reader">Their inventory and belt.</param>
    /// <param name="retreatOptions">The hit-and-run levels.</param>
    /// <param name="profileOf">Their profile (whether the character uses mana).</param>
    /// <param name="actMap">The act's difficulty.</param>
    /// <param name="retreat">Whether the character is retreating.</param>
    /// <param name="fieldMode">Whether potions are drunk (not while gold farming).</param>
    /// <param name="portals">Their own portal in the level.</param>
    /// <param name="monsters">The enemies near them.</param>
    /// <param name="plan">The belt's surplus healing potion.</param>
    public SurvivalContextReader(GameReader reader, RetreatOptions retreatOptions, Func<MainPlayer, CharacterProfile> profileOf, IActMap actMap,
        Retreat retreat, FieldMode fieldMode, TownPortalService portals, MonsterQueries monsters, IRestockPlan plan)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(retreatOptions);
        ArgumentNullException.ThrowIfNull(profileOf);
        ArgumentNullException.ThrowIfNull(actMap);
        ArgumentNullException.ThrowIfNull(retreat);
        ArgumentNullException.ThrowIfNull(fieldMode);
        ArgumentNullException.ThrowIfNull(portals);
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(plan);
        (_reader, _retreatOptions, _profileOf, _actMap, _retreat, _fieldMode, _portals, _monsters, _plan) =
            (reader, retreatOptions, profileOf, actMap, retreat, fieldMode, portals, monsters, plan);
    }

    /// <summary>Whether something holds the bot up; null: never asked.</summary>
    public HeldUpWatch? HeldUp { get; init; }

    /// <summary>The weapon the character wears; null: not asked, no weapon shoots.</summary>
    public Items.WeaponSkills? Weapons { get; init; }

    /// <summary>The skills' mana costs, for the casts their mana pays for; none: not counted.</summary>
    public Combat.SkillMana? SkillMana { get; init; }

    /// <summary>Whether a skill of theirs hurts a monster (null: every one is taken to): the casts left are of those that hurt one near.</summary>
    public Func<MainPlayer, SkillId, Monster, bool>? Hurts { get; init; }

    /// <summary>Where a blink (of two at most) takes them clear of the enemies given, from where the character stands (null: the character has none).</summary>
    public Func<MainPlayer, IReadOnlyList<Monster>, Point?>? SafeLanding { get; init; }

    /// <summary>What the blasts of those that blow up as they die would take of the character (null: never asked).</summary>
    public World.IThreatAssessment? Threats { get; init; }

    /// <summary>Where a great fall of their life is told (null: nowhere).</summary>
    public Microsoft.Extensions.Logging.ILogger? Logger { get; init; }

    private readonly BossFallWatch _bossFall = new();
    private BlastWatch? _blastWatch;
    private BlastWatch Blasts => _blastWatch ??= new() { Said = line => { if (Logger is { } logger) Log(logger, line); } };

    [Microsoft.Extensions.Logging.LoggerMessage(Level = Microsoft.Extensions.Logging.LogLevel.Information, Message = "{Line}")]
    private static partial void Log(Microsoft.Extensions.Logging.ILogger logger, string line);

    /// <summary>When a monster that blew up as it died last took life off the character, as of the last check (<see cref="DateTime.MinValue"/>: none did of late).</summary>
    public DateTime LastBlast { get; private set; } = DateTime.MinValue;

    // (The watch forgets one after a pause between two looks; for the way on it is kept.)
    private DateTime BlastSeen(DateTime at)
    {
        if (at > LastBlast)
            LastBlast = at;
        return at;
    }

    // Those near enough for their blast to hit by the time a potion's key is pressed and shows.
    private const double PotionTakes = 0.35;

    // No monster runs its way into a blast's reach from further off within PotionTakes: the others are not looked up.
    private const double BurstsFrom = 15;

    private bool BurstKills(MainPlayer player, IReadOnlyList<Monster> enemies) =>
        Threats is { } threats
        && enemies.Where(m => m.Position.DistanceTo(player.Position) is <= BurstsFrom and var off && Combat.OutOfThePack.BlowsUpOnCharacter(_monsters, m, off, PotionTakes)).ToList() is { Count: > 0 } bursting
        && threats.Assess(player, player.Position, bursting, World.ThreatStay.Fighting).OneBlowKills;

    // The read of a check (stage 24's SurvivalContextOf, without the life seen and the times: the check adds them).
    /// <summary>The survival context read now for <paramref name="player"/>, without the life seen and the potions' times.</summary>
    /// <param name="player">Them, as just read.</param>
    public SurvivalContext Read(MainPlayer player)
    {
        ArgumentNullException.ThrowIfNull(player);
        var now = DateTime.UtcNow;
        var inventory = _reader.ReadInventory();
        var hitAndRun = _retreat.IsHitAndRun(player.Area);
        IReadOnlyList<Monster> enemies = [.. _monsters.Enemies(player.Position, DefaultSurvivalPolicy.ShotFrom)];
        var shutIn = hitAndRun && _portals.ShutIn(player);
        // (One that monsters keep the character from is none: judged as if it were still to be opened.)
        var own = !hitAndRun || _retreat.Retreating && _portals.KeptFromPortal ? null : shutIn ? _portals.OwnPortalWithinBars(player) : _portals.OwnPortalHere(player, 400);
        var oneHopOff = hitAndRun ? _portals.OwnPortalOneHopOff(player) : null;
        var near = enemies.Where(m => m.Position.DistanceTo(player.Position) <= DefaultSurvivalPolicy.DryAmong).ToList();
        return new SurvivalContext
        {
            Now = now,
            Life = player.LifePercent ?? 100,
            Mana = player.ManaPercent ?? 100,
            Vitals = VitalsOf(player, now),
            Area = player.Area,
            Position = player.Position,
            Class = player.Class,
            UsesMana = _profileOf(player).UsesMana,
            Fights = _profileOf(player).Style.Kind,
            States = player.States,
            Difficulty = _actMap.KnownAct?.Difficulty,
            SwingsWithoutMana = _profileOf(player).Style.SwingsWithoutSkills(_actMap.KnownAct?.Difficulty) || Combat.CastReach.ShootsWeapon(player, _profileOf(player).Style, Weapons),
            CastsLeft = SkillMana?.CastsLeft(player, Hurts is { } hurts && near.Count > 0 ? skill => near.Any(m => hurts(player, skill, m)) : null),
            ManaDrainers = near.Count(_monsters.DrainsMana),
            PoisonLengthReduced = player.GetStat(StatId.PoisonLengthReduced) ?? 0,
            PoisonResist = player.GetStat(StatId.PoisonResist) ?? 0,
            ColdResist = player.GetStat(StatId.ColdResist) ?? 0,
            Stamina = player.GetStat(StatId.MaxStamina) is > 0 and var most ? 100 * (player.GetStat(StatId.Stamina) ?? 0) / most : null,
            Retreating = _retreat.Retreating,
            NoPotions = _fieldMode.NoPotions,
            InHitAndRunLevel = hitAndRun,
            OwnPortalDistance = own is null ? null : player.Position.DistanceTo(own.Position),
            OwnPortalRises = own is { Mode: 1 },
            ShutIn = shutIn,
            OwnPortalOneHopOff = oneHopOff is not null,
            OwnPortalBeset = () => hitAndRun && !shutIn && _portals.OwnPortalBeset(player),
            TownPortals = inventory.TownPortalCharges(),
            Enemies = enemies,
            SafeLanding = () => Combat.OutOfThePack.BesidePortal(oneHopOff?.Position, player.Position, enemies) ?? SafeLanding?.Invoke(player, enemies),
            BurstKills = BurstKills(player, enemies),
            BurstersAbout = enemies.Any(m => m.Position.DistanceTo(player.Position) <= BurstsFrom && _monsters.CorpseBlowsUp(m)),
            LastBlast = BlastSeen(Blasts.Look(now, player.LifeShare(), player.Position, enemies, _monsters.DeathReaches)),
            Belt = inventory.Belt,
            Carried = [.. inventory.Items.Where(i => i.Location == ItemLocation.Inventory)],
            BossDiesIn = _bossFall.Look(now, DefaultSurvivalPolicy.NamedBosses(enemies, player.Position)),
            HeldUp = HeldUp is { IsHeldUp: true } watch ? watch.Lately : TimeSpan.Zero,
            HealingSurplus = () => _plan.Surplus(inventory.Belt, PotionType.Healing),
        };
    }

    // Their life and mana in points, with the game's forecast of where the potions at work take them.
    // (The forecast is in the base stats: gear that replenishes life adds its own to stat 74 of the full ones.)
    private static LifeReading VitalsOf(MainPlayer player, DateTime at)
    {
        VitalReading? Of(StatId points, StatId most, StatId forecast) =>
            player.GetStat(most) is { } max and > 0 ? new VitalReading(at, player.GetStat(points) ?? 0, max, player.BaseStats.GetValue(forecast)) : null;
        return new LifeReading(at, player.LifePercent ?? 100)
        {
            LifePoints = Of(StatId.Life, StatId.MaxLife, StatId.ReplenishLife),
            ManaPoints = Of(StatId.Mana, StatId.MaxMana, StatId.ManaRecovery),
        };
    }
}
