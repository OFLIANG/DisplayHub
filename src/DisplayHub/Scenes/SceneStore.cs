using System.Collections.Concurrent;

namespace CodexBridge.Scenes;

public sealed class SceneStore
{
    private readonly ConcurrentDictionary<string, ScenePacket> _scenes =
        new(StringComparer.OrdinalIgnoreCase);
    private string _activeId = "clock";

    public event EventHandler<ScenePacket>? SceneUpdated;
    public event EventHandler<string>? ActiveChanged;
    public event EventHandler<string>? DeviceActiveChanged;

    public string ActiveId => Volatile.Read(ref _activeId);

    public IReadOnlyList<ScenePacket> All =>
        _scenes.Values.OrderBy(scene => OrderOf(scene.Id)).ToArray();

    public ScenePacket? Get(string id) =>
        _scenes.TryGetValue(id, out var scene) ? scene : null;

    public void Update(ScenePacket scene)
    {
        ArgumentNullException.ThrowIfNull(scene);
        if (_scenes.TryGetValue(scene.Id, out var existing) && existing == scene)
        {
            return;
        }

        _scenes[scene.Id] = scene;
        SceneUpdated?.Invoke(this, scene);
    }

    public bool Activate(string id)
    {
        if (SceneCatalog.Find(id) is null)
        {
            return false;
        }

        if (string.Equals(ActiveId, id, StringComparison.OrdinalIgnoreCase))
        {
            // Re-send the selection even when the PC thinks it is already
            // active: the device may have been changed locally with BOOT.
            ActiveChanged?.Invoke(this, id);
            return true;
        }

        Volatile.Write(ref _activeId, id);
        ActiveChanged?.Invoke(this, id);
        return true;
    }

    /// <summary>
    /// Applies a scene chosen on the device (BOOT button). This must not echo a
    /// "select" packet back, otherwise PC and device would fight each other.
    /// </summary>
    public bool ApplyDeviceActive(string id)
    {
        if (SceneCatalog.Find(id) is null)
        {
            return false;
        }

        if (string.Equals(ActiveId, id, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        Volatile.Write(ref _activeId, id);
        DeviceActiveChanged?.Invoke(this, id);
        return true;
    }

    private static int OrderOf(string id)
    {
        var index = SceneCatalog.All
            .Select((scene, position) => (scene.Id, position))
            .FirstOrDefault(pair => string.Equals(pair.Id, id, StringComparison.OrdinalIgnoreCase))
            .position;
        return index;
    }
}
