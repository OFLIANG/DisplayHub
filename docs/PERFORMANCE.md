# DisplayHub 0.3.0 性能记录

**简体中文** · [English](PERFORMANCE.en.md)

## 结论

在同一台 Windows 机器、同一块 ESP32-C3（COM3 串口连接）、同一套场景配置下，空闲 20 秒采样：

| 指标 | 0.2.0 | 0.3.0 | 变化 |
|---|---:|---:|---:|
| 空闲 CPU | 0.23% | 0.05% | **-78%** |
| 工作集内存 | 777.9 MB | 174.8 MB | **-78%** |
| 私有内存 | 697.2 MB | 96.1 MB | **-86%** |
| 线程数 | 96 | 38 | **-60%** |
| 句柄数 | 1148 | 1055 | -8% |

> CPU 为 `TotalProcessorTime` 增量 ÷ 采样时间 ÷ 逻辑处理器数。机器、后台负载、是否打开设置窗口都会影响数值；这里对比的是“托盘常驻、设置窗口关闭、Web 页面未打开”的空闲状态。

## 0.2.0 基线

- 发布方式：self-contained + single-file
- WPF 默认硬件渲染
- 时钟 1 秒、系统 1 秒、DeepSeek 5 秒、Codex 10 秒
- 每个 provider 更新都推送设备

采样结果：

```text
CPU 0.23%
WorkingSet 777.9 MB
Private 697.2 MB
Threads 96
Handles 1148
```

## 0.3.0 改动

### 1. 软件渲染 WPF

托盘程序没有常驻窗口，但 WPF 默认会加载 D3D/GPU 驱动栈。0.3.0 在 `App` 静态构造中设置：

```csharp
RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
```

设置窗口仍然正常显示，只是改用软件渲染。该改动是内存从 ~700 MB 降到 ~100 MB 的主要原因。

### 2. 按可见场景调度

| 数据 | 当前场景 | 后台 |
|---|---:|---:|
| 时钟 | 1 秒 | 5 秒 |
| 系统 | 2 秒 | 10 秒 |
| DeepSeek | 30 秒 | 60 秒 |
| Codex | 30 秒 | 30 秒 |

切换场景时立即刷新一次对应 provider，避免看到旧值。

### 3. 只推送可见场景

`ScenePusher` 不再把每个 provider 的每次更新都写到串口/BLE：

- 当前场景：变化即推送
- 非当前场景：只更新 PC 缓存，不发送
- 每 15 秒刷新当前场景
- 每 60 秒全量同步 4 个场景
- 串口/BLE 重连、场景切换时立即补发

设备端仍然缓存四个场景，BOOT 键切换和断线重连行为不变。

### 4. 网络接口缓存

系统场景不再每秒枚举 `NetworkInterface.GetAllNetworkInterfaces()`，改为 30 秒刷新一次接口列表，每秒只读统计值。

### 5. GC 配置

Release 发布增加：

```xml
<ServerGarbageCollection>false</ServerGarbageCollection>
<ConcurrentGarbageCollection>false</ConcurrentGarbageCollection>
<RetainVMGarbageCollection>false</RetainVMGarbageCollection>
```

该应用分配率很低（约 20–30 KB/s），关闭并发 GC 可减少后台线程与内存抖动。

## 功能回归

0.3.0 已验证：

- 四个场景切换：clock → system → deepseek → codex
- 科技数字 / 翻牌 / 机械表盘
- 网页 `/api/state`、`/api/select`、`/api/display`、`/api/theme`、`/api/clockmode`
- 托盘设置窗口（软件渲染）
- 串口 COM3 连接与状态
- BLE 扫描状态
- 固件烧录相关代码路径未改动
- 北京时间、DeepSeek 峰谷文本

## 0.3.1 离线时钟

0.3.1 在固件中加入本地走时，电脑端代码不变：

- 设备保存最后一次 PC 校时，使用 `millis()` 持续推算
- 日期/星期/秒数在本地滚动，不依赖 PC 心跳
- 串口/BLE 重连后 PC 重新校时
- 配置 Wi-Fi 时可选 NTP 校时
- 设备完全断电且无 Wi-Fi/外部 RTC 时无法跨断电保持

PC 端资源占用与 0.3.0 相同；本地走时只增加固件少量全局变量和每秒一次格式化。

## 如何复测

```powershell
# 停止旧进程
Get-Process DisplayHub -ErrorAction SilentlyContinue | Stop-Process -Force

# 启动
Start-Process .\dist\DisplayHub.exe

# 等待 12 秒后采样
$p = Get-Process DisplayHub
$t1 = $p.TotalProcessorTime
Start-Sleep -Seconds 10
$p.Refresh()
$cpu = ($p.TotalProcessorTime - $t1).TotalMilliseconds / (10 * 1000 * [Environment]::ProcessorCount) * 100

[pscustomobject]@{
  CPU = [math]::Round($cpu, 2)
  WorkingSetMB = [math]::Round($p.WorkingSet64 / 1MB, 1)
  PrivateMB = [math]::Round($p.PrivateMemorySize64 / 1MB, 1)
  Threads = $p.Threads.Count
}
```

## 版本保留

- `v0.2.0` tag：优化前的完整版本
- `release/0.2.0` 分支：0.2.0 源码
- `perf/0.3.0` 分支：本版本开发分支
