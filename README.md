# DisplayHub

**一块 240×240 的小屏，实时显示 Codex 额度、DeepSeek 费用、北京时间和电脑状态。**

DisplayHub 是一个 Windows 托盘工具 + ESP32-C3 固件的开源项目。它把常用信息做成可以随时切换的硬件场景，并通过 USB 串口、BLE 或 WiFi 与设备同步。

[![.NET](https://img.shields.io/badge/.NET-8.0-512BD4?logo=dotnet)](https://dotnet.microsoft.com/)
[![ESP32](https://img.shields.io/badge/ESP32--C3-Arduino-000000?logo=espressif)](https://www.espressif.com/)
[![Platform](https://img.shields.io/badge/Windows-10%20%2F%2011-0078D6?logo=windows)](https://www.microsoft.com/windows)
[![License](https://img.shields.io/badge/License-MIT-green.svg)](LICENSE)
[![Release](https://img.shields.io/badge/version-1.0.0-0F766E)](https://github.com/OFLIANG/DisplayHub/releases)

## 功能

### 五个硬件场景

| 场景 | 内容 |
|---|---|
| 时钟 / 日期 | 北京时间、日期、星期；支持科技数字、翻牌、机械表盘 |
| 电脑状态 | CPU、内存、网络等实时状态 |
| DeepSeek 费用 | 余额、用量、峰谷提示 |
| Codex 额度 | 5 小时 / 周额度、剩余百分比 |
| 墨墨背单词 | 单词、音标、释义、进度、评分标记 |

### 模块化

- 每个功能模块独立启停
- 墨墨模块只在墨墨场景运行
- 墨墨学习快捷键只在墨墨场景注册，离开后立即注销
- 其他场景不会误触墨墨快捷键
- 模块显示顺序和场景切换快捷键可自定义
- `Ctrl+Alt+>` 快速切换到下一个模块，原有单独快捷键继续保留

### 墨墨背单词

- 隐藏 WebView2 自动登录、自动进入学习页
- 自动读取当前单词并同步到硬件
- 支持显示答案、认识、模糊、忘记、熟知、上一个单词
- 评分标记只在返回上一词且属于当前会话时显示
- 熟知使用小型「熟知」标签，不使用彩色圆点
- 长单词自动换行，音标保持单行并自动缩放
- 默认网页静音，可在设置中取消
- 手动显示后台网页时不会自动隐藏，由用户关闭

### 关于页

- 设置最后一个标签为「关于」，包含 LuminaGoGo Logo、作者和 GitHub 信息
- 硬件场景在最后一个功能模块之后也有「关于」页
- 可通过 BOOT 键循环到关于页，或在设置中点击「在硬件显示关于页」

### 连接方式

设置中可选择：

- 自动：USB 串口优先，无串口时 BLE / WiFi
- 仅 USB 串口
- 仅 BLE 蓝牙
- 仅 WiFi / HTTP

无串口时自动启用 BLE 等待配对，并使用设备已保存的 2.4G WiFi。

### 设置与托盘

- 设置页按「主控 / 模块 / 墨墨背单词 / 数据源 / 显示与固件」分组
- 快捷键直接在设置页编辑，不再弹独立窗口
- 模块顺序、场景快捷键均可修改
- 托盘 Logo 不显示额度数字
- 鼠标悬停只显示设备连接状态
- 支持恢复默认设置和恢复默认快捷键
- 内置固件烧录与串口日志

### 隐私

- 不内置任何人的 API Key
- DeepSeek Key 使用 Windows DPAPI 加密
- Codex 额度读取本机 Codex 登录状态
- 所有数据只在本机处理

## 硬件

默认适配：

- **主控**：ESP32-C3
- **屏幕**：ST7789 240×240 SPI
- **连接**：USB CDC / BLE / 2.4G WiFi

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

其他 ESP32-C3 开发板可能需要修改固件中的引脚定义。

## 快速开始

### 1. 下载

从 [Releases](https://github.com/OFLIANG/DisplayHub/releases) 下载最新的 Windows 单文件版本。

### 2. 启动

运行 `DisplayHub.exe`，托盘会出现 DisplayHub 图标。

右键托盘：

```text
DisplayHub 设置
显示内容
打开控制网页
立即刷新
退出
```

### 3. 配置账号

打开设置：

- **DeepSeek**：填写 API Key 或使用环境变量
- **Codex**：读取本机 Codex 登录状态
- **墨墨背单词**：首次使用时按提示登录

### 4. 烧录固件

将空白 ESP32-C3 通过 USB 连接到电脑：

```text
设置 → 显示与固件 → 固件烧录
```

选择 COM 口，点击「烧录固件」。

烧录失败时：

> 请前往开源仓库获取 `esp32/DisplayHubFirmware` 源码，根据你的开发板型号和引脚定义自行适配并编译烧录。

仓库地址：

<https://github.com/OFLIANG/DisplayHub>

## 自定义模块

打开：

```text
设置 → 模块
```

可以修改：

- 每个模块的显示顺序（1–5）
- 每个场景的全局切换快捷键

保存后立即应用：

- 硬件场景顺序
- 托盘菜单顺序
- 网页控制页顺序
- 场景快捷键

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
dotnet publish src/DisplayHub/DisplayHub.csproj -c Release -r win-x64 --self-contained true
```

### 固件

需要 PlatformIO：

```powershell
cd esp32/DisplayHubFirmware
pio run
pio run --target upload
```

固件默认配置：

- ESP32-C3
- 4MB Flash
- DIO
- 40MHz
- `huge_app.csv` 分区

其他开发板请修改 `DisplayHubFirmware.ino` 顶部引脚定义后重新编译。

## 项目结构

```text
DisplayHub/
├─ src/DisplayHub/                 Windows 客户端
│  ├─ Modules/                     功能模块
│  │  ├─ ModuleHost.cs             模块生命周期与按键路由
│  │  └─ Maimemo/                  墨墨背单词模块
│  ├─ Scenes/                      场景数据与顺序
│  ├─ Bridge/                      USB / BLE / HTTP 连接
│  ├─ Services/                    快捷键、日志、设置
│  ├─ Tray/                        托盘与图标
│  ├─ Views/                       设置窗口
│  └─ Firmware/                    内置烧录固件
├─ esp32/DisplayHubFirmware/       ESP32 固件源码
├─ docs/                           文档与截图
└─ README.md
```

## 协议

PC 与设备之间使用紧凑 JSON：

```json
{"v":2,"op":"select","id":"clock"}
{"v":2,"op":"scene","id":"codex","p":"42%","m1":"5h"}
```

传输优先级由设置决定：

```text
USB CDC 921600
BLE GATT
HTTP / WiFi 2.4G
```

图片协议使用两张 1-bit 掩码，总大小 14400 字节，分块传输并双缓冲显示。

## 安全与隐私

- API Key 不写入日志
- DeepSeek Key 使用 Windows DPAPI 加密
- 不收集、不上传任何使用数据
- 固件烧录使用项目内置 `esptool`
- 墨墨登录信息保存在本机 WebView2 配置目录

## 常见问题

### 快捷键无效

- 检查设置中的场景快捷键是否与其他软件冲突
- 墨墨学习快捷键只在墨墨场景生效
- 设置窗口打开期间快捷键会暂时挂起

### 烧录失败

- 确认选择的是 ESP32-C3 的 COM 口
- 检查 USB 数据线是否支持数据传输
- 检查开发板引脚是否与固件默认定义一致
- 其他开发板请使用源码自行适配

### 设备连接不上

- 优先使用 USB 串口
- 无串口时检查 BLE 是否配对
- WiFi 模式需要填写设备 IP
- 托盘悬停可查看当前设备连接状态

## 贡献

欢迎提交 Issue 和 Pull Request。

开源仓库：

<https://github.com/OFLIANG/DisplayHub>

## 关于作者

- **Designed by LeongBro**
- GitHub：[@OFLIANG](https://github.com/OFLIANG)
- Logo：LuminaGoGo 小太阳

## License

MIT License。详见 [LICENSE](LICENSE)。
