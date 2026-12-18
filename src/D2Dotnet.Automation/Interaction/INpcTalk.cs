using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Interaction;

// Stage 69 (step 15) of the architecture's migration: the NpcInteractor's talk to an NPC, as the quests ask it. A role of its own so the quests' tests fake it (convention (d), as
// IRoomMaker and ICarriedItems at steps 13 and 14): the quests took it from the SampleBot's bot through ILegacyQuestSteps.

/// <summary>An NPC walked up to and talked to.</summary>
/// <remarks>
/// Default <see cref="NpcInteractor"/>. Register one of your own before <c>AddD2Automation</c>, and every consumer
/// takes it.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/InteractionRoles.cs" region="INpcTalk"/></example>
public interface INpcTalk
{
    /// <summary>Walks up to <paramref name="npc"/> and talks to them, sitting through <paramref name="speech"/> seconds of speech; false when no dialog opened.</summary>
    Task<bool> TalkToAsync(MonsterId npc, int speech = 2, CancellationToken cancellationToken = default);
}

/// <summary>An <see cref="INpcTalk"/> whose talk is a routine (.claude/rules/flow-and-interrupts.md).</summary>
/// <remarks>
/// <see cref="INpcTalk"/> shipped, so the routine is this interface's (the <see cref="NpcInteractor"/> is one). A quest
/// nests it through <see cref="NpcTalks.To"/>, so "talking to Akara", the walk up and "listening to Akara" show under it.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/InteractionRoles.cs" region="INpcTalkSteps"/></example>
public interface INpcTalkSteps : INpcTalk
{
    /// <summary><see cref="INpcTalk.TalkToAsync"/> as a routine: whether a dialog opened put in <paramref name="talked"/>.</summary>
    /// <param name="npc">Whom to talk to.</param>
    /// <param name="talked">Whether the dialog opened (or their speech began, for a long one).</param>
    /// <param name="speech">The seconds of speech sat through.</param>
    Routine TalkTo(MonsterId npc, StrongBox<bool> talked, int speech = 2);
}

/// <summary>Talks to NPCs as routines, of any <see cref="INpcTalk"/>.</summary>
public static class NpcTalks
{
    /// <summary>A talk to <paramref name="npc"/>: <paramref name="talk"/>'s routine, or one step that awaits its task.</summary>
    /// <param name="talk">Who talks.</param>
    /// <param name="npc">Whom to talk to.</param>
    /// <param name="talked">Whether the dialog opened.</param>
    /// <param name="speech">The seconds of speech sat through.</param>
    public static Routine To(INpcTalk talk, MonsterId npc, StrongBox<bool> talked, int speech = 2)
    {
        ArgumentNullException.ThrowIfNull(talk);
        ArgumentNullException.ThrowIfNull(talked);
        return talk is INpcTalkSteps steps
            ? steps.TalkTo(npc, talked, speech)
            : Routines.Do($"talking to {npc}", async cancellationToken => talked.Value = await talk.TalkToAsync(npc, speech, cancellationToken).ConfigureAwait(false));
    }
}
