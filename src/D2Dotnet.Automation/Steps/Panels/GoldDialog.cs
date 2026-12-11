using D2Dotnet.Automation.World;

namespace D2Dotnet.Automation.Steps.Panels;

// Moved verbatim from the SampleBot's TownChores.StashGold, WithdrawGold and WithdrawForPotions (TownChores.cs:436-470,
// 698-760) at stage 21 of docs/architecture.md: the dialog's steps (its buttons, now HdLayout's, the amount typed over
// the one offered, Enter), with the panels, input and clock given to it. Each wait keeps the name its caller gave it,
// so the idle log reads as before. When gold moves and how much stays with the town chores (GoldService later).

/// <summary>
/// The gold dialog: opened by the inventory's gold button (gold into the stash) or the stash's withdraw button (gold out
/// of it). It offers all the gold it can move; an amount typed over it moves that much, and Enter confirms.
/// </summary>
public sealed class GoldDialog
{
    private readonly GameUi _ui;
    private readonly IGameInput _input;
    private readonly IGameClock _clock;
    private readonly HdLayout _layout;

    /// <summary>The gold dialog, opened through <paramref name="ui"/> and typed into through <paramref name="input"/>.</summary>
    /// <param name="ui">The panels' clicks.</param>
    /// <param name="input">The keys and the text typed.</param>
    /// <param name="clock">The waits.</param>
    /// <param name="layout">Where the gold buttons are.</param>
    public GoldDialog(GameUi ui, IGameInput input, IGameClock clock, HdLayout layout)
    {
        ArgumentNullException.ThrowIfNull(ui);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(layout);
        (_ui, _input, _clock, _layout) = (ui, input, clock, layout);
    }

    /// <summary>
    /// Opens the dialog that puts carried gold in the stash (the stash and the inventory open): the inventory's gold
    /// button, then 500 ms for the dialog.
    /// </summary>
    /// <param name="why">The wait's name in the idle log (the method that stashes).</param>
    public void OpenDeposit(string why)
    {
        _ui.ClickRightPanel(_layout.GoldButton);
        _clock.Sleep(TimeSpan.FromMilliseconds(500), why);
    }

    /// <summary>
    /// Opens the dialog that takes gold out of the stash (the stash open on its personal tab): the withdraw button, then
    /// 500 ms for the dialog.
    /// </summary>
    /// <param name="why">The wait's name in the idle log (the method that takes gold out).</param>
    public void OpenWithdraw(string why)
    {
        _ui.ClickLeftPanel(_layout.WithdrawButton);
        _clock.Sleep(TimeSpan.FromMilliseconds(500), why);
    }

    /// <summary>
    /// Types <paramref name="amount"/> over the amount the dialog offers (all of it): eight backspaces, the digits, then
    /// 200 ms.
    /// </summary>
    /// <param name="amount">The gold to move.</param>
    /// <param name="why">The wait's name in the idle log.</param>
    public void TypeAmount(int amount, string why)
    {
        for (var i = 0; i < 8; i++)
            _input.PressKey(VirtualKeys.Back);
        _input.TypeText(amount.ToString(System.Globalization.CultureInfo.CurrentCulture));
        _clock.Sleep(TimeSpan.FromMilliseconds(200), why);
    }

    /// <summary>Confirms the dialog with Enter: the gold moves.</summary>
    public void Confirm() => _input.PressKey(VirtualKeys.Return);
}
