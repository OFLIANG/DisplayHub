<div align="center">

<img src="docs/assets/hardware-scenes.png" width="640" alt="DisplayHub 四种硬件场景" />

# DisplayHub

**一块 240×240 的小屏，显示你的 Codex 配额、DeepSeek 费用、北京时间和电脑状态。**

用托盘、全局快捷键、网页或手机随时切换；时钟支持科技数字、翻牌和机械表盘三种样式。

[![.NET](https://img.shields.io/badge/.NET-8.0-512BD4?logo=dotnet)](https://dotnet.microsoft.com/)
[![ESP32](https://img.shields.io/badge/ESP32--C3-Arduino-000000?logo=espressif)](https://www.espressif.com/)
[![Platform](https://img.shields.io/badge/Windows-10%20%2F%2011-0078D6?logo=windows)](https://www.microsoft.com/windows)
[![License](https://img.shields.io/badge/License-MIT-green.svg)](LICENSE)

[快速开始](#快速开始) · [硬件](#硬件) · [固件烧录](#固件烧录) · [从源码构建](#从源码构建) · [协议](#协议)

</div>

---

## 演示

### 网页点击 → 硬件同步

<a href="docs/assets/scene-switch.gif"><img src="docs/assets/scene-switch.gif" width="1000" alt="网页点击后硬件同步切换"></a>

> 左边是真实网页控制页，右边是按固件布局/实时数据渲染的 240×240 屏幕画面；点击卡片后两边同步切换。

### 三种时钟样式

<a href="docs/assets/clock-modes.gif"><img src="docs/assets/clock-modes.gif" width="420" alt="科技数字、翻牌、机械表盘"></a>

| 样式 | 说明 |
|---|---|
| 科技数字 | `HH:mm` + 秒数徽章 + 日期 + 星期 |
| 翻牌时钟 | 四张翻牌卡片，只显示时/分，不显示秒 |
| 机械表盘 | 时针、分针、秒针，无数字时间，保留日期/星期 |

### DeepSeek 峰谷提醒

<a href="docs/assets/peak-banner.gif"><img src="docs/assets/peak-banner.gif" width="300" alt="DeepSeek 峰谷提醒"></a>

工作日 **09:00–12:00**、**14:00–18:00** 为高峰（琥珀色 `PEAK`），其余时间为低谷（绿色 `OFF`），横幅附带对应起止时间。

---

## 功能

- **四种场景**：时钟/日期、电脑状态、DeepSeek 费用、Codex 配额
- **三种时钟**：科技数字 / 翻牌 / 机械表盘
- **局部刷新**：秒数徽章、表盘指针、翻牌卡片、余额卡片、CPU 卡片分别更新，不再整屏闪烁
- **峰谷提示**：按北京时间自动切换 `PEAK` / `OFF` 横幅
- **三端同步**：网页、电脑托盘、硬件 active 场景双向同步
- **四种输入**：托盘菜单、`Ctrl+Alt+1..4`、网页、板载 BOOT 键
- **USB 串口优先**：自动检测 COM 口；没有串口时回退 BLE，再回退 HTTP
- **手机二维码**：设置窗口生成局域网地址二维码
- **内置固件烧录**：软件自带 `esptool` 和固件，空白 ESP32-C3 可直接烧录
- **每用户独立凭据**：不内置任何人的 API Key，Key 使用 Windows DPAPI 加密
- **北京时间**：固定 UTC+8，SNTP 校时，不依赖电脑本地时区

---

## 0.3.0：低功耗 / 低占用

0.3.0 在不减少任何功能的前提下，重点优化了后台资源：

| 指标 | 0.2.0 | 0.3.0 | 变化 |
|---|---:|---:|---:|
| 空闲 CPU | 0.23% | 0.05% | **-78%** |
| 工作集内存 | 777.9 MB | 174.8 MB | **-78%** |
| 私有内存 | 697.2 MB | 96.1 MB | **-86%** |
| 线程数 | 96 | 38 | **-60%** |

主要改动：

- 托盘常驻进程改用 **WPF 软件渲染**，不再加载 D3D/GPU 驱动栈
- 场景数据按当前可见场景调度：时钟 1 秒 / 后台 5 秒，系统 2 秒 / 后台 10 秒
- DeepSeek 余额当前场景 30 秒、后台 60 秒；Codex 配额 30 秒
- 只即时推送当前场景；后台每 60 秒同步一次其余场景，串口/BLE 写入大幅减少
- 默认关闭并发 GC，减少后台线程和内存抖动
- 所有功能（四场景、三时钟、网页、托盘、快捷键、BOOT、串口/BLE/HTTP、烧录）保持不变

完整测试方法与原始数据见 [docs/PERFORMANCE.md](docs/PERFORMANCE.md)。

### 0.3.1：电脑关机后，时钟继续走

- 设备收到最后一次北京时间后，会在 ESP32 本地继续走时
- PC 关闭、USB 串口断开、BLE 断开后，时钟/日期/星期仍持续更新
- 串口或 BLE 重连后，PC 会重新校准设备时间
- 如果设备配置过 Wi-Fi，断网/重启后会自动尝试 NTP（`ntp.aliyun.com`）
- 设备完全断电且没有 Wi-Fi 时，ESP32-C3 没有独立 RTC 电池，时间无法跨断电保持；需要外部 RTC 或重新连接 PC

验证方式：设备同步后关闭 PC 程序，等待数秒，通过串口 `time` 查询：

```text
TIME 1795957657 13:07 2026-11-29 SUNDAY 37
TIME 1795957663 13:07 2026-11-29 SUNDAY 43
```

---

## 界面

### 网页控制

<img src="docs/assets/web-control.png" width="900" alt="网页控制界面" />

### 托盘设置 / 二维码 / 固件烧录

<img src="docs/assets/settings.png" width="420" alt="DisplayHub 设置窗口" />

> 硬件画面按固件同一套 Adafruit 5×7 字体、坐标和实时数据渲染，用于展示实际布局；不是桌面照片。实际面板颜色/亮度会因屏幕个体略有差异。

---

## 硬件

| 项目 | 说明 |
|---|---|
| MCU | ESP32-C3（4MB Flash） |
| 屏幕 | ST7789 240×240 SPI |
| SCLK | GPIO20 |
| MOSI | GPIO21 |
| DC | GPIO13 |
| RST | GPIO12 |
| BL | GPIO1 |
| BOOT | GPIO9（按下松开循环场景） |

BLE：

```text
Service       6f4d0001-9c8f-4c2a-9f12-000000000001
Write         6f4d0002-9c8f-4c2a-9f12-000000000002
State notify  6f4d0003-9c8f-4c2a-9f12-000000000003
```

> 固件按以上引脚和 240×240 ST7789 编译；不同屏幕/引脚需要自行修改并重新编译。

---

## 快速开始

### 1. 下载

从 [Releases](../../releases) 下载 `DisplayHub-*-win-x64.zip`，解压后运行：

```text
DisplayHub.exe
```



程序没有主窗口，启动后驻留系统托盘。**左键单击托盘图标打开设置**，右键打开菜单。

> 单文件自包含，不需要安装 .NET 运行时。

### 2. 配置自己的账号

软件**不包含任何人的 API Key**。首次使用在设置里配置：

#### DeepSeek

- 选择「使用我输入的 API Key」
- 粘贴自己的 Key
- 点击「保存 Key」→「测试余额」

Key 使用 Windows DPAPI 加密，保存到：

```text
%APPDATA%\DisplayHub\credentials.json
```

也可以使用环境变量 `DEEPSEEK_API_KEY`。

「仅本机迁移：DeepSeekCost 旧配置」只读取本机旧文件，**不会随软件分发**；其他电脑没有该文件，无法读取你的余额。

#### ChatGPT / Codex

Codex 的 5 小时/周额度来自本机 Codex 的 **ChatGPT 登录**，不是 OpenAI API Key。

- 安装 Codex
- 设置里点击「打开 Codex 登录」
- 按浏览器/设备码提示完成登录

API Key 不能读取 Codex 套餐额度。

### 3. 打开网页 / 手机控制

- 托盘菜单 →「打开控制网页」
- 设置窗口 →「打开控制网页」
- 设置窗口内显示局域网 URL 和二维码

手机与电脑需在同一 Wi-Fi；首次可能需要在 Windows 防火墙放行 **TCP 5090**。

网页地址：`http://<电脑局域网IP>:5090`

### 4. 烧录空白板

设置窗口底部：

1. USB 插入空白 ESP32-C3
2. 点击「刷新端口」，选择 COM 口
3. 点击「烧录固件」，确认

软件内置 `esptool.exe` 和 `DisplayHubFirmware.bin`，不需要安装 Arduino/PlatformIO/Python。

烧录期间不要断电；烧录前软件会自动暂停 USB 串口通道。

---

## 数据来源

| 数据 | 来源 | 说明 |
|---|---|---|
| DeepSeek 余额 | `GET https://api.deepseek.com/user/balance` | 当前场景 30 秒、后台 60 秒查询，不消耗 token |
| DeepSeek 今日/累计 | 本机 DSH 会话 + 公开列表价 | 估算值，不是发票金额 |
| Codex 配额 | 本机 `codex app-server` RPC | 使用 ChatGPT 登录态 |
| 时钟 | 固定 UTC+8 + SNTP | 当前场景 1 秒、后台 5 秒更新，局部刷新 |
| CPU/内存/网络 | Windows 系统 API | 当前场景 2 秒、后台 10 秒采样 |

DeepSeek 官方没有公开的按天消费明细接口，因此「今日/累计」是本机 DSH 调用的价格折算。

---

## 架构

```mermaid
flowchart LR
    A[Codex app-server] --> S[SceneStore]
    B[DSH sessions] --> S
    B2[DeepSeek /user/balance] --> S
    C[BeijingClock / NTP] --> S
    D[System metrics] --> S

    S --> P[ScenePusher]
    P -->|USB Serial| E[ESP32-C3]
    P -->|BLE| E
    P -->|HTTP| E

    W[Web UI :5090] --> S
    E -->|STATE notify| S
    T[WPF Tray] --> S
    S --> T
```

- **SceneStore**：唯一状态源，保存四个场景的当前值
- **ScenePusher**：串口 → BLE → HTTP 自动选择；只即时推送当前场景，后台每 60 秒同步其余场景
- **设备状态通知**：BOOT 切换后设备主动上报，电脑和网页在 1 秒内更新
- **局部刷新协议**：每个场景字段变化时只更新对应区域

---

## 从源码构建

### Windows 客户端

要求：Windows 10/11 + .NET 8 SDK。

```powershell
git clone https://github.com/OFLIANG/DisplayHub.git
cd DisplayHub

dotnet build src\DisplayHub\DisplayHub.csproj -c Debug
dotnet publish src\DisplayHub\DisplayHub.csproj -c Release -o dist
```

或直接打包：

```powershell
.\package.ps1
```

输出：

```text
dist\DisplayHub.exe
dist\DisplayHub-0.3.1-win-x64.zip
```

### 固件

使用 Arduino CLI + ESP32 core 3.3.11：

```powershell
arduino-cli compile `
  --fqbn "esp32:esp32:esp32c3:CDCOnBoot=cdc,FlashMode=dio,FlashFreq=40,PartitionScheme=huge_app" `
  --output-dir build esp32\DisplayHubFirmware

arduino-cli upload -p COM3 `
  --fqbn "esp32:esp32:esp32c3:CDCOnBoot=cdc,FlashMode=dio,FlashFreq=40,PartitionScheme=huge_app" `
  --input-dir build
```

需要库：

```text
Adafruit ST7735 and ST7789 Library
Adafruit GFX Library
Adafruit BusIO
ArduinoJson
NimBLE-Arduino
```

> 固件使用 `huge_app` 分区（3MB APP），否则场景布局会超过默认 1.2MB 分区。  
> 推荐优先使用软件内置的烧录按钮，避免工具链差异。

---

## 协议

场景包（串口/BLE/HTTP 相同）：

```json
{"v":2,"op":"scene","id":"deepseek","p":"9.09","u":"CNY","m1":"2.01","m2":"103.74","pt":"12:00-14:00"}
```

切换：

```json
{"v":2,"op":"select","id":"clock"}
```

显示方向：

```json
{"v":2,"op":"display","rot":3,"mx":0,"my":0}
```

风格：

```json
{"v":2,"op":"theme","theme":"black"}
```

设备上报：

```json
STATE {"v":2,"op":"state","id":"clock"}
```

字段：

| 字段 | 含义 |
|---|---|
| `p` | 主数值/时间 |
| `u` | 单位 |
| `m1..m3` | 副指标 |
| `s` | 状态（`online`/`!`/`error`…） |
| `f` | 页脚 |
| `pt` | 峰谷时段 |
| `pk` | 1 = 高峰 |
| `cm` | 时钟样式（`flip`/`analog`，空 = tech） |

---

## 项目结构

```text
DisplayHub/
├─ src/DisplayHub/
│  ├─ Bridge/          # BLE / 串口 / HTTP / 设置
│  ├─ Codex/           # app-server RPC
│  ├─ DeepSeek/        # 余额、DSH 用量、价格
│  ├─ Providers/       # 场景数据提供者
│  ├─ Scenes/          # SceneStore / ScenePusher / 协议
│  ├─ Services/        # 时钟、凭据、日志、固件烧录
│  ├─ Tray/            # WPF 托盘
│  ├─ Views/           # 设置窗口
│  ├─ Web/             # 本地网页控制
│  ├─ Firmware/        # 内置固件镜像
│  └─ Tools/           # 内置 esptool
├─ esp32/DisplayHubFirmware/  # Arduino 固件
├─ docs/assets/        # README 图片/GIF
├─ package.ps1
└─ README.md
```

---

## 安全与隐私

- **不内置任何 API Key**；每个用户使用自己的 Key
- Key 使用 Windows DPAPI（当前用户）加密保存
- 没有中转服务器；余额请求从本机直接发往 `api.deepseek.com`
- 网页监听 `0.0.0.0:5090`，没有登录鉴权，只建议在可信局域网使用
- 如果 Key 曾在聊天、截图或公开仓库中出现，请立即到 DeepSeek 控制台轮换
- 不要把 `%APPDATA%\DisplayHub\credentials.json` 或 `%APPDATA%\DeepSeekCost\settings.json` 提交到 Git

---

## 作者 / 硬件购买 / 实拍演示

<table>
<tr>
<td width="55%" valign="top">

**梁超 · LeongBro**

- 个人网站：<https://idcard.leongbro.top/>
- 抖音：<https://v.douyin.com/c8o5yQy9jws/>
- GitHub：<https://github.com/OFLIANG>

需要购买已组装好的硬件、屏幕或定制外壳，可以通过个人网站里的联系方式联系我。

<a href="https://v.douyin.com/c8o5yQy9jws/">
  <img src="docs/assets/douyin-demo-card.png" width="420" alt="实拍演示视频 → 打开抖音" />
</a>

<img src="docs/assets/douyin-video-qr.png" width="150" alt="演示视频抖音二维码" />

**扫码看这条抖音：工作空档在自制开发板上捣鼓的小玩意**

> GitHub README 不支持直接内嵌抖音播放器；点击上方卡片或扫码会跳转到抖音观看实拍视频。

</td>
<td width="45%" align="center" valign="top">

<img src="docs/assets/leongbro-qr.png" width="200" alt="LeongBro 个人网站二维码" />

**扫码访问个人网站**

</td>
</tr>
</table>

---

## 常见问题

**BLE 搜不到 / 总断开？**  
优先使用 USB 串口；软件会自动检测并优先走串口。Windows BLE 栈在部分机器上会残留连接，必要时拔插开发板或重启蓝牙。

**手机打不开网页？**  
确认同一 Wi-Fi、电脑防火墙放行 TCP 5090，并检查设置里的二维码 URL 是否为局域网 IP（不是 `127.0.0.1`）。

**Codex 显示 OFFLINE / SIGN IN？**  
本机 Codex 未登录或 app-server 不可用；点击设置里的「打开 Codex 登录」。

**烧录失败？**  
确认选择的是 ESP32-C3 的 COM 口、没有被串口监视器占用、USB 线支持数据传输。

**屏幕闪烁？**  
当前版本已按区域刷新；如果仍闪烁，请提供场景名和区域，方便继续拆分刷新范围。

---

## 模块化扩展

后续功能以独立 `IDisplayModule` 模块接入：

- 每个模块独立启停、独立取消令牌、故障隔离
- 不直接修改 `SceneStore`，通过场景发布接口输出
- 热键、网页路由、设备事件由模块宿主统一注册
- 固件只认通用 `study` 场景和语义按键，不绑定具体品牌
- 禁用某个模块不影响时钟、系统、DeepSeek、Codex 和烧录

第一个模块设计：[墨墨背单词联动模块](docs/modules/MAIMEMO_MODULE.md)。

---

## Roadmap

- [ ] **墨墨背单词联动模块（0.4.0）**：最终方案见 [MAIMEMO_FINAL_PLAN.md](docs/modules/MAIMEMO_FINAL_PLAN.md)
- [ ] 自定义主题/配色
- [ ] 多设备管理
- [ ] 历史曲线与每日用量图
- [ ] 45° 软件旋转（全息效果）
- [ ] OpenAI 组织账单用量（可选）
- [ ] Linux/macOS 托盘端

---

## 贡献

欢迎 Issue / PR：

1. Fork
2. 新建分支 `feature/xxx`
3. 提交前运行 `dotnet build`
4. 提交 PR，附上截图或 GIF

---

## License

[MIT](LICENSE)

第三方组件（esptool GPL-2.0、QRCoder、ArduinoJson、NimBLE、Adafruit 等）见 [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)。

---

<div align="center">

如果这个项目对你有帮助，欢迎点一个 ⭐ Star。

</div>
