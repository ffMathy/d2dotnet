using System.CodeDom.Compiler;
using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using D2Dotnet.Memory;
using Xunit.Abstractions;

namespace D2Dotnet.Automation.Tests.Architecture;

/// <summary>
/// Explicit lifetimes, no mutable statics (docs/architecture.md, principle 10 and section 8): every piece of state is a
/// process singleton, character state, game-scoped or local to one call, never a static. An offence is a static field
/// that is not readonly (a static auto-property with a setter, a static field-like event, a cache), or a static
/// readonly field of a mutable collection type (an array, a list, a dictionary, a set...; the immutable and frozen
/// collections and the read-only wrappers are fine). Constants, compiler-made fields (lambda caches, state machines) and the code of source
/// generators are left out. Read over the compiled assemblies: the facts library, the SampleBot (where the automation
/// code is until it moves) and each automation assembly once it exists. Enforcing from stage 69, with two exemptions,
/// each for a reason: a [ThreadStatic] field (the state of one call on one thread, set and put back around that call:
/// the clock's "inside a beat" marks and the map generator's per-generation context, pool and tables), and the static
/// readonly arrays of the map generator's line-for-line port of libd2 (D2Dotnet.Maps.Engine: the C original's constant
/// tables, read by index and by pointer; nothing writes them).
/// </summary>
public sealed class NoMutableStaticsTests(ITestOutputHelper output)
{
    private const bool Enforcing = true;

    // The automation assemblies, from stage 7 on; read when they are beside the tests.
    private static readonly string[] AutomationAssemblies =
        ["D2Dotnet.Automation", "D2Dotnet.Automation.Windows", "D2Dotnet.Extensions.DependencyInjection", "D2Dotnet.Overlay"];

    private static readonly Regex BackingField = new(@"^<(.+)>k__BackingField$");

    [Fact]
    public void No_static_field_is_mutable_state()
    {
        var offences = new List<string>();
        var counts = new List<string>();
        foreach (var assembly in Assemblies())
        {
            var found = Offences(assembly).OrderBy(o => o, StringComparer.Ordinal).ToList();
            counts.Add($"{found.Count} in {assembly.GetName().Name}");
            offences.AddRange(found.Select(o => $"{assembly.GetName().Name}: {o}"));
        }

        ArchitectureRule.Report(output, nameof(NoMutableStaticsTests), Enforcing, string.Join(", ", counts), offences);
    }

    private static IEnumerable<Assembly> Assemblies()
    {
        yield return typeof(GameReader).Assembly;
        yield return typeof(GoalHost).Assembly;
        foreach (var name in AutomationAssemblies)
        {
            if (File.Exists(Path.Combine(AppContext.BaseDirectory, name + ".dll")))
                yield return Assembly.Load(name);
        }
    }

    // A static field-like event is mutable state (its subscriber list); its backing field has the event's own name and
    // is compiler-made, so it is told apart from the compiler's other fields by the event of that name.
    [Fact]
    public void A_static_event_and_a_static_auto_property_are_offences()
    {
        var found = Offences(typeof(Probe)).ToList();
        Assert.Contains(found, o => o.Contains("Probe.Changed (event)", StringComparison.Ordinal));
        Assert.Contains(found, o => o.Contains("Probe.Count (property)", StringComparison.Ordinal));
        Assert.Equal(2, found.Count);
    }

    private static class Probe
    {
#pragma warning disable CS0067 // never raised: only its field is read
        public static event Action? Changed;
#pragma warning restore CS0067
        public static int Count { get; set; }
        public static readonly int Fixed = 1;
        public static Func<int> Lambda => () => Fixed;
    }

    private static IEnumerable<string> Offences(Assembly assembly)
    {
        Type[] types;
        try
        {
            types = assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException e)
        {
            types = e.Types.Where(t => t is not null).ToArray()!;
        }

        return types.Where(t => !IsGenerated(t)).SelectMany(Offences);
    }

    private static IEnumerable<string> Offences(Type type)
    {
        const BindingFlags flags = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        foreach (var field in type.GetFields(flags))
        {
            if (field.IsLiteral)
                continue;
            var name = field.Name;
            var backing = BackingField.Match(name);
            if (backing.Success)
                name = backing.Groups[1].Value + " (property)";
            else if (type.GetEvent(field.Name, flags) is not null)
                name += " (event)";
            else if (field.IsDefined(typeof(CompilerGeneratedAttribute), false))
                continue;

            if (field.IsDefined(typeof(ThreadStaticAttribute), false))
                continue;
            var where = $"{TypeName(type)}.{name} ({TypeName(field.FieldType)})";
            if (!field.IsInitOnly)
                yield return $"{where}: static and not readonly";
            else if (IsMutableCollection(field.FieldType) && !IsPortedTable(type, field))
                yield return $"{where}: a static readonly mutable collection";
        }
    }

    // Compiler-made types (closures, state machines, <PrivateImplementationDetails>) and source generators' types
    // (Regex, LoggerMessage, JsonSerializerContext, LibraryImport) hold no state of ours.
    private static bool IsGenerated(Type type)
    {
        for (var t = type; t is not null; t = t.DeclaringType)
        {
            if (t.IsDefined(typeof(CompilerGeneratedAttribute), false) || t.IsDefined(typeof(GeneratedCodeAttribute), false))
                return true;
            if (t.Name.StartsWith('<'))
                return true;
        }

        return false;
    }

    // A constant table of the map generator's port of libd2 (see the summary).
    private static bool IsPortedTable(Type type, FieldInfo field) =>
        field.FieldType.IsArray
        && (type.Namespace ?? "").StartsWith("D2Dotnet.Maps.Engine", StringComparison.Ordinal);

    private static bool IsMutableCollection(Type type)
    {
        if (type.IsArray)
            return true;
        if (type == typeof(string))
            return false;
        var ns = type.Namespace ?? "";
        if (ns.StartsWith("System.Collections.Immutable", StringComparison.Ordinal)
            || ns.StartsWith("System.Collections.Frozen", StringComparison.Ordinal))
            return false;
        var definition = type.IsGenericType ? type.GetGenericTypeDefinition() : type;
        if (definition == typeof(System.Collections.ObjectModel.ReadOnlyCollection<>)
            || definition == typeof(System.Collections.ObjectModel.ReadOnlyDictionary<,>)
            || definition == typeof(System.Collections.ObjectModel.ReadOnlySet<>))
            return false;
        if (definition == typeof(ConditionalWeakTable<,>))
            return true;
        var interfaces = type.IsInterface ? type.GetInterfaces().Append(type) : type.GetInterfaces();
        return interfaces.Any(i => i == typeof(ICollection) || i == typeof(IDictionary)
                                   || (i.IsGenericType && i.GetGenericTypeDefinition() == typeof(ICollection<>)));
    }

    private static string TypeName(Type type)
    {
        if (type.IsArray)
            return TypeName(type.GetElementType()!) + "[]";
        var name = type.DeclaringType is { } outer && !type.IsGenericParameter ? TypeName(outer) + "." + type.Name : type.Name;
        if (!type.IsGenericType)
            return name;
        var tick = name.IndexOf('`');
        if (tick >= 0)
            name = name[..tick];
        var args = type.IsGenericTypeDefinition ? "" : string.Join(", ", type.GetGenericArguments().Select(TypeName));
        return $"{name}<{args}>";
    }
}
