<div align="center">

<img src="docs/assets/displayhub-logo.png" width="96" alt="DisplayHub Logo" />

<img src="docs/assets/hardware-scenes.png" width="640" alt="DisplayHub 硬件场景" />

# DisplayHub

**简体中文** · [English](README.en.md)

> 在顶部切换语言：简体中文 / English

**一块 240×240 的小屏，实时显示 Codex 额度、DeepSeek 费用、北京时间、电脑状态和墨墨背单词。**

Windows 托盘工具 + ESP32-C3 固件，支持 USB 串口、BLE 和 2.4G WiFi。

> 源码公开，采用 **PolyForm Noncommercial 1.0.0**：允许个人学习和非商业使用，**禁止商业使用**。

[![.NET](https://img.shields.io/badge/.NET-8.0-512BD4?logo=dotnet)](https://dotnet.microsoft.com/)
[![ESP32](https://img.shields.io/badge/ESP32--C3-Arduino-000000?logo=espressif)](https://www.espressif.com/)
[![Platform](https://img.shields.io/badge/Windows-10%20%2F%2011-0078D6?logo=windows)](https://www.microsoft.com/windows)
[![Release](https://img.shields.io/badge/version-1.0.0-0F766E)](https://github.com/OFLIANG/DisplayHub/releases)
[![License](https://img.shields.io/badge/License-PolyForm%20Noncommercial-blue.svg)](LICENSE)

[功能](#功能) · [演示](#演示) · [硬件](#硬件) · [快速开始](#快速开始) · [固件烧录](#固件烧录) · [从源码构建](#从源码构建) · [架构](#架构) · [关于作者](#关于作者)

</div>

---

## 功能

| 模块 | 能力 |
|---|---|
| 时钟 / 日期 | 北京时间、日期、星期；科技数字、翻牌、机械表盘三种样式 |
| 电脑状态 | CPU、内存、网络等实时状态 |
| DeepSeek 费用 | 余额、用量、峰谷提示 |
| Codex 额度 | 5 小时 / 周额度、剩余百分比 |
| 墨墨背单词 | 单词、音标、释义、进度、评分标记 |
| 关于 | 硬件最后一张关于页，显示 Logo、作者和 GitHub |

### 模块化

- 每个功能独立启停，互不影响
- 墨墨学习快捷键只在墨墨场景注册，离开立即注销
- 场景显示顺序可自定义
- 每个场景的独立快捷键可自定义
- `Ctrl+Alt+>` 快速切换到下一个功能模块
- 场景顺序同步到设备、托盘和网页控制页
- 设置窗口内直接编辑快捷键，无独立弹窗

### 墨墨背单词

- 隐藏 WebView2 自动登录、自动进入学习页
- 自动读取当前单词并同步到硬件
- 支持显示答案、认识、模糊、忘记、熟知、上一个单词
- 评分圆点只在返回上一词且属于当前会话时显示
- 熟知使用小型「熟知」标签，不使用彩色圆点
- 长单词自动换行，音标保持单行并自动缩放
- 中文释义优先保留
- 默认网页静音，可在设置中取消
- 手动显示后台网页时不会自动隐藏
- 后台网页与自动化学习共用同一个 WebView2 和登录态

### 连接方式

- 自动：USB 串口优先，无串口时 BLE / WiFi
- 仅 USB 串口
- 仅 BLE 蓝牙
- 仅 WiFi / HTTP
- 无串口时自动启用 BLE 等待配对，并使用设备已保存的 2.4G WiFi

### 设置与托盘

- 设置按「主控 / 模块 / 墨墨背单词 / 数据源 / 显示与固件 / 关于」分组
- 快捷键内置录制和手动输入
- 快捷键冲突自动移动，旧功能清空等待重设
- 支持恢复默认设置、恢复默认快捷键、恢复默认模块顺序
- 托盘 Logo 不显示额度数字
- 鼠标悬停只显示设备连接状态
- 内置固件烧录、串口日志和二维码
- 烧录失败时给出源码适配提示

### 隐私

- 不内置任何人的 API Key
- DeepSeek Key 使用 Windows DPAPI 加密
- Codex 额度读取本机 Codex 登录状态
- 墨墨登录信息保存在本机 WebView2 配置目录
- 不收集、不上传使用数据

---

## 演示

### 网页点击 → 硬件同步

<a href="docs/assets/scene-switch.gif"><img src="docs/assets/scene-switch.gif" width="1000" alt="网页点击后硬件同步切换" /></a>

> 左边是真实网页控制页，右边是按固件布局实时渲染的 240×240 屏幕画面。

### 三种时钟样式

<a href="docs/assets/clock-modes.gif"><img src="docs/assets/clock-modes.gif" width="460" alt="科技数字、翻牌、机械表盘" /></a>

| 样式 | 说明 |
|---|---|
| 科技数字 | `HH:mm` + 秒数徽章 + 日期 + 星期 |
| 翻牌时钟 | 四张翻牌卡片，只显示时、分 |
| 机械表盘 | 时针、分针、秒针，无数字时间，保留日期和星期 |

### DeepSeek 峰谷提醒

<a href="docs/assets/peak-banner.gif"><img src="docs/assets/peak-banner.gif" width="360" alt="DeepSeek 峰谷提醒" /></a>

工作日 **09:00–12:00**、**14:00–18:00** 为高峰（琥珀色 `PEAK`），其余时间为低谷（绿色 `OFF`）。

### 网页控制页

![网页控制页](docs/assets/web-control.png)

### Windows 设置

![Windows 设置 - 主控](docs/assets/settings-main.png)

### 模块顺序与场景快捷键

![模块顺序与场景快捷键](docs/assets/settings-modules.png)

可以自定义每个模块的顺序和独立快捷键，保存后同步到设备、托盘和网页。

### 墨墨背单词设置

![墨墨背单词设置](docs/assets/settings-maimemo.png)

- 快捷键内联编辑
- 默认静音开关
- 学习快捷键只在墨墨场景注册


<p align="center">
 
</p>

### Windows 关于页

![Windows 关于页](docs/assets/settings-about.png)

### 数据源设置

<img src="docs/assets/settings-data.png" width="760" alt="数据源设置" />

### 显示与固件设置

<img src="docs/assets/settings-display.png" width="760" alt="显示与固件设置" />

### 墨墨背单词



<p align="center">
  <a href="docs/assets/maimemo-demo.gif">
    <img src="docs/assets/maimemo-demo.gif" width="420" alt="墨墨背单词同步与评分" />
  </a>
</p>

- 硬件显示与 App 同步的单词卡片
- 音标、释义、进度、评分颜色一致
- 评分标记只在返回上一词时出现
- 熟知显示为小型「熟知」标签
- 长单词自动换行，音标保持一行
- 中文释义优先保留

---

## 硬件

默认适配：

- **主控**：ESP32-C3
- **屏幕**：ST7789 240×240 SPI
- **连接**：USB CDC / BLE / 2.4G WiFi
- **Flash**：4MB
- **分区**：`huge_app.csv`

默认引脚：

| 信号 | GPIO |
|---|---:|
| SCLK | 20 |
| MOSI | 21 |
| DC | 13 |
| RST | 12 |
| CS | -1 |
| BL | 1 |
| BOOT | 9 |

> 其他 ESP32-C3 开发板可能需要修改固件中的引脚定义后重新编译。

---

## 快速开始

### 1. 下载软件

从 [Releases](https://github.com/OFLIANG/DisplayHub/releases) 下载：

```text
DisplayHub-1.0.0-win-x64.zip
```

解压后运行 `DisplayHub.exe`，托盘出现 DisplayHub 图标。

### 2. 打开设置

右键托盘 → `DisplayHub 设置`。

配置：

- ESP32 IP（WiFi / HTTP 模式需要）
- 连接方式
- DeepSeek API Key
- Codex 登录
- 墨墨背单词登录

### 3. 烧录固件

将 ESP32-C3 通过 USB 连接到电脑：

```text
设置 → 显示与固件 → 固件烧录
```

选择 COM 口，点击「烧录固件」。

烧录失败时：

> 请前往开源仓库获取 `esp32/DisplayHubFirmware` 源码，根据你的开发板型号和引脚定义自行适配并编译烧录。

仓库地址：

<https://github.com/OFLIANG/DisplayHub>

### 4. 开始使用

烧录完成后设备会自动重连，PC 会推送当前场景。

---

## 固件烧录

设置页内置：

- 固件二进制
- `esptool`
- COM 口刷新
- 烧录日志

支持空白 ESP32-C3 直接烧录。

固件版本：`1.0.0`

烧录参数：

```text
ESP32-C3
4MB Flash
DIO
40MHz
0x0
```

烧录失败时，请使用源码按开发板适配。

---

## 自定义模块

打开：

```text
设置 → 模块
```

可以修改：

- 每个模块的显示顺序（1–5）
- 每个场景的全局切换快捷键

默认快捷键：

```text
Ctrl+Alt+1  时钟
Ctrl+Alt+2  电脑状态
Ctrl+Alt+3  DeepSeek
Ctrl+Alt+4  Codex
Ctrl+Alt+5  墨墨背单词
```

快速切换：

```text
Ctrl+Alt+>
```

原有单独快捷键继续保留。

保存后立即应用：

- 设备场景顺序
- 托盘菜单
- 网页控制页
- 场景快捷键

---

## 墨墨背单词默认快捷键

```text
显示答案       Ctrl+Space
认识           Ctrl+Right
模糊           Ctrl+Down
忘记           Ctrl+Left
熟知           Ctrl+End
上一个单词     Ctrl+Up
打开/关闭后台  Ctrl+O
```

快捷键盘只在墨墨场景注册，离开墨墨后立即注销。

---

## 从源码构建

### Windows 客户端

需要：

- Windows 10 / 11
- .NET 8 SDK

```powershell
git clone https://github.com/OFLIANG/DisplayHub.git
cd DisplayHub
dotnet build src/DisplayHub/DisplayHub.csproj -c Release
```

发布单文件：

```powershell
dotnet publish src/DisplayHub/DisplayHub.csproj `
  -c Release `
  -r win-x64 `
  --self-contained true
```

或直接运行：

```powershell
.\package.ps1 -Version 1.0.0
```

### 固件

需要 PlatformIO：

```powershell
cd esp32/DisplayHubFirmware
pio run
pio run --target upload
```

固件配置：

```ini
platform = espressif32@8.0.0
board = esp32-c3-devkitm-1
framework = arduino
board_build.flash_mode = dio
board_build.f_flash = 40000000L
board_build.partitions = huge_app.csv
```

USB CDC 必须开启：

```ini
build_flags =
    -DARDUINO_USB_MODE=1
    -DARDUINO_USB_CDC_ON_BOOT=1
```

### Logo 与关于页图形

关于页 Logo 使用矢量源生成 1-bit XBM：

```text
docs/assets/luminagogo-logo.svg
esp32/DisplayHubFirmware/luminagogo-logo.svg
esp32/DisplayHubFirmware/about_logo.h
esp32/DisplayHubFirmware/export_logo.py
```

重新生成：

```powershell
cd esp32/DisplayHubFirmware
python export_logo.py
```

脚本会把 SVG 渲染为 150×150，按 Adafruit_GFX 的 **MSB-first、19 字节行跨度** 打包为 XBM，避免斜纹和错位。

---

## 架构

```text
DisplayHub/
├─ src/DisplayHub/                 Windows 客户端
│  ├─ Modules/                     功能模块
│  │  ├─ ModuleHost.cs             模块生命周期与按键路由
│  │  └─ Maimemo/                  墨墨背单词模块
│  ├─ Scenes/                      场景数据、顺序与快捷键
│  ├─ Bridge/                      USB / BLE / HTTP
│  ├─ Services/                    快捷键、设置、日志
│  ├─ Tray/                        托盘与图标
│  ├─ Views/                       设置窗口
│  └─ Firmware/                    内置烧录固件
├─ esp32/DisplayHubFirmware/       ESP32 固件源码
├─ docs/                           文档与截图
├─ dist/                           本地打包输出（不提交源码）
└─ README.md
```

模块边界：

```text
SceneStore       场景状态
ModuleHost       只激活当前场景模块
MaimemoModule    墨墨生命周期、图片和按键
ShortcutService  只在墨墨场景注册学习快捷键
HotkeyService    场景快捷键与 Ctrl+Alt+> 循环
ScenePusher      按连接方式发送场景
```

---

## 协议

PC 与设备之间使用紧凑 JSON。

选择场景：

```json
{"v":2,"op":"select","id":"clock"}
```

推送场景：

```json
{"v":2,"op":"scene","id":"codex","p":"42%","m1":"5h"}
```

传输优先级：

```text
USB CDC 921600
BLE GATT
HTTP / 2.4G WiFi
```

墨墨学习卡片使用两张 1-bit 掩码，总大小 14400 字节，分块传输并双缓冲显示。

硬件关于页：

```json
{"v":2,"op":"select","id":"about"}
```

---

## 安全与隐私

- API Key 不写入日志
- DeepSeek Key 使用 Windows DPAPI 加密
- 不收集、不上传任何使用数据
- 固件烧录使用项目内置 `esptool`
- 墨墨登录信息保存在本机 WebView2 配置目录
- 所有网络请求由用户本机发起

更多说明见 [SECURITY.md](SECURITY.md)。

---

## 常见问题

### 快捷键无效

- 检查是否与其他软件冲突
- 墨墨学习快捷键只在墨墨场景生效
- 设置窗口打开期间快捷键会暂时挂起
- `Ctrl+Alt+>` 需要同时按住 `Ctrl`、`Alt`、`Shift` 再按 `.`

### 串口打不开

- 确认选择的是 ESP32-C3 的 COM 口
- 确认固件开启了 USB CDC
- 检查 USB 数据线是否支持数据传输
- 烧录后等待设备重启

### 烧录失败

- 检查 COM 口
- 检查开发板引脚是否与固件默认定义一致
- 其他开发板请使用源码自行适配
- 可查看设置中的烧录日志

### 设备连接不上

- 优先使用 USB 串口
- 无串口时检查 BLE 配对
- WiFi 模式需要填写设备 IP
- 托盘悬停可查看当前设备连接状态

---

## 关于作者

<div align="center">

<img src="docs/assets/luminagogo-logo-dark.png" width="180" alt="LuminaGoGo" />

**LuminaGoGo**

**Designed by LeongBro**

GitHub：[@OFLIANG](https://github.com/OFLIANG)

仓库：<https://github.com/OFLIANG/DisplayHub>

</div>

---

## 贡献

欢迎提交 Issue 和 Pull Request。

请阅读 [CONTRIBUTING.md](CONTRIBUTING.md)。

## License

本项目采用 **PolyForm Noncommercial License 1.0.0**。

- 源码公开，允许个人学习、研究、教育和非商业项目使用
- **禁止任何商业使用**
- 商业使用需要单独获得版权持有人的书面授权
- 这是 source-available 许可证，不是 OSI 定义的开源许可证

Required Notice:

```text
Copyright (c) 2026 LeongBro / OFLIANG
https://github.com/OFLIANG/DisplayHub
```

完整条款见 [LICENSE](LICENSE)。

## 第三方

见 [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)。

---

[简体中文](README.md) · [English](README.en.md)

