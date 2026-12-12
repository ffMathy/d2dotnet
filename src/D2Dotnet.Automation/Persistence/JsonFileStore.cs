using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace D2Dotnet.Automation.Persistence;

/// <summary>
/// An <see cref="IPersistentStore"/> of JSON files, one per key (<c>&lt;FileStem&gt;.json</c> in the
/// <see cref="DataFolder"/>). Written through: each <see cref="Set{T}"/> writes a temporary file and moves it over the
/// old one, so a run stopped mid-write leaves the old value, never half a file. Thread-safe. The types are resolved
/// by the resolver it is given (a source-generated <c>JsonSerializerContext</c> keeps it trimming and AOT safe).
/// </summary>
public sealed class JsonFileStore : IPersistentStore
{
    private readonly DataFolder _folder;
    private readonly JsonSerializerOptions _options;
    private readonly Lock _lock = new();

    /// <summary>A store in <paramref name="folder"/> whose types <paramref name="resolver"/> knows.</summary>
    public JsonFileStore(DataFolder folder, IJsonTypeInfoResolver resolver)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(resolver);
        _folder = folder;
        _options = new JsonSerializerOptions { TypeInfoResolver = resolver, WriteIndented = true };
    }

    /// <inheritdoc/>
    public T? Get<T>(StoreKey key)
    {
        var file = _folder.PathOf(key, ".json");
        lock (_lock)
            return File.Exists(file) ? JsonSerializer.Deserialize(File.ReadAllText(file), TypeInfo<T>()) : default;
    }

    /// <inheritdoc/>
    public void Set<T>(StoreKey key, T value)
    {
        var file = _folder.PathOf(key, ".json");
        var json = JsonSerializer.Serialize(value, TypeInfo<T>());
        lock (_lock)
        {
            var temporary = file + ".tmp";
            DataFolder.WriteAllText(temporary, json);
            File.Move(temporary, file, overwrite: true);
        }
    }

    /// <inheritdoc/>
    public bool Remove(StoreKey key)
    {
        var file = _folder.PathOf(key, ".json");
        lock (_lock)
        {
            if (!File.Exists(file))
                return false;
            File.Delete(file);
            return true;
        }
    }

    private JsonTypeInfo<T> TypeInfo<T>() => (JsonTypeInfo<T>)_options.GetTypeInfo(typeof(T));
}
