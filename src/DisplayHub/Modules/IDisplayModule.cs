namespace CodexBridge.Modules;

using CodexBridge.Scenes;

/// <summary>
/// A self-contained feature. The host owns activation and routes only the
/// active module's device keys; modules never touch App or ScenePusher directly.
/// </summary>
public interface IDisplayModule : IAsyncDisposable
{
    string Id { get; }
    string DisplayName { get; }
    ScenePacket Placeholder { get; }
    Task ActivateAsync(CancellationToken cancellationToken);
    Task DeactivateAsync();
    ValueTask HandleDeviceKeyAsync(string key, CancellationToken cancellationToken);
}
