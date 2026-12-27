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
        // (As the real handlers do: an unforced activation is the one on the way, which tells nothing back; a touch is a use
        // where the objects' use has no touch of its own.)
        if (command is Automation.Navigation.ActivateWaypoint { Force: false })
            command = new Automation.Navigation.ActivateWaypointHere();
        if (command is Automation.Interaction.TouchObject touch && !fakes.Any(f => Find(Unlazy(f), "TouchObjectAsync", [touch.Object, touch.Until, CancellationToken.None]) is not null))
            command = new Automation.Interaction.UseObject(touch.Object, touch.Until);
        var name = Methods.TryGetValue(command.GetType().Name, out var known) ? known
            : throw new InvalidOperationException($"No fake takes {command}.");
        // (The way's words are the panel's, which the role's own method has no place for.)
        object?[] arguments = command is Automation.Navigation.GoTo go
            ? [go.Target, go.ArriveWithin, go.Until, cancellationToken]
            : [.. Values(command), cancellationToken];
        foreach (var fake in fakes.Select(Unlazy))
            if (Find(fake, name, arguments) is { } method)
                // (A fake's throw reaches the sender as itself, as a handler's would.)
                return method.Invoke(fake, BindingFlags.DoNotWrapExceptions, null, arguments, null);
        throw new InvalidOperationException($"No fake has {name} for {command}.");
    });

    // A fake made later than the bus (a Lazy, as the roles took it), taken when a command comes.
    private static object Unlazy(object fake) =>
        fake.GetType() is { IsGenericType: true } type && type.GetGenericTypeDefinition() == typeof(Lazy<>)
            ? type.GetProperty(nameof(Lazy<object>.Value))!.GetValue(fake)! : fake;

    // The fake's method of that name that takes these arguments, the token last: its own or one of its interfaces'. (Two of one
    // name and length, the fight of a monster and of a boss, told apart by what they take.)
    private static MethodInfo? Find(object fake, string name, object?[] arguments) =>
        fake.GetType().GetMethods().Concat(fake.GetType().GetInterfaces().SelectMany(i => i.GetMethods()))
            .FirstOrDefault(m => m.Name == name && m.GetParameters() is var parameters && parameters.Length == arguments.Length
                                 && parameters[^1].ParameterType == typeof(CancellationToken)
                                 && parameters.Zip(arguments).All(p => p.Second is null ? !p.First.ParameterType.IsValueType || Nullable.GetUnderlyingType(p.First.ParameterType) is not null
                                     : p.First.ParameterType.IsInstanceOfType(p.Second)));

    /// <summary>Each command's method before it was a command, by the command's name.</summary>
    public static IReadOnlyDictionary<string, string> Methods { get; } = new Dictionary<string, string>
    {
        ["HealInTown"] = "HealInTownAsync",
        ["TakePortalHome"] = "TownPortalHomeAsync",
        ["TakePortalBack"] = "TakePortalBackAsync",
        ["VisitTown"] = "VisitAsync",
        ["MakeRoom"] = "MakeRoomForAsync",
        ["ParkInStash"] = "ParkForAsync",
        ["CarryBestCharms"] = "CarryBestCharmsAsync",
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
        ["FightMonster"] = "FightAsync",
        ["ClearAround"] = "FightNearbyAsync",
        ["FightBoss"] = "FightAsync",
        ["KillBoss"] = "KillBossAsync",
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
                    // (A fake's task with no answer: awaited, and the answer is the type's default.)
                    if (answer is Task plain)
                        return typeof(Proxy).GetMethod(nameof(AfterAsync), BindingFlags.NonPublic | BindingFlags.Static)!.MakeGenericMethod(type)
                            .Invoke(null, [plain]);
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

        private static async Task<T?> AfterAsync<T>(Task task)
        {
            await task.ConfigureAwait(false);
            return default;
        }
    }
}
