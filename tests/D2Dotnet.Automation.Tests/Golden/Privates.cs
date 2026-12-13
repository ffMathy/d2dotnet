using System.Reflection;

namespace D2Dotnet.Automation.Tests.Golden;

/// <summary>The private members a test compares or calls, by name.</summary>
internal static class Privates
{
    /// <summary>A private field of <paramref name="of"/>, by name.</summary>
    public static FieldInfo Field(object of, string name) =>
        of.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
        ?? throw new MissingFieldException(of.GetType().Name, name);

    /// <summary>The value of a private or internal static field of <paramref name="type"/>, by name.</summary>
    public static T Field<T>(Type type, string name) =>
        (T)(type.GetField(name, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)
            ?? throw new MissingFieldException(type.Name, name)).GetValue(null)!;

    /// <summary>Calls a private or internal member of <paramref name="of"/> (a type for a static one) by name.</summary>
    public static T Call<T>(object of, string name, params object?[] args)
    {
        var type = of as Type ?? of.GetType();
        var flags = BindingFlags.NonPublic | BindingFlags.Public | (of is Type ? BindingFlags.Static : BindingFlags.Instance);
        var method = type.GetMethods(flags).Single(m => m.Name == name && m.GetParameters().Length == args.Length);
        try
        {
            return (T)method.Invoke(of is Type ? null : of, args)!;
        }
        catch (TargetInvocationException e) when (e.InnerException is { } inner)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(inner).Throw();
            throw;
        }
    }
}
