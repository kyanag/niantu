using System.Text.Json;

namespace Niantu.Core;

/// <summary>
/// The whole mutable game state: entities, components and global resources.
/// Systems may only mutate state through this object, which keeps snapshots complete.
/// </summary>
public sealed class World
{
    private readonly ComponentCatalog _catalog;
    private readonly Dictionary<Type, IComponentStore> _byType = new();
    private readonly Dictionary<string, IComponentStore> _byName = new(StringComparer.Ordinal);

    // Index 0 is unused so entity ids start at 1.
    private readonly List<int> _generations = new() { 0 };
    private readonly List<bool> _alive = new() { false };
    private readonly SortedSet<int> _freeIds = new();

    private readonly Dictionary<string, object?> _resources = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Type> _resourceTypes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, IResourceCodec> _resourceCodecs = new(StringComparer.Ordinal);
    private readonly List<ResourceSchema> _resourceSchemas = new();

    public World(ComponentCatalog catalog)
    {
        _catalog = catalog;
        foreach (var schema in catalog.Components)
        {
            var store = schema.CreateStore();
            _byType.Add(schema.ClrType, store);
            _byName.Add(schema.Name, store);
        }
    }

    public ComponentCatalog Catalog => _catalog;
    public IReadOnlyList<ResourceSchema> ResourceSchemas => _resourceSchemas;

    public int EntityCount
    {
        get
        {
            var count = 0;
            for (var id = 1; id < _alive.Count; id++)
            {
                if (_alive[id]) count++;
            }
            return count;
        }
    }

    public Entity Create()
    {
        if (_freeIds.Count > 0)
        {
            var reused = _freeIds.Min;
            _freeIds.Remove(reused);
            _alive[reused] = true;
            return new Entity(reused, _generations[reused]);
        }

        var id = _generations.Count;
        _generations.Add(1);
        _alive.Add(true);
        return new Entity(id, 1);
    }

    public bool IsAlive(Entity entity) =>
        entity.Id > 0 &&
        entity.Id < _alive.Count &&
        _alive[entity.Id] &&
        _generations[entity.Id] == entity.Generation;

    public void Destroy(Entity entity)
    {
        var id = RequireAlive(entity);
        foreach (var store in _byType.Values)
        {
            store.Remove(id);
        }

        _alive[id] = false;
        _generations[id]++;
        _freeIds.Add(id);
    }

    public void Set<T>(Entity entity, T value) where T : struct =>
        Store<T>().Set(RequireAlive(entity), value);

    public T Get<T>(Entity entity) where T : struct =>
        Store<T>().Get(RequireAlive(entity));

    public bool TryGet<T>(Entity entity, out T value) where T : struct
    {
        if (!IsAlive(entity))
        {
            value = default;
            return false;
        }
        return Store<T>().TryGet(entity.Id, out value);
    }

    public bool Has<T>(Entity entity) where T : struct =>
        IsAlive(entity) && Store<T>().Has(entity.Id);

    public bool Remove<T>(Entity entity) where T : struct =>
        IsAlive(entity) && Store<T>().Remove(entity.Id);

    public IEnumerable<Entity> Query<T>() where T : struct
    {
        var store = Store<T>();
        for (var id = 1; id < _alive.Count; id++)
        {
            if (_alive[id] && store.Has(id))
            {
                yield return new Entity(id, _generations[id]);
            }
        }
    }

    public Entity FindByName(string name)
    {
        var names = Store<Name>();
        for (var id = 1; id < _alive.Count; id++)
        {
            if (_alive[id] && names.Has(id) && names.Get(id).Value == name)
            {
                return new Entity(id, _generations[id]);
            }
        }
        return Entity.None;
    }

    public string? TryGetNameById(int id)
    {
        var names = Store<Name>();
        return id > 0 && id < _alive.Count && _alive[id] && names.Has(id)
            ? names.Get(id).Value
            : null;
    }

    public bool HasComponent(Entity entity, string componentName)
    {
        var store = GetStoreByName(componentName);
        return store.Has(RequireAlive(entity));
    }

    public object? GetField(Entity entity, string componentName, string fieldName)
    {
        var id = RequireAlive(entity);
        var store = GetStoreByName(componentName);
        if (!store.Has(id))
        {
            throw new GameQueryException(
                $"entity '{DisplayName(entity)}' has no component '{componentName}'");
        }

        if (!store.TryGetField(id, fieldName, out var value))
        {
            var schema = _catalog.FindByName(componentName);
            var known = schema is null ? "" : string.Join(", ", schema.Fields.Select(f => f.Name));
            throw new GameQueryException(
                $"component '{componentName}' has no field '{fieldName}'; known fields: {known}");
        }

        return value;
    }

    public object? GetPathValue(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            throw new GameQueryException("empty query path; expected entity.Component.field or a resource name");

        var parts = path.Split('.');
        if (parts.Length == 1)
        {
            var name = parts[0].Trim();
            if (name.Length == 0)
                throw new GameQueryException("empty query path; expected entity.Component.field or a resource name");

            if (!_resources.TryGetValue(name, out var value))
                throw new GameQueryException(
                    $"no resource named '{name}'; known resources: {KnownResourceNames()}");

            if (value is not null && !IsQueryScalar(value.GetType()))
                throw new GameQueryException(
                    $"resource '{name}' has complex type '{value.GetType().Name}'; " +
                    "query supports scalar resources only (use snapshot for full state)");

            return value;
        }

        if (parts.Length != 3 || parts.Any(string.IsNullOrWhiteSpace))
            throw new GameQueryException(
                $"invalid query path '{path}'; expected entity.Component.field (example: player.Health.Hp) " +
                "or a resource name (example: score)");

        var entity = FindByName(parts[0]);
        if (entity.IsNone)
            throw new GameQueryException($"no alive entity named '{parts[0]}'");

        return GetField(entity, parts[1], parts[2]);
    }

    private string KnownResourceNames() =>
        _resources.Count == 0
            ? "(none)"
            : string.Join(", ", _resources.Keys.OrderBy(key => key, StringComparer.Ordinal));

    private static bool IsQueryScalar(Type type) =>
        type == typeof(int) || type == typeof(long) || type == typeof(ulong) ||
        type == typeof(float) || type == typeof(double) || type == typeof(decimal) ||
        type == typeof(bool) || type == typeof(string);

    /// <summary>
    /// Declares a resource with its snapshot codec. Primitive types have
    /// built-in codecs; anything else must pass an explicit one so snapshots
    /// never depend on runtime reflection.
    /// </summary>
    public void DeclareResource<T>(string name, T defaultValue, IResourceCodec<T>? codec = null)
    {
        if (_resourceTypes.TryGetValue(name, out var existing) && existing != typeof(T))
            throw new InvalidOperationException(
                $"resource '{name}' is already declared as {existing.Name}");

        if (!_resourceTypes.ContainsKey(name))
        {
            var resolved = codec ?? ResourceCodecs.TryGet<T>()
                ?? throw new GameQueryException(
                    $"resource '{name}' has unsupported type '{typeof(T).Name}'; " +
                    "use a primitive type or pass an IResourceCodec<T>");

            _resourceTypes.Add(name, typeof(T));
            _resourceCodecs.Add(name, new ResourceCodecBox<T>(resolved));
            _resourceSchemas.Add(new ResourceSchema { Name = name, ClrType = typeof(T) });
        }

        _resources[name] = defaultValue;
    }

    public void SetResource<T>(string name, T value)
    {
        if (!_resourceTypes.TryGetValue(name, out var type))
            throw new GameQueryException(
                $"resource '{name}' is not declared; call DeclareResource<T> first");
        if (type != typeof(T))
            throw new GameQueryException(
                $"resource '{name}' is {type.Name}, not {typeof(T).Name}");
        _resources[name] = value;
    }

    public T GetResource<T>(string name)
    {
        if (!_resources.TryGetValue(name, out var value))
            throw new GameQueryException($"resource '{name}' is not declared");
        return (T)value!;
    }

    public WorldSnapshot ExportState(int tick, ulong rngState)
    {
        var snapshot = new WorldSnapshot
        {
            Tick = tick,
            RngState = rngState,
            Generations = _generations.ToList()
        };

        for (var id = 1; id < _alive.Count; id++)
        {
            if (!_alive[id]) continue;

            var entity = new EntitySnapshot { Id = id, Generation = _generations[id] };
            foreach (var schema in _catalog.Components)
            {
                var store = _byType[schema.ClrType];
                if (store.Has(id))
                {
                    entity.Components[schema.Name] = store.Serialize(id);
                }
            }
            snapshot.Entities.Add(entity);
        }

        foreach (var pair in _resources.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            snapshot.Resources.Add(new ResourceSnapshot
            {
                Name = pair.Key,
                Value = JsonCodec.Write(writer => _resourceCodecs[pair.Key].Write(writer, pair.Value))
            });
        }

        return snapshot;
    }

    public void ImportState(WorldSnapshot snapshot)
    {
        foreach (var store in _byType.Values)
        {
            store.Clear();
        }

        var maxEntityId = snapshot.Entities.Count == 0
            ? 0
            : snapshot.Entities.Max(e => e.Id);
        var count = Math.Max(snapshot.Generations.Count, maxEntityId + 1);

        _generations.Clear();
        _alive.Clear();
        _freeIds.Clear();

        for (var id = 0; id < count; id++)
        {
            var generation = id < snapshot.Generations.Count ? snapshot.Generations[id] : 1;
            _generations.Add(id == 0 ? 0 : Math.Max(1, generation));
            _alive.Add(false);
        }

        foreach (var entity in snapshot.Entities.OrderBy(e => e.Id))
        {
            if (entity.Id <= 0 || entity.Id >= _generations.Count)
                throw new InvalidDataException($"snapshot entity id {entity.Id} is out of range");
            if (_alive[entity.Id])
                throw new InvalidDataException($"snapshot contains duplicate entity id {entity.Id}");

            _alive[entity.Id] = true;
            _generations[entity.Id] = entity.Generation;

            foreach (var pair in entity.Components)
            {
                if (!_byName.TryGetValue(pair.Key, out var store))
                    throw new InvalidDataException(
                        $"snapshot references unregistered component '{pair.Key}'");
                store.DeserializeAndSet(entity.Id, pair.Value);
            }
        }

        for (var id = 1; id < _generations.Count; id++)
        {
            if (!_alive[id]) _freeIds.Add(id);
        }

        foreach (var resource in snapshot.Resources)
        {
            if (!_resourceCodecs.TryGetValue(resource.Name, out var codec))
                throw new InvalidDataException(
                    $"snapshot references undeclared resource '{resource.Name}'");
            _resources[resource.Name] = codec.Read(resource.Value);
        }
    }

    private int RequireAlive(Entity entity)
    {
        if (!IsAlive(entity))
            throw new GameQueryException(
                $"entity {entity} is not alive (stale handle or already destroyed)");
        return entity.Id;
    }

    private ComponentStore<T> Store<T>() where T : struct
    {
        if (!_byType.TryGetValue(typeof(T), out var store))
            throw new GameQueryException(
                $"component '{typeof(T).Name}' is not registered in this world");
        return (ComponentStore<T>)store;
    }

    private IComponentStore GetStoreByName(string name)
    {
        if (_byName.TryGetValue(name, out var store)) return store;
        var known = string.Join(", ", _catalog.Components.Select(c => c.Name));
        throw new GameQueryException($"unknown component '{name}'; known components: {known}");
    }

    private string DisplayName(Entity entity) =>
        TryGetNameById(entity.Id) ?? entity.ToString();
}
