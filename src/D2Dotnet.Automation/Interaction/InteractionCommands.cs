using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Interaction;

// Stage 4 of the commands (.claude/rules/actions-as-commands.md): her interactions with the world as commands. The roles
// that do them (INpcTalk, IObjectUse, IQuestLoot, INearbyObjects) are what the handlers take, so a role a user registers
// still does the work; the panel's task is the role's own ("talking to Akara"), so no ITellsPanel here. Until the
// routines go (stage 6), the talk and the use run the role's routine in the sender's run, so their marks nest as they did.

/// <summary>A talk with an NPC, his speech sat through: true when his dialog opened.</summary>
/// <param name="Npc">Whom to talk to.</param>
/// <param name="Speech">The seconds of speech sat through.</param>
public sealed record TalkTo(MonsterId Npc, int Speech = 2);

/// <summary>An object used (a chest, a lever, a portal, the stash): true when it was, or <paramref name="Until"/> came.</summary>
/// <param name="Object">The object's kind.</param>
/// <param name="Until">What using it brings; null: the click is enough.</param>
/// <param name="Only">That one object; null: the nearest of its kind.</param>
public sealed record UseObject(ObjectId Object, Func<bool>? Until = null, UnitId? Only = null);

/// <summary>An object touched until <paramref name="Until"/> holds (a seal, a stone): true when it did.</summary>
/// <param name="Object">The object's kind.</param>
/// <param name="Until">What touching it brings.</param>
public sealed record TouchObject(ObjectId Object, Func<bool> Until);

/// <summary>An object struck with the weapon in hand until <paramref name="Done"/> holds (the Hellforge): true when it did.</summary>
/// <param name="Object">The object's kind.</param>
/// <param name="Done">What striking it brings.</param>
/// <param name="MostStrikes">The most strikes tried.</param>
public sealed record StrikeObject(ObjectId Object, Func<bool> Done, int MostStrikes = 8);

/// <summary>What lies about within <paramref name="Range"/> of her and is worth it picked up.</summary>
/// <param name="Range">How far round her.</param>
public sealed record PickUpNearby(int Range = 15);

/// <summary>The quest items left lying about (in town, by the stash or the cube) picked up again.</summary>
public sealed record RecoverQuestItems;

/// <summary>The shrines, chests and other objects worth it near her used.</summary>
/// <param name="ShrinesOnly">Only the shrines.</param>
public sealed record UseNearbyObjects(bool ShrinesOnly = false);

/// <summary>The interactions, each by the role that does it.</summary>
public static class InteractionHandler
{
    /// <summary>Talks.</summary>
    /// <param name="command">The command.</param>
    /// <param name="npcs">The talks.</param>
    /// <param name="runner">The one runner: the talk's routine runs in the sender's run.</param>
    /// <param name="cancellationToken">The host's token.</param>
    public static async Task<bool> Handle(TalkTo command, INpcTalk npcs, RoutineRunner runner, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(runner);
        var talked = new StrongBox<bool>();
        await runner.Scope.PullAsync(NpcTalks.To(npcs, command.Npc, talked, command.Speech), cancellationToken).ConfigureAwait(false);
        return talked.Value;
    }

    /// <summary>Uses it.</summary>
    /// <param name="command">The command.</param>
    /// <param name="objects">The objects' use.</param>
    /// <param name="runner">The one runner: the use's routine runs in the sender's run.</param>
    /// <param name="cancellationToken">The host's token.</param>
    public static async Task<bool> Handle(UseObject command, IObjectUse objects, RoutineRunner runner, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(runner);
        var used = new StrongBox<bool>();
        await runner.Scope.PullAsync(ObjectUses.Use(objects, command.Object, used, command.Until, command.Only), cancellationToken).ConfigureAwait(false);
        return used.Value;
    }

    /// <summary>Touches it: clicked once and waited on, where the objects' use can (<see cref="IObjectTouch"/>), else used as usual.</summary>
    /// <param name="command">The command.</param>
    /// <param name="objects">The objects' use.</param>
    /// <param name="cancellationToken">The host's token.</param>
    public static Task<bool> Handle(TouchObject command, IObjectUse objects, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(objects);
        return objects is IObjectTouch touch
            ? touch.TouchObjectAsync(command.Object, command.Until, cancellationToken)
            : objects.UseObjectAsync(command.Object, command.Until, cancellationToken: cancellationToken);
    }

    /// <summary>Strikes it.</summary>
    /// <param name="command">The command.</param>
    /// <param name="objects">The objects' use.</param>
    /// <param name="cancellationToken">The host's token.</param>
    public static Task<bool> Handle(StrikeObject command, IObjectUse objects, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(objects);
        return objects.StrikeObjectAsync(command.Object, command.Done, command.MostStrikes, cancellationToken);
    }

    /// <summary>Picks up.</summary>
    /// <param name="command">The command.</param>
    /// <param name="loot">The pick-up.</param>
    /// <param name="cancellationToken">The host's token.</param>
    public static Task Handle(PickUpNearby command, IQuestLoot loot, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(loot);
        return loot.PickUpNearbyAsync(command.Range, cancellationToken);
    }

    /// <summary>Recovers them.</summary>
    /// <param name="command">The command.</param>
    /// <param name="loot">The pick-up.</param>
    /// <param name="cancellationToken">The host's token.</param>
    public static Task Handle(RecoverQuestItems command, LootCollector loot, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(loot);
        return loot.RecoverQuestItemsAsync(cancellationToken);
    }

    /// <summary>Uses them.</summary>
    /// <param name="command">The command.</param>
    /// <param name="objects">The nearby objects' use.</param>
    /// <param name="cancellationToken">The host's token.</param>
    public static Task Handle(UseNearbyObjects command, INearbyObjects objects, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(objects);
        return objects.UseNearbyObjectsAsync(command.ShrinesOnly, cancellationToken);
    }
}
