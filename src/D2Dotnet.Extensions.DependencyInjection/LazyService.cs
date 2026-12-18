using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.DependencyInjection;

namespace D2Dotnet.Extensions.DependencyInjection;

/// <summary>
/// A <see cref="Lazy{T}"/> of a registered service, resolved from the provider the first time its value is asked for
/// (stage 69 of the architecture's migration: a construction cycle between two roles is closed with it, never with a seam).
/// </summary>
/// <typeparam name="T">The service.</typeparam>
// (Lazy<T> asks for T's public parameterless constructor for its own default factory, which this one never uses; the
// annotation passes the requirement on, as the trimmer asks.)
internal sealed class LazyService<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)] T>(IServiceProvider services) : Lazy<T>(services.GetRequiredService<T>)
    where T : notnull;
