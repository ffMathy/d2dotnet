using D2Dotnet.Automation.Persistence;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Items;

// Stage 53 of docs/architecture.md, section 8.2: the SampleBot's static Act3.OldWeapon (the weapon Khalim's Will or the
// Hellforge Hammer replaced, worn again after the orb or the forge) becomes the WieldScope that EquipmentService.Wield
// returns; the weapon's unit id is also kept in an IWieldStore, so a restart mid-quest still puts it back. The clicks
// themselves (Act3.WearInHand, WearOldWeapon) stay the SampleBot's behind ILegacyEquipment until the Items stage moves
// them. Stage 64: asynchronous (the clicks open the inventory, an awaited panel): WieldAsync, PutBackAsync, and the scope
// an IAsyncDisposable (an `await using` puts the old weapon back on every way out). Stage 69 (step 15): the ILegacyEquipment
// seam is retired: her name is her read through the heartbeat (the bot's Player().Name), the clicks the QuestWeapons'
// (IWeaponSwap: the SampleBot's QuestEquipment, moved).

/// <summary>Quest weapons worn for a moment (Khalim's Will at the Compelling Orb, the Hellforge Hammer at the forge).</summary>
public sealed partial class EquipmentService
{
    private readonly HeartbeatPlayer _player;
    private readonly IWeaponSwap _weapons;
    private readonly IWieldStore _store;
    private readonly ILogger _logger;

    /// <summary>
    /// Quest weapons worn by <paramref name="weapons"/>' clicks, the weapon taken off kept in <paramref name="store"/> under
    /// the name of <paramref name="player"/>.
    /// </summary>
    public EquipmentService(HeartbeatPlayer player, IWeaponSwap weapons, IWieldStore store, ILogger<EquipmentService>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(weapons);
        ArgumentNullException.ThrowIfNull(store);
        (_player, _weapons, _store) = (player, weapons, store);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    // Her name (the old weapon is remembered per character): the seam's CharacterName, the bot's Player().Name.
    private string CharacterName => _player.Player().Name;

    /// <summary>
    /// <paramref name="item"/> worn in the weapon slot until the scope returned is disposed, which wears the weapon it
    /// replaced again. The replaced weapon is remembered on disk; when <paramref name="item"/> was already worn (a
    /// restart mid-quest), the one remembered is the one put back.
    /// </summary>
    public async Task<WieldScope> WieldAsync(ItemId item, CancellationToken cancellationToken = default)
    {
        var character = CharacterName;
        if (await _weapons.WearInHandAsync(item, cancellationToken).ConfigureAwait(false) is { } old)
            _store.RememberOldWeapon(character, old);
        return new WieldScope(this, item, _store.OldWeapon(character));
    }

    /// <summary>
    /// The weapon remembered (or her best one) worn again instead of <paramref name="instead"/>, and forgotten: what a
    /// <see cref="WieldScope"/> does when disposed, and what a town chore does after a quest interrupted while the quest
    /// weapon was in hand. Nothing happens when <paramref name="instead"/> is not worn.
    /// </summary>
    public async Task PutBackAsync(ItemId instead, CancellationToken cancellationToken = default)
    {
        var character = CharacterName;
        var old = _store.OldWeapon(character);
        await _weapons.WearOldWeaponAsync(instead, old, cancellationToken).ConfigureAwait(false);
        _store.ForgetOldWeapon(character);
        Log(_logger, $"The weapon {(old is { } id ? $"{id} " : "")}worn again instead of {instead}.");
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}

/// <summary>
/// A quest weapon in hand (<see cref="EquipmentService.WieldAsync"/>): disposing it wears the weapon it replaced again, once.
/// </summary>
/// <remarks>
/// An <c>await using</c> block puts the old weapon back on every way out, an interrupt's too (clicks while the goal runner waits
/// to handle it); the quest steps (Quests.QuestSteps) dispose it only when their steps went through, and an interrupted quest
/// leaves the weapon to <see cref="EquipmentService.PutBackAsync"/> later, by the id kept on disk.
/// </remarks>
public sealed class WieldScope : IAsyncDisposable
{
    private readonly EquipmentService _service;
    private bool _disposed;

    internal WieldScope(EquipmentService service, ItemId wielded, UnitId? replaced) =>
        (_service, Wielded, Replaced) = (service, wielded, replaced);

    /// <summary>The quest weapon worn.</summary>
    public ItemId Wielded { get; }

    /// <summary>The unit id of the weapon it replaced, when one is remembered.</summary>
    public UnitId? Replaced { get; }

    /// <summary>True once the old weapon was put back.</summary>
    public bool IsDisposed => _disposed;

    /// <summary>Wears the replaced weapon again (once).</summary>
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
            return;
        _disposed = true;
        await _service.PutBackAsync(Wielded).ConfigureAwait(false);
    }
}
