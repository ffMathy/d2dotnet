using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.Steps.Commands;
using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Screen;

namespace D2Dotnet.Docs.Samples.Roles;

internal static class StepRoles
{
    #region IAimCalibration
    // After the game's window was resized: the aim measured again before the next click.
    public static void AfterResize(IAimCalibration aim) => aim.Calibrate();
    #endregion

    #region IClientArea
    public static (int X, int Y) CentreOf(IClientArea window)
    {
        var (x, y, width, height) = window.ClientArea();
        return (x + width / 2, y + height / 2);
    }
    #endregion

    #region IGameEntryWindows
    // The title screen as it is now, without a click.
    public static Screenshot LookAtTheMenu(IGameEntryWindows windows) => windows.Capture();
    #endregion

    #region IGameInput
    // A spot aimed at and clicked: window messages to the game, the player's own mouse stays where it is.
    public static void ClickAt(IGameInput input, (int X, int Y) screen)
    {
        input.AimAt(screen);
        input.LeftClick();
    }
    #endregion

    #region IKeyHold
    // Space held a second and a half where the input can hold a key; pressed where it cannot.
    public static void HoldSpace(IGameInput input)
    {
        if (input is IKeyHold hold)
            hold.HoldKey(' ', TimeSpan.FromMilliseconds(1500));
        else
            input.PressKey(' ');
    }
    #endregion

    #region IButtonHold
    // A stream of cold held on a spot for a second where the input can hold a button; one click where it cannot.
    public static async Task StreamAt(IGameInput input, (int X, int Y) spot, CancellationToken cancellationToken)
    {
        input.AimAtWorld(spot);
        if (input is IButtonHold hold)
        {
            using var held = hold.HoldRight();
            await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken);
        }
        else
            input.RightClickStandingStill();
    }
    #endregion

    #region IKeysBeside
    // A belt's first column drunk now, beside a cast under way where the input allows it; as any key where it does not.
    public static void DrinkFirstColumn(IGameInput input)
    {
        if (input is IKeysBeside beside)
            beside.PressBeside('1');
        else
            input.PressKey('1');
    }
    #endregion

    #region IInputHook
    // How often the game tried to take the player's mouse or the focus, and was refused.
    public static string Refused(IInputHook hook) =>
        $"{hook.Blocked.CursorMoves} cursor moves, {hook.Blocked.CursorClips} clips, {hook.Blocked.FocusGrabs} focus grabs";
    #endregion

    #region IScreenAim
    // The cursor on a monster's body, for a skill cast by its key.
    public static void AimAtBody(IScreenAim aim, MainPlayer player, Monster monster) =>
        aim.Aim(player.Position, monster.Position, aim.AimHeightFor(monster));
    #endregion

    #region ISkillSelection
    // Their left button a plain attack, as the pick-up of a corpse wants it.
    public static bool PlainLeftButton(ISkillSelection skills) => skills.MakeLeftAttack();
    #endregion

    #region IStallWatch
    // What the game made of a step that did not move them: watched from before the click, told after it.
    public static string WhyStuck(IStallWatch watch, IGameState state, Action step)
    {
        var told = watch.Watch();
        step();
        return told(state.Player);
    }
    #endregion

    #region IUnitClicks
    // Opens a chest the character stands by: the unit is targeted through the game's memory, not searched for on the screen.
    public static Task<bool> OpenAsync(IUnitClicks clicks, GameObject chest, CancellationToken cancellationToken) =>
        clicks.ClickAsync(new UnitRef(UnitType.Object, chest.Id, chest.Position, "chest"), cancellationToken: cancellationToken);
    #endregion

    #region IRepeatedUnitClicks
    // Into a portal as soon as the game lets them: clicked on from the first sight of it, until the character is elsewhere.
    public static Task<int> EnterAsync(IRepeatedUnitClicks clicks, IGameState state, GameObject portal, CancellationToken cancellationToken)
    {
        var from = state.Player.Area;
        return clicks.InteractUntilAsync(new UnitRef(UnitType.Object, portal.Id, portal.Position), () => state.Player.Area != from, TimeSpan.FromSeconds(3), cancellationToken);
    }
    #endregion

    #region IUnitTargeter
    // A monster held as the hovered unit while several casts go: each lands on it, wherever the cursor is.
    public static void CastTwiceAt(IUnitTargeter targeter, IGameInput input, Monster monster)
    {
        using var held = targeter.Hold(new UnitRef(UnitType.Monster, monster.Id, monster.Position, "monster"));
        input.RightClickStandingStill();
        input.RightClickStandingStill();
    }
    #endregion

    #region INpcDialogOpener
    public static async Task GreetAsync(INpcDialogOpener dialogs, CancellationToken cancellationToken)
    {
        if (await dialogs.OpenDialogAsync(MonsterId.Akara, cancellationToken))
            await dialogs.CloseDialogAsync(cancellationToken);
    }
    #endregion

    #region IQuestLogProof
    // In town: the quest log opened, pictured and closed again, beside the log line that says the quest is done.
    public static Task ProveAsync(IQuestLogProof proof, CancellationToken cancellationToken) => proof.TakeAsync("after the Den of Evil", cancellationToken);
    #endregion

    #region IWaypointMenu
    // With the waypoint's menu open: the destination picked, the menu closed when it did not take them.
    public static async Task<bool> TakeAsync(IWaypointMenu menu, AreaId destination, CancellationToken cancellationToken)
    {
        if (await menu.ChooseAsync(destination, cancellationToken))
            return true;
        await menu.CloseIfOpenAsync(cancellationToken);
        return false;
    }
    #endregion

    #region ISkillCaster
    // Selected on the right button by its hotkey; NoKey when the skill is bound to none.
    public static async Task<bool> SelectTeleportAsync(ISkillCaster caster, MainPlayer player, CancellationToken cancellationToken) =>
        await caster.SelectRightAsync(player, SkillId.Teleport, SkillSelectTiming.Travel, "a teleport", cancellationToken) == RightSkillSelection.Selected;
    #endregion

    #region ISkillHotkeys
    public static Task<int> BindAsync(ISkillHotkeys hotkeys, CancellationToken cancellationToken) =>
        hotkeys.EnsureBoundAsync([SkillId.FireBall, SkillId.Meteor, SkillId.Teleport], cancellationToken);
    #endregion
}

#region ITargetObserver
// Writes down which unit each click was for (an IGameInput that also implements this is told by the targeter).
public sealed class ClickLog(TextWriter output) : ITargetObserver
{
    public void Targeted(UnitType type, UnitId id) => output.WriteLine($"click on {type} {id}");

    #region ITellsPanel
    // A command that is a task of the panel's tree while it runs.
    public sealed record IdentifyAll : ITellsPanel
    {
        public string Doing => "identifying their finds";
    }
    #endregion

    #region ITimed
    // A command that says so in the log when it takes longer than its budget.
    public sealed record SellLoot : ITimed
    {
        public TimeSpan Budget => TimeSpan.FromSeconds(5);
    }
    #endregion

    #region IInTown
    // A command refused at once anywhere but in town.
    public sealed record RepairAll : IInTown;
    #endregion

    #region IOutOfTown
    // A command refused at once in town.
    public sealed record ClearTheArea : IOutOfTown;
    #endregion

    #region IProven
    // A command worth a picture when it starts and when it is over.
    public sealed record KillTheCountess : IProven
    {
        public string Moment => "the Countess";
    }
    #endregion

    #region ILeavesTidy
    // A command after which nothing is left on their cursor and no panel open, however it ended.
    public sealed record SortTheBag : ILeavesTidy;
    #endregion

    #region INeedsStash
    // A command run at the open stash: the stash is opened before it.
    public sealed record PutGemsAway : INeedsStash;
    #endregion

}
#endregion
