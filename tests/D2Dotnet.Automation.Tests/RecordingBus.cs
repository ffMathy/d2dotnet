using System.Reflection;
using D2Dotnet.Automation.Town;
using Wolverine;

namespace D2Dotnet.Automation.Tests;

/// <summary>
/// Wolverine's <see cref="IMessageBus"/> for a test that fakes what a command does: each command sent (InvokeAsync) is
/// handed to the test, in order with whatever else its fakes record, and its answer is the test's. Every other member
/// answers nothing. (Wolverine's own TestMessageContext keeps its own list, apart from the fakes' calls.)
/// </summary>
internal static class RecordingBus
{
    /// <summary>A bus whose commands go to <paramref name="handle"/>; what it gives is the answer of an InvokeAsync&lt;T&gt;.</summary>
    public static IMessageBus Of(Func<object, object?> handle) => Of((command, _) => handle(command));

    /// <summary>A bus whose commands go to <paramref name="handle"/> with the token they were sent with.</summary>
    public static IMessageBus Of(Func<object, CancellationToken, object?> handle)
    {
        var bus = DispatchProxy.Create<IMessageBus, Proxy>();
        ((Proxy)(object)bus).Handle = handle;
        return bus;
    }

    /// <summary>A bus whose commands go to <paramref name="handle"/>, none with an answer.</summary>
    public static IMessageBus Of(Action<object> handle) => Of(command =>
    {
        handle(command);
        return null;
    });

    /// <summary>
    /// A bus whose commands go to the first of <paramref name="fakes"/> with the method the action had before it was a
    /// command (the fakes of the old roles keep recording as they did): the method named in <see cref="Methods"/>, given the
    /// command's values in their order and the token (<see cref="HealInTown"/> to <c>HealInTownAsync(int, CancellationToken)</c>,
    /// <see cref="Automation.Interaction.TalkTo"/> to <c>TalkToAsync(MonsterId, int, CancellationToken)</c>...), found among the
    /// fake's own methods and those of the interfaces it implements. A command none of them takes fails the test.
    /// </summary>
    public static IMessageBus Over(params object[] fakes) => Of((command, cancellationToken) =>
    {
        var name = Methods.TryGetValue(command.GetType().Name, out var known) ? known
            : throw new InvalidOperationException($"No fake takes {command}.");
        object?[] arguments = [.. Values(command), cancellationToken];
        foreach (var fake in fakes)
            foreach (var method in fake.GetType().GetMethods().Concat(fake.GetType().GetInterfaces().SelectMany(i => i.GetMethods())))
                if (method.Name == name && method.GetParameters().Length == arguments.Length
                    && method.GetParameters()[^1].ParameterType == typeof(CancellationToken))
                    return method.Invoke(fake, arguments);
        throw new InvalidOperationException($"No fake has {name} for {command}.");
    });

    /// <summary>Each command's method before it was a command, by the command's name.</summary>
    public static IReadOnlyDictionary<string, string> Methods { get; } = new Dictionary<string, string>
    {
        ["HealInTown"] = "HealInTownAsync",
        ["TakePortalHome"] = "TownPortalHomeAsync",
        ["TakePortalBack"] = "TakePortalBackAsync",
        ["VisitTown"] = "VisitAsync",
        ["MakeRoom"] = "MakeRoomForAsync",
        ["TalkTo"] = "TalkToAsync",
        ["UseObject"] = "UseObjectAsync",
        ["TouchObject"] = "TouchObjectAsync",
        ["StrikeObject"] = "StrikeObjectAsync",
        ["PickUpNearby"] = "PickUpNearbyAsync",
        ["RecoverQuestItems"] = "RecoverQuestItemsAsync",
        ["UseNearbyObjects"] = "UseNearbyObjectsAsync",
        ["WalkTo"] = "WalkToAsync",
        ["TravelTo"] = "TravelToAsync",
        ["GoTo"] = "GoToAsync",
        ["ActivateWaypoint"] = "ActivateWaypointAsync",
        ["ActivateWaypointHere"] = "ActivateWaypointHereAsync",
        ["ExploreLevel"] = "ExploreAsync",
    };

    // A record's values in the order of its primary constructor (the one whose parameters are all its properties).
    private static IEnumerable<object?> Values(object command)
    {
        var type = command.GetType();
        var constructor = type.GetConstructors().OrderByDescending(c => c.GetParameters().Length)
            .First(c => c.GetParameters().All(p => type.GetProperty(p.Name!) is not null));
        return constructor.GetParameters().Select(p => type.GetProperty(p.Name!)!.GetValue(command));
    }

    /// <summary>The proxy: InvokeAsync calls the test; the rest answer nothing.</summary>
    public class Proxy : DispatchProxy
    {
        /// <summary>The test's handling of a command.</summary>
        public Func<object, CancellationToken, object?> Handle { get; set; } = (_, _) => null;

        /// <inheritdoc/>
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            ArgumentNullException.ThrowIfNull(targetMethod);
            var returns = targetMethod.ReturnType;
            if (targetMethod.Name == "InvokeAsync" && args is [{ } command, ..])
            {
                var answer = Handle(command, args.OfType<CancellationToken>().FirstOrDefault());
                // (A fake's own task, awaited by the sender as the handler's would be.)
                if (answer is Task task && returns.IsInstanceOfType(task))
                    return task;
                if (answer is Task done && returns == typeof(Task))
                    return done;
                if (returns == typeof(Task))
                    return Task.CompletedTask;
                if (returns.IsGenericType && returns.GetGenericTypeDefinition() == typeof(Task<>))
                {
                    var type = returns.GetGenericArguments()[0];
                    return typeof(Task).GetMethod(nameof(Task.FromResult))!.MakeGenericMethod(type)
                        .Invoke(null, [answer ?? (type.IsValueType ? Activator.CreateInstance(type) : null)]);
                }
            }

            if (returns == typeof(Task))
                return Task.CompletedTask;
            if (returns == typeof(ValueTask))
                return ValueTask.CompletedTask;
            return returns.IsValueType && returns != typeof(void) ? Activator.CreateInstance(returns) : null;
        }
    }
}
