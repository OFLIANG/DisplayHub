# Hardware preview assets

The four-scene image, clock-mode GIF and peak GIF are **firmware-faithful
renders**, not photos:

- Adafruit GFX 5×7 font data
- Same 240×240 coordinates and text sizes as `DisplayHubFirmware.ino`
- Real values fetched from the running `/api/state`
- Black theme palette

They are intentionally generated from the firmware layout so the README
matches what the panel draws. Panel brightness/color may vary slightly per
ST7789 module.

Real device photos can replace them later, but are not required.

## Files

```text
hardware-scenes.png        four scenes, 2×2
clock-modes.gif            tech / flip / analog
peak-banner.gif            PEAK / OFF banner
scene-switch.gif           real web page + firmware-rendered screen, side by side
web-control.png            real web page screenshot
settings.png               real Windows settings screenshot
leongbro-qr.png            personal website QR
douyin-demo-card.png       clickable demo-video card
```
