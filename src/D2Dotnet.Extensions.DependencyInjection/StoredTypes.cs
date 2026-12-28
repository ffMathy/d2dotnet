using System.Text.Json.Serialization;

namespace D2Dotnet.Extensions.DependencyInjection;

/// <summary>The types kept in the persistent store: one kept anew is added here, or the store does not know how to write it.</summary>
[JsonSerializable(typeof(bool))]
[JsonSerializable(typeof(bool?))]
[JsonSerializable(typeof(long?))]
[JsonSerializable(typeof(Dictionary<string, int>))]
internal sealed partial class StoredTypes : JsonSerializerContext;
