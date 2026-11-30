<div align="center">

<img src="docs/assets/displayhub-logo.png" width="96" alt="DisplayHub Logo" />

<img src="docs/assets/hardware-scenes.png" width="720" alt="DisplayHub hardware scenes" />

# DisplayHub

[简体中文](README.md) · **English**

> Switch language at the top: English / 简体中文

**A 240×240 desktop display for Codex quota, DeepSeek cost, Beijing time, PC status and Maimemo vocabulary.**

Windows tray app + ESP32-C3 firmware, connected over USB CDC, BLE or 2.4G WiFi.

[![.NET](https://img.shields.io/badge/.NET-8.0-512BD4?logo=dotnet)](https://dotnet.microsoft.com/)
[![ESP32](https://img.shields.io/badge/ESP32--C3-Arduino-000000?logo=espressif)](https://www.espressif.com/)
[![Platform](https://img.shields.io/badge/Windows-10%20%2F%2011-0078D6?logo=windows)](https://www.microsoft.com/windows)
[![Release](https://img.shields.io/badge/version-1.0.0-0F766E)](https://github.com/OFLIANG/DisplayHub/releases)
[![License](https://img.shields.io/badge/License-PolyForm%20Noncommercial-blue.svg)](LICENSE)

> Source-available under **PolyForm Noncommercial 1.0.0**. Personal and non-commercial use is allowed; commercial use is not.

</div>

---

## Features

| Module | Capability |
|---|---|
| Clock / date | Beijing time, date, weekday; tech digital, flip and analog clock |
| PC status | CPU, memory and network status |
| DeepSeek cost | Balance, usage and peak/off-peak banner |
| Codex quota | 5-hour / weekly quota and remaining percentage |
| Maimemo | Word, phonetic, definition, progress and rating markers |
| About | Branded about screen with Logo, author and GitHub |

### Modular design

- Each feature can be activated independently
- Maimemo shortcuts are registered only in the Maimemo scene and released on exit
- Scene display order is customizable
- Every scene has its own configurable global shortcut
- `Ctrl+Alt+>` cycles to the next module
- Scene order is applied to the device, tray and web control page
- Shortcuts are edited directly in the settings page, without a separate popup

### Maimemo module

- Hidden WebView2 login and automatic study page navigation
- Reads the current word and syncs it to the display
- Reveal, know, vague, forget, familiar and previous-word actions
- Rating circle only appears when returning to a word rated in this session
- Familiar uses a small boxed `熟知` label, no coloured dot
- Long words wrap, the phonetic stays on one line and auto-scales
- Chinese definition is kept visible
- Web audio is muted by default and can be unmuted in settings
- Manually shown background window stays open until the user closes it
- Manual and automatic study share the same WebView2 login

### Connection modes

- Auto: USB serial first, then BLE / WiFi
- USB serial only
- BLE only
- WiFi / HTTP only
- Without USB, BLE waits for pairing and the device uses its saved 2.4G WiFi

### Tray and settings

- Settings grouped as Main / Modules / Maimemo / Data sources / Display & firmware / About
- Shortcut recording and manual input
- Duplicate shortcuts are moved to the last edited field
- Restore default settings, default shortcuts and default module order
- Tray icon no longer shows the Codex percentage
- Tray tooltip shows only device connection status
- Built-in firmware flashing, serial log and QR code
- Flash failure hint points to the open-source firmware

### Privacy

- No API keys are bundled
- DeepSeek key is encrypted with Windows DPAPI
- Codex quota is read from the local Codex login
- Maimemo login is stored in the local WebView2 profile
- No usage data is collected or uploaded

---

## Demo

### Web click → hardware sync

<a href="docs/assets/scene-switch.gif"><img src="docs/assets/scene-switch.gif" width="1000" alt="Web click and hardware sync" /></a>

### Three clock styles

<a href="docs/assets/clock-modes.gif"><img src="docs/assets/clock-modes.gif" width="460" alt="Tech digital, flip and analog clocks" /></a>

| Style | Description |
|---|---|
| Tech digital | `HH:mm` + seconds badge + date + weekday |
| Flip clock | Four flip cards, hour and minute only |
| Analog | Hour, minute and second hands with date and weekday |

### DeepSeek peak banner

<a href="docs/assets/peak-banner.gif"><img src="docs/assets/peak-banner.gif" width="360" alt="DeepSeek peak banner" /></a>

Weekdays **09:00–12:00** and **14:00–18:00** use the amber `PEAK` banner; other times use the green `OFF` banner.

### Web control page

![Web control page](docs/assets/web-control.png)

### Windows settings

![Settings - main](docs/assets/settings-main.png)

### Module order and scene shortcuts

![Module order and scene shortcuts](docs/assets/settings-modules.png)

### Maimemo settings

![Maimemo settings](docs/assets/settings-maimemo.png)

### Hardware about screen

<p align="center">
  <img src="docs/assets/hardware-about.png" width="300" alt="Hardware about screen" />
</p>

### Windows about page

![Windows about page](docs/assets/settings-about.png)

### Data sources and firmware

<img src="docs/assets/settings-data.png" width="760" alt="Data source settings" />

<img src="docs/assets/settings-display.png" width="760" alt="Display and firmware settings" />

### Maimemo vocabulary

<p align="center">
  <img src="docs/assets/maimemo-prompt.png" width="260" alt="Maimemo prompt" />
  <img src="docs/assets/maimemo-answer.png" width="260" alt="Maimemo answer" />
</p>

<p align="center">
  <a href="docs/assets/maimemo-demo.gif">
    <img src="docs/assets/maimemo-demo.gif" width="420" alt="Maimemo animation" />
  </a>
</p>

- Word card synchronized with the Windows app
- Phonetic, definition, progress and rating colours
- Rating marker only when returning to a previously rated word
- Familiar is a small `熟知` label
- Long words wrap and the phonetic stays on one line
- Chinese definition has priority

---

## Hardware

Default target:

- **MCU**: ESP32-C3
- **Display**: ST7789 240×240 SPI
- **Connection**: USB CDC / BLE / 2.4G WiFi
- **Flash**: 4MB
- **Partition**: `huge_app.csv`

Default pins:

| Signal | GPIO |
|---|---:|
| SCLK | 20 |
| MOSI | 21 |
| DC | 13 |
| RST | 12 |
| CS | -1 |
| BL | 1 |
| BOOT | 9 |

> Other ESP32-C3 boards may require changing the pin definitions and rebuilding the firmware.

---

## Quick start

### 1. Download

Download `DisplayHub-1.0.0-win-x64.zip` from [Releases](https://github.com/OFLIANG/DisplayHub/releases).

Unzip and run `DisplayHub.exe`. The tray icon appears.

### 2. Open settings

Right-click the tray icon → `DisplayHub 设置`.

Configure:

- ESP32 IP (required for WiFi / HTTP)
- Connection mode
- DeepSeek API key
- Codex login
- Maimemo login

### 3. Flash firmware

Connect the ESP32-C3 over USB:

```text
Settings → Display & firmware → Flash firmware
```

Select the COM port and click **Flash firmware**.

If flashing fails, use the firmware source in `esp32/DisplayHubFirmware` and adapt the pins for your board.

### 4. Start using

After flashing, the device reconnects automatically and the current scene is pushed.

---

## Firmware

The settings page includes:

- Firmware binary
- `esptool`
- COM port refresh
- Flash log

Firmware version: **1.0.0**

Flash parameters:

```text
ESP32-C3
4MB Flash
DIO
40MHz
0x0
```

---

## Custom modules

Open:

```text
Settings → Modules
```

You can change:

- Module display order (1–5)
- Global scene switching shortcut for each scene

Defaults:

```text
Ctrl+Alt+1  Clock
Ctrl+Alt+2  PC status
Ctrl+Alt+3  DeepSeek
Ctrl+Alt+4  Codex
Ctrl+Alt+5  Maimemo
```

Next module:

```text
Ctrl+Alt+>
```

Individual shortcuts remain available.

Changes are applied immediately to:

- Device scene order
- Tray menu
- Web control page
- Scene shortcuts

---

## Default Maimemo shortcuts

```text
Reveal          Ctrl+Space
Know            Ctrl+Right
Vague           Ctrl+Down
Forget          Ctrl+Left
Familiar        Ctrl+End
Previous word   Ctrl+Up
Show/hide web   Ctrl+O
```

Maimemo shortcuts exist only while the Maimemo scene is active.

---

## Build from source

### Windows client

Requirements:

- Windows 10 / 11
- .NET 8 SDK

```powershell
git clone https://github.com/OFLIANG/DisplayHub.git
cd DisplayHub
dotnet build src/DisplayHub/DisplayHub.csproj -c Release
```

Publish a self-contained single file:

```powershell
dotnet publish src/DisplayHub/DisplayHub.csproj `
  -c Release `
  -r win-x64 `
  --self-contained true
```

Or run:

```powershell
.\package.ps1 -Version 1.0.0
```

### Firmware

Requirements: PlatformIO.

```powershell
cd esp32/DisplayHubFirmware
pio run
pio run --target upload
```

Configuration:

```ini
platform = espressif32@8.0.0
board = esp32-c3-devkitm-1
framework = arduino
board_build.flash_mode = dio
board_build.f_flash = 40000000L
board_build.partitions = huge_app.csv
```

USB CDC must be enabled:

```ini
build_flags =
    -DARDUINO_USB_MODE=1
    -DARDUINO_USB_CDC_ON_BOOT=1
```

### Logo and about screen

The about Logo is a vector source exported to 1-bit XBM:

```text
docs/assets/luminagogo-logo.svg
esp32/DisplayHubFirmware/luminagogo-logo.svg
esp32/DisplayHubFirmware/about_logo.h
esp32/DisplayHubFirmware/export_logo.py
```

Regenerate:

```powershell
cd esp32/DisplayHubFirmware
python export_logo.py
```

The script renders the SVG at 150×150 and packs it as MSB-first XBM with 19-byte row stride.

---

## Architecture

```text
DisplayHub/
├─ src/DisplayHub/                Windows client
│  ├─ Modules/                    Feature modules
│  │  ├─ ModuleHost.cs            Module lifecycle and key routing
│  │  └─ Maimemo/                 Maimemo module
│  ├─ Scenes/                     Scene data, order and shortcuts
│  ├─ Bridge/                     USB / BLE / HTTP
│  ├─ Services/                   Shortcuts, settings, logging
│  ├─ Tray/                       Tray icon and menus
│  ├─ Views/                      Settings window
│  └─ Firmware/                   Bundled firmware
├─ esp32/DisplayHubFirmware/      Firmware source
├─ docs/                          Documentation and screenshots
├─ dist/                          Local packaging output
└─ README.md
```

Module boundaries:

```text
SceneStore       scene state
ModuleHost       activates only the current scene module
MaimemoModule    Maimemo lifecycle, images and keys
ShortcutService  registers Maimemo shortcuts only in its scene
HotkeyService    scene hotkeys and Ctrl+Alt+> cycling
ScenePusher      sends data using the selected connection mode
```

---

## Protocol

PC ↔ device uses compact JSON.

Select scene:

```json
{"v":2,"op":"select","id":"clock"}
```

Scene payload:

```json
{"v":2,"op":"scene","id":"codex","p":"42%","m1":"5h"}
```

Transport priority:

```text
USB CDC 921600
BLE GATT
HTTP / 2.4G WiFi
```

Maimemo cards use two 1-bit masks, 14400 bytes in total, transferred in chunks with double buffering.

Hardware about page:

```json
{"v":2,"op":"select","id":"about"}
```

---

## Security and privacy

- API keys are never logged
- DeepSeek key is encrypted with Windows DPAPI
- No usage data is collected or uploaded
- Flashing uses the bundled `esptool`
- Maimemo login stays in the local WebView2 profile
- All network requests originate from the user's PC

See [SECURITY.md](SECURITY.md).

---

## FAQ

### Shortcuts do not work

- Check for conflicts with other applications
- Maimemo shortcuts work only in the Maimemo scene
- Shortcuts are suspended while the settings window is open
- `Ctrl+Alt+>` means holding Ctrl, Alt and Shift, then pressing `.`

### Serial port cannot open

- Select the ESP32-C3 COM port
- Make sure the firmware has USB CDC enabled
- Use a USB data cable, not charge-only
- Wait for the device to restart after flashing

### Flashing fails

- Check the COM port
- Check the board pins against the firmware defaults
- Adapt the source for other boards
- Read the flash log in settings

### Device does not connect

- Prefer USB serial
- Check BLE pairing when USB is absent
- WiFi / HTTP mode needs a device IP
- Hover the tray icon to see connection status

---

## Author

<div align="center">

<img src="docs/assets/luminagogo-logo-dark.png" width="180" alt="LuminaGoGo" />

**LuminaGoGo**

**Designed by LeongBro**

GitHub: [@OFLIANG](https://github.com/OFLIANG)

Repository: <https://github.com/OFLIANG/DisplayHub>

</div>

---

## Contributing

Issues and pull requests are welcome. See [CONTRIBUTING.md](CONTRIBUTING.md).

## License

**PolyForm Noncommercial License 1.0.0**

- Source-available for personal study, research, education and non-commercial projects
- **Commercial use is prohibited**
- Commercial use requires a separate written license
- This is not an OSI-approved open-source license

Required Notice:

```text
Copyright (c) 2026 LeongBro / OFLIANG
https://github.com/OFLIANG/DisplayHub
```

See [LICENSE](LICENSE).

## Third-party notices

See [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).

---

[简体中文](README.md) · **English**
