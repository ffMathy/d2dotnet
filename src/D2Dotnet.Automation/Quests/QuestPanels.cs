using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Quests;

// Stage 69 (step 16) of the architecture's migration: the panels the act quests go through (the Horadric Orifice's staff in Act 2,
// the Potion of Life drunk in Act 3), which they took from the SampleBot's bot through ILegacyActQuests: the inventory
// opened and an item of it right-clicked (the bot's InventoryUi and Ui), the panels closed (its PanelCloser) and the imbue
// panel the orifice opens (its ImbueUi). Each member is the call the bot made, verbatim. A role of its own so the act
// quests' tests fake it (convention (d), as at step 15).

/// <summary>The panels the act quests go through: the inventory, the panels closed, and the panel an object opens to take an item.</summary>
/// <remarks>
/// Default <see cref="QuestPanels"/>. Register one of your own before <c>AddD2Automation</c>, and every consumer
/// takes it.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/GoalRoles.cs" region="IQuestPanels"/></example>
public interface IQuestPanels
{
    /// <summary>Opens the inventory panel.</summary>
    Task OpenInventoryAsync(CancellationToken cancellationToken = default);

    /// <summary>Right-clicks <paramref name="item"/> in the inventory panel shown (a potion drunk).</summary>
    void RightClickInInventory(Item item);

    /// <summary>Closes every panel open.</summary>
    void ClosePanels();

    /// <summary>True while the panel an object opens to take an item (the Horadric Orifice's) is shown.</summary>
    bool ImbuePanelOpen();

    /// <summary>Picks <paramref name="item"/> up from the inventory shown with that panel (<paramref name="why"/>: the wait's name).</summary>
    Task ImbuePickUpAsync(Item item, string why, CancellationToken cancellationToken = default);

    /// <summary>Drops the item on the cursor into that panel's region.</summary>
    Task ImbueDropAsync(string why, CancellationToken cancellationToken = default);

    /// <summary>Presses that panel's button.</summary>
    Task ImbueAcceptAsync(string why, CancellationToken cancellationToken = default);
}

/// <summary><see cref="IQuestPanels"/> over the inventory panel, the game's panels, the panel closer and the imbue panel.</summary>
public sealed class QuestPanels : IQuestPanels
{
    private readonly InventoryPanel _inventory;
    private readonly GameUi _ui;
    private readonly PanelCloser _panels;
    private readonly ImbuePanel _imbue;

    /// <summary>The act quests' panels.</summary>
    /// <param name="inventory">The inventory panel (opened, an item's centre).</param>
    /// <param name="ui">The clicks on the right panel.</param>
    /// <param name="panels">Closes the panels.</param>
    /// <param name="imbue">The panel an object opens to take an item.</param>
    public QuestPanels(InventoryPanel inventory, GameUi ui, PanelCloser panels, ImbuePanel imbue)
    {
        ArgumentNullException.ThrowIfNull(inventory);
        ArgumentNullException.ThrowIfNull(ui);
        ArgumentNullException.ThrowIfNull(panels);
        ArgumentNullException.ThrowIfNull(imbue);
        (_inventory, _ui, _panels, _imbue) = (inventory, ui, panels, imbue);
    }

    /// <inheritdoc />
    public Task OpenInventoryAsync(CancellationToken cancellationToken = default) => _inventory.OpenAsync(cancellationToken: cancellationToken);

    /// <inheritdoc />
    public void RightClickInInventory(Item item) => _ui.ClickRightPanel(_inventory.CentreOf(item), right: true);

    /// <inheritdoc />
    public void ClosePanels() => _panels.ClosePanels();

    /// <inheritdoc />
    public bool ImbuePanelOpen() => _imbue.IsOpen();

    /// <inheritdoc />
    public Task ImbuePickUpAsync(Item item, string why, CancellationToken cancellationToken = default) => _imbue.PickUpAsync(item, why, cancellationToken: cancellationToken);

    /// <inheritdoc />
    public Task ImbueDropAsync(string why, CancellationToken cancellationToken = default) => _imbue.DropAsync(why, cancellationToken: cancellationToken);

    /// <inheritdoc />
    public Task ImbueAcceptAsync(string why, CancellationToken cancellationToken = default) => _imbue.AcceptAsync(why, cancellationToken: cancellationToken);
}
