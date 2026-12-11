namespace D2Dotnet.Automation.Migration;

// A migration seam (docs/architecture.md, section 12.1): the new-game path (Session.GameSessionManager) moved at stage 26,
// before the dialogs (Bot.CloseDialog, stage 33), the loading screen's wait (Bot.WaitWhileLoading, stage 32) and the
// screenshots (Bot.Screenshot, stage 68). The SampleBot's Bot implements it; it goes when the last of these moves.

/// <summary>What the new-game path still borrows from the SampleBot's bot.</summary>
public interface ILegacySession
{
    /// <summary>Closes an NPC dialog and anything it opened (a speech, a shop) with Esc.</summary>
    void CloseDialog();

    /// <summary>Waits for the loading screen between areas to go.</summary>
    void WaitWhileLoading();

    /// <summary>A screenshot named for <paramref name="reason"/>.</summary>
    void Screenshot(string reason);
}
