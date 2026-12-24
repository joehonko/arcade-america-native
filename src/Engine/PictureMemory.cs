using ArcadeAmerica.Formats;

namespace ArcadeAmerica.Engine;

/// <summary>
/// Which pictures the original has in memory, and how many sprites use each (exe 5D4E, 5DDC, 6D3C, 56FE, 5772). This engine keeps what it
/// has read, so memory is no concern here; but while the original loads a picture the other sprites go on
/// (<see cref="Machine"/>, WhileLoading), and that shows. A picture that no sprite uses any more is thrown away, and loaded again when needed.
/// </summary>
sealed class PictureMemory(Func<int, ResourceType> typeOf, Func<int, int> bitmapOf, Action<int> whileLoading)
{
    readonly Dictionary<int, int> _users = [];

    public bool Has(int id) => _users.ContainsKey(id);
    public ICollection<int> Loaded => _users.Keys;
    public void Clear() => _users.Clear();

    /// <summary>For saves that do not say who uses a picture.</summary>
    public void Remember(int id) => _users[id] = 0;

    static bool IsPicture(ResourceType t) => t is ResourceType.Bitmap or ResourceType.PlacedImage;

    /// <summary>Other kinds of resources take no time that the sprites would see.</summary>
    public void Load(int id)
    {
        var type = typeOf(id);
        if (!IsPicture(type) || Has(id)) return;
        if (type == ResourceType.Bitmap) { whileLoading(id); _users[id] = 0; return; }
        _users[id] = 0;
        int bitmap = bitmapOf(id);
        Load(bitmap);
        _users[bitmap]++;
    }

    /// <summary>One sprite more uses a picture that is loaded.</summary>
    public void Use(int id) { if (_users.TryGetValue(id, out int users)) _users[id] = users + 1; }

    /// <summary>One sprite less. The count can be wrong when a sprite leaves that had not loaded this picture; the original makes the same mistake (5B06).</summary>
    public void Leave(int id)
    {
        if (_users.TryGetValue(id, out int users) && users > 0) _users[id] = users - 1;
        Forget(id);
    }

    public void Forget(int id)
    {
        if (!_users.TryGetValue(id, out int users) || users != 0) return;
        _users.Remove(id);
        if (typeOf(id) == ResourceType.PlacedImage) Leave(bitmapOf(id));
    }

    public void Sync(Vm.StateArchive a)
    {
        var list = _users.OrderBy(p => p.Key).Select(p => (p.Key, p.Value)).ToList();
        a.SyncList(list, e => (a.Sync(e.Key), a.Sync(e.Value)), () => default);
        if (!a.IsReading) return;
        _users.Clear();
        foreach (var (id, users) in list) _users[id] = users;
    }
}
