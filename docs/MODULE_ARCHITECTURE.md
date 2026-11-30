# 模块架构与三端同步

**简体中文** · [English](MODULE_ARCHITECTURE.en.md)

## 一、模块边界

所有显示功能实现 `IDisplayModule`：

```csharp
string Id;
string DisplayName;
ScenePacket Placeholder;
Task ActivateAsync(CancellationToken);
Task DeactivateAsync();
ValueTask HandleDeviceKeyAsync(string key, CancellationToken);
```

`ModuleHost` 是唯一负责模块启停的组件：

- 只启动当前场景对应的模块
- 切换到其他场景时调用 `DeactivateAsync`
- 设备按键只路由给当前模块
- 每个模块独立捕获异常
- 一个模块异常不会停止其他模块或主程序

`MaimemoModule` 独立持有：

- WebView2
- 网页轮询
- 240×240 图像渲染
- 串口发送
- 单词操作

它不直接依赖 App、托盘或配置网页。

## 二、三端同步

三个入口都写入同一个 `SceneStore`，由 `ScenePusher` 同步到硬件：

```text
任务栏菜单 ─┐
配置网页  ─┼─> SceneStore ─> ScenePusher ─> 串口/BLE/HTTP ─> 硬件
硬件 BOOT ─┘                          <─ STATE ─┘
```

### PC 选择场景

1. 托盘、网页或热键调用 `SceneStore.Activate(id)`
2. `ActiveChanged` 触发
3. `ModuleHost` 启动对应模块
4. `ScenePusher` 向硬件发送 `select`
5. 网页 `/api/state`、托盘勾选状态同步更新

### 硬件切换场景

1. BOOT 调用 `cycleScene()`
2. 固件发送 `STATE {"id":"..."}`
3. PC `SceneStore.ApplyDeviceActive(id)`
4. 网页和托盘立即更新
5. `ModuleHost` 启动或停止对应模块

### 墨墨模块

```text
进入 maimemo 场景
  → ModuleHost 启动 MaimemoModule
  → WebView2 后台启动
  → 自动进入学习页
  → 当前单词渲染成 240×240 图像
  → 串口发送
  → 硬件显示

离开 maimemo 场景
  → ModuleHost 停止 MaimemoModule
  → WebView2 进程释放
  → 内存释放
```

## 三、新增功能模块

1. 新建 `Modules/<Name>/<Name>Module.cs`，实现 `IDisplayModule`
2. 在 `SceneCatalog` 注册场景和热键
3. 在 `App.ComposeApplication` 中只做一次组合注册
4. 不修改其他模块
5. 不直接修改 App 的启停逻辑

新增模块失败时只影响自己的场景，不影响时钟、系统、DeepSeek、Codex、墨墨。

## 四、当前模块

| 场景 | 模块 | 依赖 |
|---|---|---|
| clock | 内置时钟 Provider | 北京时间 |
| system | 内置系统 Provider | Windows 性能计数器 |
| deepseek | 内置费用 Provider | DeepSeek API |
| codex | 内置配额 Provider | Codex app-server |
| maimemo | `MaimemoModule` | WebView2 + 串口 |
