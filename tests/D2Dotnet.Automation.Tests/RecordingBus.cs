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
    /// A bus whose town commands go to the first of <paramref name="fakes"/> with the method the action had before it was a
    /// command (the fakes of the old roles keep recording as they did): <see cref="HealInTown"/> to
    /// <c>HealInTownAsync(int, CancellationToken)</c>, <see cref="TakePortalHome"/> to <c>TownPortalHomeAsync(string, ...)</c>,
    /// <see cref="TakePortalBack"/> to <c>TakePortalBackAsync(AreaId, ...)</c>, <see cref="VisitTown"/> to
    /// <c>VisitAsync(TownVisitProfile, ...)</c>. A command none of them takes fails the test.
    /// </summary>
    public static IMessageBus Over(params object[] fakes) => Of((command, cancellationToken) =>
    {
        var (name, argument) = command switch
        {
            HealInTown c => ("HealInTownAsync", (object)c.Below),
            TakePortalHome c => ("TownPortalHomeAsync", c.Why),
            TakePortalBack c => ("TakePortalBackAsync", c.Destination),
            VisitTown c => ("VisitAsync", c.Profile),
            _ => throw new InvalidOperationException($"No fake takes {command}."),
        };
        foreach (var fake in fakes)
            if (fake.GetType().GetMethod(name, [argument.GetType(), typeof(CancellationToken)]) is { } method)
                return method.Invoke(fake, [argument, cancellationToken]);
        throw new InvalidOperationException($"No fake has {name} for {command}.");
    });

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
