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
