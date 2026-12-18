using System.CodeDom.Compiler;
using System.Collections;
using System.Collections.Frozen;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using D2Dotnet.Memory;
using Xunit.Abstractions;

namespace D2Dotnet.Automation.Tests.Architecture;

/// <summary>
/// Explicit lifetimes, no mutable statics (.claude/rules/architecture.md and section 8): every piece of state is a
/// process singleton, character state, game-scoped or local to one call, never a static. An offence is a static field
/// that is not readonly (a static auto-property with a setter, a static field-like event, a cache), or a static
/// readonly field of a mutable collection type (an array, a list, a dictionary, a set...; the immutable and frozen
/// collections and the read-only wrappers are fine). A static readonly field declared as a read-only interface
/// (IReadOnlyDictionary, IReadOnlyList, IEnumerable...) says nothing of what is behind it, so its value is read too, and
/// a plain dictionary, list, set or array there is an offence. Constants, compiler-made fields (lambda caches, state machines) and the code of source
/// generators are left out. Read over the compiled assemblies, which are all beside the SampleBot's tests: the facts
/// library, each assembly of the automation and the SampleBot. Enforcing from stage 69, with two exemptions,
/// each for a reason: a [ThreadStatic] field (the state of one call on one thread, set and put back around that call:
/// the clock's "inside a beat" marks and the map generator's per-generation context, pool and tables), and the static
/// readonly arrays of the map generator's line-for-line port of libd2 (D2Dotnet.Maps.Engine: the C original's constant
/// tables, read by index and by pointer; nothing writes them).
/// </summary>
public sealed class NoMutableStaticsTests(ITestOutputHelper output)
{
    private const bool Enforcing = true;

    private static readonly string[] AutomationAssemblies =
        ["D2Dotnet.Automation", "D2Dotnet.Automation.Windows", "D2Dotnet.Extensions.DependencyInjection", "D2Dotnet.Overlay", "D2Dotnet.Tools"];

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
            yield return Assembly.Load(name);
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

    // The declared type of a read-only interface is fine whatever is behind it: only the value tells.
    [Fact]
    public void A_mutable_collection_behind_a_read_only_interface_is_an_offence()
    {
        var found = Offences(typeof(ValueProbe)).ToList();
        Assert.Contains(found, o => o.Contains("ValueProbe.PlainDictionary (", StringComparison.Ordinal));
        Assert.Contains(found, o => o.Contains("ValueProbe.PlainProperty (property)", StringComparison.Ordinal));
        Assert.Contains(found, o => o.Contains("ValueProbe.PlainList (", StringComparison.Ordinal));
        Assert.Contains(found, o => o.Contains("ValueProbe.PlainSet (", StringComparison.Ordinal));
        Assert.Contains(found, o => o.Contains("ValueProbe.PlainArray (", StringComparison.Ordinal));
        Assert.Equal(5, found.Count);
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

    private static class ValueProbe
    {
        public static readonly IReadOnlyDictionary<int, int> PlainDictionary = new Dictionary<int, int> { [1] = 1 };
        public static IReadOnlyDictionary<int, int> PlainProperty { get; } = new Dictionary<int, int> { [1] = 1 };
        public static readonly IReadOnlyList<int> PlainList = new List<int> { 1 };
        public static readonly IReadOnlySet<int> PlainSet = new HashSet<int> { 1 };
        public static readonly IEnumerable<int> PlainArray = new[] { 1 };

        public static readonly IReadOnlyDictionary<int, int> Frozen = new Dictionary<int, int> { [1] = 1 }.ToFrozenDictionary();
        public static readonly IReadOnlySet<int> FrozenSet = new[] { 1 }.ToFrozenSet();
        public static readonly IReadOnlyList<int> Wrapped = new List<int> { 1 }.AsReadOnly();
        public static readonly IReadOnlyList<int> Expression = [1, 2];
        public static readonly IReadOnlyCollection<int> SingleExpression = [1];
        public static readonly IReadOnlyList<int> EmptyExpression = [];
        public static readonly IReadOnlyList<int>? Nothing = null;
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
            else if (IsMutableCollection(field.FieldType))
            {
                if (!IsPortedTable(type, field.FieldType))
                    yield return $"{where}: a static readonly mutable collection";
            }
            else if (MutableValue(type, field) is { } value && !IsPortedTable(type, value))
                yield return $"{where}: a mutable collection behind a read-only interface ({TypeName(value)})";
        }
    }

    // The type of the mutable collection a field declared as a read-only interface holds; null when it holds none. An open
    // generic type has no field to read. An empty array (what an empty collection expression makes) has nothing to change.
    private static Type? MutableValue(Type type, FieldInfo field)
    {
        if (type.ContainsGenericParameters || !IsReadOnlyInterface(field.FieldType))
            return null;
        return field.GetValue(null) is { } value and not Array { Length: 0 } && IsMutableCollection(value.GetType()) ? value.GetType() : null;
    }

    private static bool IsReadOnlyInterface(Type type) =>
        type == typeof(IEnumerable)
        || (type.IsGenericType && type.GetGenericTypeDefinition() is var definition
            && (definition == typeof(IReadOnlyDictionary<,>) || definition == typeof(IReadOnlyList<>)
                || definition == typeof(IReadOnlySet<>) || definition == typeof(IReadOnlyCollection<>)
                || definition == typeof(IEnumerable<>)));

    // Compiler-made types (closures, state machines, <PrivateImplementationDetails>) and source generators' types
    // (Regex, LoggerMessage, JsonSerializerContext, LibraryImport) hold no state of ours; nor does the bus's generator, which
    // marks its types only by their namespace (JasperFx.Generated: the event models it found, filled once).
    private static bool IsGenerated(Type type)
    {
        if (type.Namespace == "JasperFx.Generated")
            return true;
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
    private static bool IsPortedTable(Type type, Type collection) =>
        collection.IsArray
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
        // The compiler's read-only lists behind a collection expression: they implement ICollection<T> and throw on a change.
        if (type.Name.StartsWith("<>z__ReadOnly", StringComparison.Ordinal))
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
