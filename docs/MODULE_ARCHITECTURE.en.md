# Module architecture and three-way sync

[简体中文](MODULE_ARCHITECTURE.md) · **English**

## Module boundary

Every display feature implements `IDisplayModule`:

```csharp
string Id;
string DisplayName;
ScenePacket Placeholder;
Task ActivateAsync(CancellationToken);
Task DeactivateAsync();
ValueTask HandleDeviceKeyAsync(string key, CancellationToken);
```

`ModuleHost` is the only component responsible for starting and stopping modules:

- starts only the module for the active scene
- calls `DeactivateAsync` when switching away
- routes device keys only to the active module
- catches exceptions from each module independently
- one module failure does not stop other modules or the host

`MaimemoModule` owns:

- WebView2
- page polling
- 240×240 image rendering
- serial output
- study actions

It does not directly depend on the App, tray or web control page.

## Three-way sync

All three entry points write to the same `SceneStore`; `ScenePusher` sends updates to the device:

```text
Tray menu ──┐
Web page  ──┼──> SceneStore ──> ScenePusher ──> USB / BLE / HTTP ──> Device
Device BOOT ─┘                         <── STATE ──
```

### PC selects a scene

1. Tray, web page or hotkey calls `SceneStore.Activate(id)`
2. `ActiveChanged` fires
3. `ModuleHost` starts the matching module
4. `ScenePusher` sends `select` to the device
5. The web page and tray checked state update

### Device changes scene

1. BOOT calls `cycleScene()`
2. Firmware sends `STATE {"id":"..."}`
3. PC calls `SceneStore.ApplyDeviceActive(id)`
4. Web page and tray update
5. `ModuleHost` starts or stops the matching module

### Maimemo module

```text
Enter maimemo scene
  → ModuleHost starts MaimemoModule
  → WebView2 starts hidden
  → automatically enters study page
  → current word rendered as 240×240 image
  → serial transfer
  → device display

Leave maimemo scene
  → ModuleHost stops MaimemoModule
  → WebView2 processes released
  → memory released
```

## Adding a module

1. Create `Modules/<Name>/<Name>Module.cs` implementing `IDisplayModule`
2. Register the scene and shortcut in `SceneCatalog`
3. Compose it once in `App.ComposeApplication`
4. Do not modify other modules
5. Do not change App start/stop logic

A failing new module affects only its own scene.

## Current modules

| Scene | Module | Dependency |
|---|---|---|
| clock | built-in clock provider | Beijing time |
| system | built-in system provider | Windows performance counters |
| deepseek | built-in cost provider | DeepSeek API |
| codex | built-in quota provider | Codex app-server |
| maimemo | `MaimemoModule` | WebView2 + serial |
