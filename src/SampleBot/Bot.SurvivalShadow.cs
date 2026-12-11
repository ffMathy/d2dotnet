using D2Dotnet;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Game;

// Stage 24 of docs/architecture.md: the survival decision in shadow. DrinkIfNeeded's tree still acts; the library's
// DefaultSurvivalPolicy (the same tree, moved verbatim) decides beside it on the same reads, and every disagreement is
// logged as "Shadow survival: old=..., new=...". Stage 25 makes the policy's decision the one acted on, and this goes.
internal sealed partial class Bot
{
    private readonly ISurvivalPolicy _survivalPolicy = survivalPolicy ?? new DefaultSurvivalPolicy(new SurvivalOptions(), data);

    // What the old tree did at this check (null until it did something), and the potion it asked for.
    private SurvivalDecision? _oldSurvival;
    private PotionType? _oldSurvivalNeed;

    // The last disagreement logged, so the same one is not logged at every check of a fight (once every 5 s).
    private (string Line, DateTime At) _lastShadowLine;

    /// <summary>The survival policy beside the old tree.</summary>
    public ISurvivalPolicy SurvivalPolicy => _survivalPolicy;

    /// <summary>The checks at which the old tree and the policy were compared.</summary>
    public int ShadowSurvivalChecks { get; private set; }

    /// <summary>The disagreements between the old tree and the policy so far (logged or not).</summary>
    public int ShadowSurvivalDisagreements { get; private set; }

    /// <summary>What the old tree and the policy decided at the last check (either null when it decided nothing).</summary>
    public (SurvivalDecision? Old, SurvivalDecision? New) LastShadowSurvival { get; private set; }

    /// <summary>
    /// The survival context at a check, read as the old tree reads: her life seen in the last 3 seconds with this
    /// reading added (what the tree adds before it decides), the enemies within 30 (the furthest it looks), her own
    /// portal only in a hit-and-run level.
    /// </summary>
    public SurvivalContext SurvivalContextOf(MainPlayer player)
    {
        var now = DateTime.UtcNow;
        var life = player.LifePercent ?? 100;
        var inventory = reader.ReadInventory();
        var hitAndRun = HitAndRun.Contains(player.Area);
        return new SurvivalContext
        {
            Now = now,
            Life = life,
            Mana = player.ManaPercent ?? 100,
            LifeSeen = [.. _lifeSeen.Where(l => now - l.At <= TimeSpan.FromSeconds(3)).Select(l => new LifeReading(l.At, l.Life)), new LifeReading(now, life)],
            Area = player.Area,
            Position = player.Position,
            Class = player.Class,
            States = player.States,
            LifeReplenishing = player.BaseStats.Contains(StatId.ReplenishLife),
            Difficulty = _act?.Difficulty,
            Retreating = _retreating,
            NoPotions = NoPotions,
            InHitAndRunLevel = hitAndRun,
            OwnPortalDistance = hitAndRun && OwnPortalHere(player, 400) is { } portal ? player.Position.DistanceTo(portal.Position) : null,
            TownPortals = inventory.TownPortalCharges(),
            Enemies = [.. Enemies(player.Position, 30)],
            Belt = inventory.Belt,
            Carried = [.. inventory.Items.Where(i => i.Location == ItemLocation.Inventory)],
            HealingSurplus = () => Shop.Surplus(this, inventory.Belt, PotionType.Healing),
            Timers = new SurvivalTimers
            {
                LastPotion = _lastPotion,
                LastRejuvenation = _lastRejuvenation,
                LastHealing = _lastHealing,
                LastMana = _lastMana,
                LastAntidote = _lastAntidote,
                LastThawing = _lastThawing,
                LastFleeToTown = _lastFleeToTown,
            },
        };
    }

    // The policy's decision at this check, before the old tree acts; null (logged) if it could not decide: the shadow
    // never changes what the old tree does.
    private SurvivalDecision? ShadowSurvival(MainPlayer player)
    {
        _oldSurvival = null;
        _oldSurvivalNeed = null;
        try
        {
            return _survivalPolicy.Evaluate(SurvivalContextOf(player));
        }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException or NullReferenceException or KeyNotFoundException or IndexOutOfRangeException)
        {
            Log($"Shadow survival: the policy failed: {e.GetType().Name}: {e.Message}");
            return null;
        }
    }

    // What the old tree did (the last call wins: it acts once a check).
    private void OldSurvival(SurvivalDecision decision) => _oldSurvival = decision with { Need = decision.Need ?? _oldSurvivalNeed };

    // An exception the old tree throws, noted as what it decided: LowLife leaves the game, NeedTown retreats.
    private T Shadowed<T>(T interrupt) where T : Exception
    {
        OldSurvival(new SurvivalDecision(interrupt is NeedTown ? SurvivalAction.Retreat : SurvivalAction.LeaveGame, interrupt.Message));
        return interrupt;
    }

    // The old tree's decision against the policy's; a disagreement logged with what she saw.
    private void CompareSurvival(SurvivalDecision? shadow, MainPlayer player)
    {
        if (shadow is null || _oldSurvival is not { } old)
            return; // (the policy failed, or the old tree was cut short by something else: a death, the stop key)
        LastShadowSurvival = (old, shadow);
        ShadowSurvivalChecks++;
        if (ShadowKey(old) == ShadowKey(shadow))
            return;
        ShadowSurvivalDisagreements++;
        var line = $"Shadow survival: old={old}, new={shadow}";
        if (_lastShadowLine.Line == line && DateTime.UtcNow - _lastShadowLine.At < TimeSpan.FromSeconds(5))
            return;
        _lastShadowLine = (line, DateTime.UtcNow);
        Log($"{line} (life {player.LifePercent}%, mana {player.ManaPercent}%, {Enemies(player.Position, 15).Count()} monsters within 15, in {player.Area}).");
    }

    /// <summary>
    /// What is compared of a decision: what it does, why, the potion asked for, whether it is a way out, and for a plain
    /// potion where it comes from (the belt's column or the inventory). A rejuvenation drunk as a way out, an antidote and
    /// a thawing potion are drunk from the belt, else the inventory, by the old tree without saying which.
    /// </summary>
    public static string ShadowKey(SurvivalDecision decision)
    {
        var plainDrink = !decision.Emergency && decision.Action is SurvivalAction.DrinkHealing or SurvivalAction.DrinkMana or SurvivalAction.DrinkRejuvenation;
        var from = !plainDrink ? "" : decision.BeltPotion is { } potion ? $"column {potion.Position.X + 1}" : "inventory";
        return $"{decision.Action}|{decision.Reason}|{decision.Need}|{decision.Emergency}|{from}";
    }

    // The action of drinking a potion of the kind.
    private static SurvivalAction DrinkOf(PotionType type) => type switch
    {
        PotionType.Rejuvenation => SurvivalAction.DrinkRejuvenation,
        PotionType.Mana => SurvivalAction.DrinkMana,
        PotionType.Antidote => SurvivalAction.DrinkAntidote,
        PotionType.Thawing => SurvivalAction.DrinkThawing,
        _ => SurvivalAction.DrinkHealing,
    };

    // The action of drinking this belt potion (a surplus taken for healing may be a rejuvenation).
    private static SurvivalAction DrinkOf(Item potion) =>
        potion.IsRejuvenationPotion ? SurvivalAction.DrinkRejuvenation
        : potion.IsManaPotion ? SurvivalAction.DrinkMana
        : potion.IsAntidotePotion ? SurvivalAction.DrinkAntidote
        : potion.IsThawingPotion ? SurvivalAction.DrinkThawing
        : SurvivalAction.DrinkHealing;
}
