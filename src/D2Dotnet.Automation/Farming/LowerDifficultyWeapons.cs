using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Session;
using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Automation.Town;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Farming;

/// <summary>
/// A weapon their attack is cast with (javelins, a bow, a claw) bought from a smith of an easier difficulty who always has one, when
/// the character owns none they can wear: without it they have no attack at all. A short game there for the smith only, and back.
/// </summary>
// (Sereth, an Amazon of level 38 with their points in Lightning Fury and Charged Strike and no javelin, swung a sword through Nightmare: the smith there has
// only magic goods, and no javelin among 45 of them, while in Normal Charsi has two or three in every game, weapons.txt's CharsiMin;
// run4170 13:30:54 and run4171 13:41:35, 26 December 2026.)
public sealed partial class LowerDifficultyWeapons : IActivity
{
    /// <summary>After a trip, no other one before this: one that brought nothing is not made again at once.</summary>
    public static readonly TimeSpan Between = TimeSpan.FromMinutes(30);

    // The gold a trip is made with, all theirs: a plain Javelin or Short Bow is a few hundred at most.
    private const int LeastGold = 1000;

    private readonly GameReader _reader;
    private readonly IGameClock _clock;
    private readonly GameDatabase _data;
    private readonly GearEvaluator _rules;
    private readonly ShopService _shops;
    private readonly TownServiceRoles _roles;
    private readonly INewGames _games;
    private readonly ILogger _logger;
    private DateTimeOffset _next = DateTimeOffset.MinValue;

    /// <summary>The trips.</summary>
    /// <param name="reader">What the character owns, and the difficulty of the game the character is in.</param>
    /// <param name="clock">The time.</param>
    /// <param name="data">What each smith sells.</param>
    /// <param name="rules">The weapons their attack is cast with, and what the character can wear.</param>
    /// <param name="shops">Their gold.</param>
    /// <param name="roles">Them, and the commands: the way to the smith, the purchase, the weapon worn.</param>
    /// <param name="games">The game in the lower difficulty, and the one back.</param>
    /// <param name="logger">The log lines.</param>
    public LowerDifficultyWeapons(GameReader reader, IGameClock clock, GameDatabase data, GearEvaluator rules, ShopService shops, TownServiceRoles roles,
        INewGames games, ILogger<LowerDifficultyWeapons>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(shops);
        ArgumentNullException.ThrowIfNull(roles);
        ArgumentNullException.ThrowIfNull(games);
        (_reader, _clock, _data, _rules, _shops, _roles, _games) = (reader, clock, data, rules, shops, roles, games);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>True while what is done in the game the character is in is lost with it: no trip then. Null: never.</summary>
    public Func<bool>? KeepsGame { get; init; }

    /// <summary>The trip's checkpoints (.claude/rules/flow-and-interrupts.md); the one from DI shares the panel's tree.</summary>
    public StepScope Steps { get => _steps ??= new StepScope(); init => _steps = value; }

    private StepScope? _steps;

    private Difficulty Here => _roles.Act.Act.Difficulty;

    /// <inheritdoc/>
    public string Title => "A weapon for their attack from an easier smith";

    /// <inheritdoc/>
    public string LogName => nameof(LowerDifficultyWeapons);

    /// <inheritdoc/>
    public IReadOnlyList<MonsterId> RewardGivers => [];

    /// <inheritdoc/>
    public int MinimumLevel(ActivityContext context) => 1;

    /// <inheritdoc/>
    public Readiness Readiness(ActivityContext context) => Activities.Readiness.Ready;

    /// <summary>True in Normal, between two trips, with a weapon for their attack owned or none asked, or with no smith below who always has one.</summary>
    public bool IsDone(ActivityContext context) => Here == Difficulty.Normal || _clock.Time.GetUtcNow() < _next || KeepsGame?.Invoke() == true || Target() is null;

    private (Difficulty Where, TownNpcSet Town)? Target()
    {
        var player = _roles.Player.Player();
        return _rules.HasWantedWeapon(player, _reader.ReadInventory().Items) || _shops.Purse() < LeastGold ? null
            : SmithFor(_data, player, _rules.WeaponsWanted(player), Here);
    }

    /// <summary>The nearest easier difficulty, and the first town in it, whose smith has in every game a plain weapon of the types wanted that the character can wear.</summary>
    /// <param name="data">What each smith sells.</param>
    /// <param name="player">Their level, strength and dexterity.</param>
    /// <param name="wanted">The item types.</param>
    /// <param name="here">The difficulty the character plays.</param>
    internal static (Difficulty Where, TownNpcSet Town)? SmithFor(GameDatabase data, MainPlayer player, IReadOnlyList<string> wanted, Difficulty here)
    {
        int strength = player.BaseStats.GetValue(StatId.Strength) ?? 0, dexterity = player.BaseStats.GetValue(StatId.Dexterity) ?? 0;
        for (var where = here - 1; where >= Difficulty.Normal; where--)
        {
            // (From that item level on every one is magic, and which ones there are is up to chance.)
            foreach (var town in TownNpcs.All.Where(t => LowerDifficultyBases.ShopItemLevel(where, t.Act, player.Level) < LowerDifficultyBases.AllMagicFrom))
            {
                if (data.ShopSupply.SoldBy(town.Smith, where).Any(k => data.ShopSupply.AlwaysSells(town.Smith, where, k.Id)
                    && wanted.Any(t => data.IsItemType(k.Type, t))
                    && k.RequiredLevel <= player.Level && k.RequiredStrength <= strength && k.RequiredDexterity <= dexterity))
                    return (where, town);
            }
        }

        return null;
    }

    /// <summary>The trip: a game in the easier difficulty, its smith, the weapon worn, and a game in this one again.</summary>
    public async Task RunAsync(ActivityContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (Here == Difficulty.Normal || Target() is not { } target)
            return;
        var home = Here;
        _next = _clock.Time.GetUtcNow() + Between;
        var smith = _data.Localization[target.Town.Smith] ?? target.Town.Smith.ToString();
        Log(_logger, $"No weapon of theirs casts their attack ({string.Join(" or ", _rules.WeaponsWanted(_roles.Player.Player()))}), and {smith} in {target.Where} always has one: there and back.");
        using var why = context.Reporter.Because($"no weapon of theirs casts their attack, and {smith} in {target.Where} always sells one");
        await _games.ThereAndBackAsync(_reader, Steps, home, target.Where, async () =>
        {
            await _roles.Bus.InvokeAsync(new Navigation.TravelTo(target.Town.Town), cancellationToken).ConfigureAwait(false);
            await Steps.MarkAsync($"buying a weapon for their attack from {smith}", cancellationToken).ConfigureAwait(false);
            if (await _roles.Bus.InvokeAsync<bool>(new BuyMissingGear(), cancellationToken).ConfigureAwait(false))
                await _roles.Bus.InvokeAsync(new WearUpgrades(), cancellationToken).ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}
