# DisplayHub 0.3.0 performance notes

[简体中文](PERFORMANCE.md) · **English**

## Results

Measured on the same Windows machine, the same ESP32-C3 over COM3 and the same scene configuration, sampling 20 seconds at idle:

| Metric | 0.2.0 | 0.3.0 | Change |
|---|---:|---:|---:|
| Idle CPU | 0.23% | 0.05% | **-78%** |
| Working set | 777.9 MB | 174.8 MB | **-78%** |
| Private memory | 697.2 MB | 96.1 MB | **-86%** |
| Threads | 96 | 38 | **-60%** |
| Handles | 1148 | 1055 | -8% |

> CPU uses `TotalProcessorTime` delta / sample duration / logical processor count. Machine load, background work and whether the settings window is open affect the values; the comparison uses the tray-only idle state with the settings window closed and the web page not open.

## 0.3.0 changes

1. WPF software rendering for the tray UI instead of loading D3D/GPU drivers
2. Scene-aware scheduling: clock 1 s, system 2 s, background scenes 5–10 s
3. Only push the currently visible scene; sync other scenes every 60 s
4. Cache network interface data
5. Disable concurrent GC and tune GC for a tray process
6. Keep all features: five scenes, three clock styles, web, tray, shortcuts, BOOT, serial / BLE / HTTP and flashing

## 0.3.1 offline clock

After the last Beijing time update, the ESP32 continues the clock locally when the PC is off, USB is disconnected or BLE is unavailable. If Wi-Fi is configured, the device also tries NTP (`ntp.aliyun.com`) after reconnecting.

## Reproduce

The full sampling script and raw data are in the Chinese version: [PERFORMANCE.md](PERFORMANCE.md).

## Version history

- `v0.2.0` tag: full version before optimization
- `release/0.2.0` branch: 0.2.0 source
- `perf/0.3.0` branch: performance development branch
