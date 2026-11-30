#include <SPI.h>
#include <WiFi.h>
#include <WebServer.h>
#include <DNSServer.h>
#include <Preferences.h>
#include <Adafruit_GFX.h>
#include <Adafruit_ST7789.h>
#include <ArduinoJson.h>
#include <NimBLEDevice.h>
#include <time.h>
#include "about_logo.h"

#define SCREEN_WIDTH 240
#define SCREEN_HEIGHT 240

#define TFT_SCLK 20
#define TFT_MOSI 21
#define TFT_DC   13
#define TFT_RST  12
#define TFT_CS   -1
#define TFT_BL   1

#define BLE_DEVICE_NAME "DisplayHub"
#define BLE_SERVICE_UUID "6f4d0001-9c8f-4c2a-9f12-000000000001"
#define BLE_USAGE_UUID "6f4d0002-9c8f-4c2a-9f12-000000000002"
#define BLE_STATE_UUID "6f4d0003-9c8f-4c2a-9f12-000000000003"
#define FIRMWARE_VERSION "1.0.0"
#define BOOT_PIN 9
#define MAX_SCENES 8

Adafruit_ST7789 display(TFT_CS, TFT_DC, TFT_RST);
WebServer server(80);
DNSServer dnsServer;
Preferences preferences;

const byte DNS_PORT = 53;
const char* WIFI_PREF_NAMESPACE = "codexbridge";
const char* SETUP_AP_SSID = "EchoMelonCod-Setup";
const char* SETUP_AP_PASSWORD = "12345678";

// Quota state
int fiveHourRemaining = 0;
int weeklyRemaining = 0;
int fiveHourUsed = 0;
int weeklyUsed = 0;
String fiveHourStatus = "starting";
String weeklyStatus = "starting";
String fiveHourReset = "--";
String weeklyReset = "--";
String fiveHourLabel = "5H";
String weeklyLabel = "7D";
String lastRefresh = "--:--";
String planName = "Codex";
String overallStatus = "starting";
bool displayReady = false;
bool configPortalActive = false;
bool serverStarted = false;
bool routesRegistered = false;
bool dnsServerStarted = false;
bool bleConnected = false;
bool restartAdvertising = false;
bool wifiEnabled = false;

struct SceneData {
  String id;
  String p;
  String u;
  String m1;
  String m2;
  String m3;
  String s;
  String f;
  String cm;
  String pt;
  bool peak;
  bool valid;
};

SceneData scenes[MAX_SCENES];
int sceneCount = 0;
String activeScene = "clock";
NimBLECharacteristic* stateCharacteristic = nullptr;
uint8_t displayRotation = 3;
bool mirrorX = false;
bool mirrorY = false;
bool blackTheme = false;
bool sceneDirty = false;
bool clockDirty = false;
bool partialDirty = false;
bool clockInitialized = false;
String renderedSceneId;
String lastClockP, lastClockM1, lastClockM2, lastClockM3, lastClockMode;

// Maimemo study card is rendered on the PC (Chinese fonts live there) and
// sent as a 240x240 1-bit bitmap. 7200 bytes = 30 bytes per row.
#define STUDY_MASK_BYTES 7200
#define STUDY_IMAGE_BYTES 14400
#define STUDY_IMAGE_CHUNK 512
static uint8_t studyImageA[STUDY_IMAGE_BYTES];
static uint8_t studyImageB[STUDY_IMAGE_BYTES];
static uint8_t* studyImage = studyImageA;
static uint8_t* studyImageReceive = studyImageB;
bool studyImageValid = false;
bool studyImageReceiving = false;
uint16_t studyImageExpected = 0;
uint16_t studyImageReceived = 0;
uint32_t studyImageSeq = 0;
String studyPhase = "prompt";
String studyRating = "";
int studyDotX = 0;
int studyDotY = 64;

// Gradient LUT for progress bar (216 entries, #35C977 -> #18A65B)
uint16_t gradientLut[216];

const char* wifiStatusText(wl_status_t status);
bool connectWiFi(unsigned long timeoutMs = 30000);
void startConfigPortal(String reason = "No WiFi config");
void setupBle();
void startBleAdvertising();
void applySceneJson(String body);
void drawActiveScene();
void updateScenePartial();
void cycleScene();
void notifyActiveScene();
void applyDisplayJson(String body);
void applyThemeJson(String body);
void applyTheme();
void applyDisplayTransform();
void loadDisplayTransform();
void saveDisplayTransform();

// ===== Color helpers =====

uint16_t rgb565(uint8_t r, uint8_t g, uint8_t b) {
  return ((r & 0xF8) << 8) | ((g & 0xFC) << 3) | (b >> 3);
}

uint16_t lerp565(uint16_t c1, uint16_t c2, float t) {
  uint8_t r1 = (c1 >> 11) & 0x1F;
  uint8_t g1 = (c1 >> 5) & 0x3F;
  uint8_t b1 = c1 & 0x1F;
  uint8_t r2 = (c2 >> 11) & 0x1F;
  uint8_t g2 = (c2 >> 5) & 0x3F;
  uint8_t b2 = c2 & 0x1F;
  uint8_t r = r1 + (r2 - r1) * t;
  uint8_t g = g1 + (g2 - g1) * t;
  uint8_t b = b1 + (b2 - b1) * t;
  return (r << 11) | (g << 5) | b;
}

void buildGradientLut() {
  uint16_t start = rgb565(34, 197, 94);    // #22C55E 亮绿
  uint16_t end = rgb565(21, 128, 61);      // #15803D 深绿
  for (int i = 0; i < 216; i++) {
    gradientLut[i] = lerp565(start, end, (float)i / 215.0f);
  }
}

// Palette - 浅色背景
uint16_t COLOR_BG = rgb565(241, 245, 249);     // #F1F5F9 浅灰白背景
uint16_t COLOR_CARD = rgb565(255, 255, 255);   // #FFFFFF 白色卡片
uint16_t COLOR_TEXT = rgb565(15, 23, 42);      // #0F172A 深色主文字
uint16_t COLOR_DIM = rgb565(100, 116, 139);    // #64748B 中灰次要文字
uint16_t COLOR_GREEN = rgb565(22, 163, 74);    // #16A34A 绿色
uint16_t COLOR_AMBER = rgb565(217, 119, 6);    // #D97706 琥珀
uint16_t COLOR_RED = rgb565(220, 38, 38);      // #DC2626 红色
uint16_t COLOR_BLUE = rgb565(37, 99, 235);     // #2563EB 蓝色

// Requested mapping: 认识=亮绿, 模糊=亮蓝, 忘记=亮红.
// Raw values are R/B-compensated for this panel's BGR color order.
uint16_t COLOR_MARK_KNOW = rgb565(118, 230, 0);   // displays bright green
uint16_t COLOR_MARK_VAGUE = rgb565(255, 176, 0);  // displays bright blue
uint16_t COLOR_MARK_FORGET = rgb565(68, 23, 255); // displays bright red

uint16_t percentColor(int percent) {
  if (percent >= 60) return COLOR_GREEN;
  if (percent >= 30) return COLOR_AMBER;
  return COLOR_RED;
}

int textWidth(String text, int textSize = 1) {
  return text.length() * 6 * textSize;
}

String compactReset(String reset) {
  int spaceIndex = reset.indexOf(' ');
  if (spaceIndex > 0) {
    return reset.substring(0, spaceIndex);
  }
  return reset;
}

// ===== Drawing =====

void drawGradientBar(int x, int y, int w, int h, int percent) {
  percent = constrain(percent, 0, 100);
  // 浅灰轨道
  display.fillRoundRect(x, y, w, h, h / 2, COLOR_DIM);
  // 内部白色底
  display.fillRoundRect(x + 1, y + 1, w - 2, h - 2, (h - 2) / 2, COLOR_CARD);
  if (percent == 0) return;
  int fillW = (w - 4) * percent / 100;
  if (fillW < 1) return;
  // 渐变填充
  for (int i = 0; i < fillW; i++) {
    int lutIdx = (int)((float)i / (w - 4) * 215.0f);
    if (lutIdx < 0) lutIdx = 0;
    if (lutIdx > 215) lutIdx = 215;
    display.drawFastVLine(x + 2 + i, y + 2, h - 4, gradientLut[lutIdx]);
  }
}

void drawMiniCard(int x, int y, int w, int h, String label, int remaining) {
  // 白色卡片背景 + 浅灰边框
  display.fillRoundRect(x, y, w, h, 6, COLOR_CARD);
  display.drawRoundRect(x, y, w, h, 6, COLOR_DIM);
  // Label
  display.setTextSize(2);
  display.setTextColor(COLOR_DIM);
  display.setCursor(x + 8, y + 4);
  display.print(label);
  // Big percentage
  String pct = String(remaining) + "%";
  display.setTextSize(3);
  display.setTextColor(percentColor(remaining));
  int pctW = textWidth(pct, 3);
  display.setCursor(x + (w - pctW) / 2, y + 24);
  display.print(pct);
}

void drawHeader() {
  display.setTextSize(2);
  display.setTextColor(COLOR_TEXT);
  display.setCursor(12, 6);
  display.print("Codex");

  String refresh = lastRefresh;
  int rw = textWidth(refresh, 2);
  display.setCursor(SCREEN_WIDTH - rw - 12, 6);
  display.setTextColor(COLOR_DIM);
  display.print(refresh);

  display.drawFastHLine(12, 28, SCREEN_WIDTH - 24, COLOR_DIM);
}

// Adafruit_GFX's default font only contains ASCII. Keep all on-device
// status text ASCII; the desktop UI provides the localized explanation.
const char* statusTextFor(const String& status) {
  if (status == "online") return "ONLINE";
  if (status == "signed_out") return "SIGN IN REQUIRED";
  if (status == "not_installed") return "CODEX NOT FOUND";
  if (status == "stale") return "STALE";
  if (status == "error") return "OFFLINE";
  return "WAITING";
}

void showStatusScreen(const String& status) {
  if (!displayReady) {
    return;
  }

  display.fillScreen(COLOR_BG);
  display.setTextColor(COLOR_TEXT);
  display.setTextSize(2);
  display.setCursor(12, 6);
  display.print("Codex");
  display.drawFastHLine(12, 28, SCREEN_WIDTH - 24, COLOR_DIM);

  display.setTextSize(2);
  display.setTextColor(status == "online" ? COLOR_GREEN : COLOR_AMBER);
  display.setCursor(12, 56);
  display.print(statusTextFor(status));

  display.setTextSize(2);
  display.setTextColor(COLOR_DIM);
  display.setCursor(12, 92);
  display.print("Open DisplayHub");
}

void drawScreen() {
  if (!displayReady) {
    return;
  }

  display.fillScreen(COLOR_BG);
  drawHeader();

  // 大百分比数字（5H 主窗口）- 居中显示，字体加大
  int bigPercent = fiveHourRemaining;
  String bigText = String(bigPercent) + "%";
  display.setTextSize(7);
  display.setTextColor(percentColor(bigPercent));
  int bigW = textWidth(bigText, 7);
  display.setCursor((SCREEN_WIDTH - bigW) / 2, 36);
  display.print(bigText);

  // 渐变进度条
  drawGradientBar(12, 108, 216, 12, bigPercent);

  // 双卡片
  drawMiniCard(12, 130, 104, 56, fiveHourLabel, fiveHourRemaining);
  drawMiniCard(124, 130, 104, 56, weeklyLabel, weeklyRemaining);

  // 重置时间：标签已经显示在卡片内，这里只保留时间并放大、居中。
  display.setTextSize(2);
  display.setTextColor(COLOR_DIM);
  String fiveResetShort = compactReset(fiveHourReset);
  String weeklyResetShort = compactReset(weeklyReset);
  display.setCursor(12 + (104 - textWidth(fiveResetShort, 2)) / 2, 192);
  display.print(fiveResetShort);
  display.setCursor(124 + (104 - textWidth(weeklyResetShort, 2)) / 2, 192);
  display.print(weeklyResetShort);

  // 状态居中（Adafruit 默认字体仅支持 ASCII，中文不会渲染）
  display.setTextSize(1);
  display.setTextColor(COLOR_DIM);
  String statusText = statusTextFor(overallStatus);
  int stw = textWidth(statusText, 1);
  display.setCursor((SCREEN_WIDTH - stw) / 2, 220);
  display.print(statusText);
}

void showMessage(String line1, String line2 = "") {
  if (!displayReady) {
    return;
  }

  display.fillScreen(COLOR_BG);
  display.setTextColor(COLOR_TEXT);
  display.setTextSize(2);
  display.setCursor(12, 6);
  display.print("Codex");
  display.drawFastHLine(12, 28, SCREEN_WIDTH - 24, COLOR_DIM);

  display.setTextSize(2);
  display.setTextColor(COLOR_DIM);
  display.setCursor(12, 48);
  display.println(line1);

  if (line2.length() > 0) {
    display.setCursor(12, 78);
    display.println(line2);
  }
}

// ===== Scenes =====

const char* sceneTitleFor(const String& id) {
  if (id == "codex") return "CODEX";
  if (id == "deepseek") return "DEEPSEEK";
  if (id == "clock") return "CLOCK";
  if (id == "system") return "SYSTEM";
  return "DISPLAY";
}

const char* sceneStatusText(const String& status) {
  if (status == "online") return "ONLINE";
  if (status == "!") return "WARN";
  if (status == "warn") return "WARN";
  if (status == "stale") return "STALE";
  if (status == "not_installed") return "NO CODEX";
  if (status == "signed_out") return "SIGN IN";
  if (status == "error") return "OFFLINE";
  return "WAITING";
}

void drawSceneHeader(const char* title) {
  display.fillScreen(COLOR_BG);
  display.setTextColor(COLOR_TEXT);
  display.setTextSize(2);
  display.setCursor(12, 6);
  display.print(title);
  display.drawFastHLine(12, 28, SCREEN_WIDTH - 24, COLOR_DIM);
}

void drawSceneFooter(const String& status, const String& footer) {
  display.setTextSize(2);
  display.setTextColor(COLOR_DIM);
  display.setCursor(12, 220);
  const char* statusText = sceneStatusText(status);
  display.print(statusText);

  if (footer.length() > 0) {
    int statusWidth = textWidth(statusText, 2);
    int footerWidth = textWidth(footer, 2);
    if (statusWidth + footerWidth + 24 < SCREEN_WIDTH) {
      display.setCursor(SCREEN_WIDTH - footerWidth - 12, 220);
      display.print(footer);
    }
  }
}

void drawMetricCard(int x, int y, int w, int h, const char* label, const String& value, uint16_t color) {
  display.fillRoundRect(x, y, w, h, 6, COLOR_CARD);
  display.drawRoundRect(x, y, w, h, 6, COLOR_DIM);
  display.setTextSize(2);
  display.setTextColor(COLOR_DIM);
  display.setCursor(x + 8, y + 4);
  display.print(label);
  display.setTextSize(3);
  display.setTextColor(color);
  int width = textWidth(value, 3);
  display.setCursor(x + (w - width) / 2, y + 26);
  display.print(value);
}

SceneData* findScene(const String& id) {
  for (int index = 0; index < sceneCount; index++) {
    if (scenes[index].valid && scenes[index].id == id) {
      return &scenes[index];
    }
  }
  return nullptr;
}

SceneData* ensureScene(const String& id) {
  SceneData* existing = findScene(id);
  if (existing != nullptr) {
    return existing;
  }
  if (sceneCount >= MAX_SCENES) {
    return nullptr;
  }
  SceneData* scene = &scenes[sceneCount++];
  scene->id = id;
  scene->valid = true;
  return scene;
}

void drawPeakBadge(bool peak) {
  const char* label = peak ? "PEAK" : "OFF";
  int width = peak ? 52 : 44;
  int x = SCREEN_WIDTH - width - 12;
  int color = peak ? COLOR_AMBER : COLOR_GREEN;
  display.fillRoundRect(x, 3, width, 24, 6, COLOR_CARD);
  display.drawRoundRect(x, 3, width, 24, 6, color);
  display.setTextSize(2);
  display.setTextColor(color);
  int textWidthValue = textWidth(label, 2);
  display.setCursor(x + (width - textWidthValue) / 2, 7);
  display.print(label);
}

void drawTechFrame() {
  display.drawFastHLine(12, 204, 216, COLOR_DIM);
  display.drawFastVLine(12, 196, 12, COLOR_DIM);
  display.drawFastVLine(SCREEN_WIDTH - 13, 196, 12, COLOR_DIM);
  display.drawFastHLine(12, 196, 12, COLOR_DIM);
  display.drawFastHLine(SCREEN_WIDTH - 24, 196, 12, COLOR_DIM);
}

void drawDeepSeekBanner(const SceneData& scene) {
  display.fillRect(10, 30, 220, 28, COLOR_BG);
  String peakText = scene.pt;
  if (peakText.length() == 0) {
    peakText = scene.peak ? "PEAK" : "OFF";
  } else {
    peakText = String(scene.peak ? "PEAK " : "OFF ") + peakText;
  }
  int peakColor = scene.peak ? COLOR_AMBER : COLOR_GREEN;
  display.fillRoundRect(12, 32, 216, 24, 5, COLOR_CARD);
  display.drawRoundRect(12, 32, 216, 24, 5, peakColor);
  display.setTextSize(2);
  display.setTextColor(peakColor);
  int peakWidth = textWidth(peakText, 2);
  display.setCursor((SCREEN_WIDTH - peakWidth) / 2, 36);
  display.print(peakText);
}

void drawDeepSeekBalance(const SceneData& scene) {
  display.fillRect(0, 60, SCREEN_WIDTH, 54, COLOR_BG);
  int size = scene.p.length() >= 6 ? 5 : 6;
  display.setTextSize(size);
  display.setTextColor(COLOR_BLUE);
  int width = textWidth(scene.p, size);
  display.setCursor((SCREEN_WIDTH - width) / 2, 64);
  display.print(scene.p);

  display.fillRect(0, 112, SCREEN_WIDTH, 24, COLOR_BG);
  display.setTextSize(2);
  display.setTextColor(COLOR_DIM);
  int unitWidth = textWidth(scene.u, 2);
  display.setCursor((SCREEN_WIDTH - unitWidth) / 2, 116);
  display.print(scene.u);
}

void drawDeepSeekCards(const SceneData& scene) {
  drawMetricCard(12, 136, 104, 62, "TODAY", scene.m1, COLOR_GREEN);
  drawMetricCard(124, 136, 104, 62, "TOTAL", scene.m2, COLOR_AMBER);
}

void drawDeepSeekScene(const SceneData& scene) {
  drawSceneHeader("DEEPSEEK");
  drawDeepSeekBanner(scene);
  drawDeepSeekBalance(scene);
  drawDeepSeekCards(scene);
  drawSceneFooter(scene.s, scene.f);
}

void updateDeepSeekScene(const SceneData& scene) {
  drawDeepSeekBanner(scene);
  drawDeepSeekBalance(scene);
  drawDeepSeekCards(scene);
  display.fillRect(0, 216, SCREEN_WIDTH, 24, COLOR_BG);
  drawSceneFooter(scene.s, scene.f);
}

void drawTechTime(const String& timeText) {
  display.fillRect(0, 38, SCREEN_WIDTH, 62, COLOR_BG);
  display.setTextSize(7);
  display.setTextColor(COLOR_TEXT);
  int width = textWidth(timeText, 7);
  display.setCursor((SCREEN_WIDTH - width) / 2, 42);
  display.print(timeText);
}

void drawTechClock(const SceneData& scene) {
  drawSceneHeader("BEIJING");

  // Seconds live in a tech badge so the main HH:mm can stay large.
  display.fillRoundRect(172, 3, 56, 24, 6, COLOR_CARD);
  display.drawRoundRect(172, 3, 56, 24, 6, COLOR_BLUE);
  display.setTextSize(3);
  display.setTextColor(COLOR_BLUE);
  int secondsWidth = textWidth(scene.m3, 3);
  display.setCursor(172 + (56 - secondsWidth) / 2, 5);
  display.print(scene.m3);

  drawTechTime(scene.p);

  display.drawFastHLine(36, 104, 168, COLOR_BLUE);

  display.setTextSize(2);
  display.setTextColor(COLOR_DIM);
  int dateWidth = textWidth(scene.m1, 2);
  display.setCursor((SCREEN_WIDTH - dateWidth) / 2, 122);
  display.print(scene.m1);

  display.setTextSize(2);
  display.setTextColor(COLOR_BLUE);
  int dayWidth = textWidth(scene.m2, 2);
  display.setCursor((SCREEN_WIDTH - dayWidth) / 2, 152);
  display.print(scene.m2);

  drawTechFrame();
  drawSceneFooter(scene.s, "UTC+8");
}

void drawClockSecondsBadge(const String& seconds) {
  display.fillRect(168, 0, 72, 29, COLOR_BG);
  display.drawFastHLine(12, 28, SCREEN_WIDTH - 24, COLOR_DIM);
  display.fillRoundRect(172, 3, 56, 24, 6, COLOR_CARD);
  display.drawRoundRect(172, 3, 56, 24, 6, COLOR_BLUE);
  display.setTextSize(3);
  display.setTextColor(COLOR_BLUE);
  int width = textWidth(seconds, 3);
  display.setCursor(172 + (56 - width) / 2, 5);
  display.print(seconds);
}

void drawFlipCard(int x, char digit) {
  display.fillRoundRect(x, 76, 46, 82, 6, COLOR_CARD);
  display.drawRoundRect(x, 76, 46, 82, 6, COLOR_DIM);
  display.drawFastHLine(x + 3, 117, 40, COLOR_DIM);
  display.setTextSize(7);
  display.setTextColor(COLOR_TEXT);
  display.setCursor(x + 4, 89);
  display.print(digit);
}

void drawFlipCards(const String& timeText) {
  display.fillRect(10, 70, 220, 92, COLOR_BG);
  if (timeText.length() >= 5) {
    drawFlipCard(16, timeText.charAt(0));
    drawFlipCard(68, timeText.charAt(1));
    drawFlipCard(120, timeText.charAt(3));
    drawFlipCard(172, timeText.charAt(4));
  }
}

void drawFlipClock(const SceneData& scene) {
  drawSceneHeader("FLIP CLOCK");
  display.setTextSize(2);
  display.setTextColor(COLOR_DIM);
  int dateWidth = textWidth(scene.m1, 2);
  display.setCursor((SCREEN_WIDTH - dateWidth) / 2, 33);
  display.print(scene.m1);

  display.setTextSize(2);
  display.setTextColor(COLOR_BLUE);
  int dayWidth = textWidth(scene.m2, 2);
  display.setCursor((SCREEN_WIDTH - dayWidth) / 2, 51);
  display.print(scene.m2);

  drawFlipCards(scene.p);
  drawSceneFooter(scene.s, scene.f);
}

const float ANALOG_CX = 120.0f;
const float ANALOG_CY = 116.0f;
const float ANALOG_RADIUS = 76.0f;

void drawAnalogTicks() {
  for (int i = 0; i < 60; i++) {
    float angle = (i * 6.0f - 90.0f) * PI / 180.0f;
    bool major = (i % 5) == 0;
    float inner = ANALOG_RADIUS - (major ? 10.0f : 5.0f);
    float outer = ANALOG_RADIUS - 2.0f;
    display.drawLine(
      ANALOG_CX + cosf(angle) * inner,
      ANALOG_CY + sinf(angle) * inner,
      ANALOG_CX + cosf(angle) * outer,
      ANALOG_CY + sinf(angle) * outer,
      major ? COLOR_BLUE : COLOR_DIM);
  }
}

void drawAnalogHand(float angleDegrees, float length, uint16_t color, int thickness) {
  float angle = (angleDegrees - 90.0f) * PI / 180.0f;
  float x2 = ANALOG_CX + cosf(angle) * length;
  float y2 = ANALOG_CY + sinf(angle) * length;
  for (int offset = -thickness / 2; offset <= thickness / 2; offset++) {
    display.drawLine(
      ANALOG_CX + offset,
      ANALOG_CY + offset,
      x2 + offset,
      y2 + offset,
      color);
  }
}

void drawAnalogHandsFor(const String& timeText, const String& secondsText, bool eraseOnly) {
  int hour = timeText.length() >= 2 ? timeText.substring(0, 2).toInt() : 0;
  int minute = timeText.length() >= 5 ? timeText.substring(3, 5).toInt() : 0;
  int second = secondsText.toInt();
  float hourAngle = (hour % 12 + minute / 60.0f) * 30.0f;
  float minuteAngle = minute * 6.0f;
  float secondAngle = second * 6.0f;

  drawAnalogHand(hourAngle, 38.0f, eraseOnly ? COLOR_CARD : COLOR_TEXT, eraseOnly ? 7 : 5);
  drawAnalogHand(minuteAngle, 56.0f, eraseOnly ? COLOR_CARD : COLOR_BLUE, eraseOnly ? 5 : 3);
  drawAnalogHand(secondAngle, 66.0f, eraseOnly ? COLOR_CARD : COLOR_RED, eraseOnly ? 3 : 1);

  if (!eraseOnly) {
    display.fillCircle(ANALOG_CX, ANALOG_CY, 4, COLOR_TEXT);
  }
}

void drawAnalogClock(const SceneData& scene) {
  drawSceneHeader("ANALOG");
  display.fillCircle(ANALOG_CX, ANALOG_CY, ANALOG_RADIUS, COLOR_CARD);
  display.drawCircle(ANALOG_CX, ANALOG_CY, ANALOG_RADIUS, COLOR_DIM);
  drawAnalogTicks();

  display.setTextSize(2);
  display.setTextColor(COLOR_DIM);
  int dateWidth = textWidth(scene.m1, 2);
  display.setCursor((SCREEN_WIDTH - dateWidth) / 2, 196);
  display.print(scene.m1);

  display.setTextSize(2);
  display.setTextColor(COLOR_BLUE);
  int dayWidth = textWidth(scene.m2, 2);
  display.setCursor((SCREEN_WIDTH - dayWidth) / 2, 214);
  display.print(scene.m2);

  drawAnalogHandsFor(scene.p, scene.m3, false);
}

void rememberClock(const SceneData& scene) {
  lastClockP = scene.p;
  lastClockM1 = scene.m1;
  lastClockM2 = scene.m2;
  lastClockM3 = scene.m3;
  lastClockMode = scene.cm.length() ? scene.cm : "tech";
  clockInitialized = true;
}

void drawClockScene(const SceneData& scene) {
  String mode = scene.cm.length() ? scene.cm : "tech";
  if (mode == "flip") {
    drawFlipClock(scene);
  } else if (mode == "analog") {
    drawAnalogClock(scene);
  } else {
    drawTechClock(scene);
  }
  rememberClock(scene);
}

void updateClockScene() {
  SceneData* scene = findScene("clock");
  if (scene == nullptr || !clockInitialized) {
    sceneDirty = true;
    return;
  }

  String mode = scene->cm.length() ? scene->cm : "tech";
  bool dateChanged = scene->m1 != lastClockM1 || scene->m2 != lastClockM2;
  if (mode != lastClockMode || dateChanged) {
    sceneDirty = true;
    return;
  }

  if (mode == "flip") {
    if (scene->p != lastClockP) {
      drawFlipCards(scene->p);
      lastClockP = scene->p;
    }
    return;
  }

  if (mode == "analog") {
    if (scene->p != lastClockP || scene->m3 != lastClockM3) {
      drawAnalogHandsFor(lastClockP, lastClockM3, true);
      drawAnalogTicks();
      drawAnalogHandsFor(scene->p, scene->m3, false);
      lastClockP = scene->p;
      lastClockM3 = scene->m3;
    }
    return;
  }

  if (scene->p != lastClockP) {
    drawTechTime(scene->p);
    lastClockP = scene->p;
  }

  if (scene->m3 != lastClockM3) {
    drawClockSecondsBadge(scene->m3);
    lastClockM3 = scene->m3;
  }
}

// ===== Offline clock =====
// The PC normally sends a clock packet every second. When USB/BLE is
// disconnected (or the PC is shut down) the ESP32 keeps counting from the last
// synchronized Beijing time. This is intentionally a local-time epoch: it has
// no timezone/DST conversion because the display always uses UTC+8.

bool localClockValid = false;
int64_t localClockBaseEpoch = 0;
uint32_t localClockBaseMillis = 0;
uint32_t lastPcClockMillis = 0;
String localClockWeekday = "";

int64_t daysFromCivil(int year, unsigned month, unsigned day) {
  year -= month <= 2;
  const int era = (year >= 0 ? year : year - 399) / 400;
  const unsigned yoe = (unsigned)(year - era * 400);
  const unsigned doy = (153 * (month + (month > 2 ? -3 : 9)) + 2) / 5 + day - 1;
  const unsigned doe = yoe * 365 + yoe / 4 - yoe / 100 + doy;
  return (int64_t)era * 146097 + (int64_t)doe - 719468;
}

void civilFromDays(int64_t z, int& year, unsigned& month, unsigned& day) {
  z += 719468;
  const int64_t era = (z >= 0 ? z : z - 146096) / 146097;
  const unsigned doe = (unsigned)(z - era * 146097);
  const unsigned yoe = (doe - doe / 1460 + doe / 36524 - doe / 146096) / 365;
  year = (int)(yoe + era * 400);
  const unsigned doy = doe - (365 * yoe + yoe / 4 - yoe / 100);
  const unsigned mp = (5 * doy + 2) / 153;
  day = doy - (153 * mp + 2) / 5 + 1;
  month = mp + (mp < 10 ? 3 : -9);
  year += month <= 2;
}

String weekdayFromDays(int64_t days) {
  static const char* names[] = {
    "SUNDAY", "MONDAY", "TUESDAY", "WEDNESDAY",
    "THURSDAY", "FRIDAY", "SATURDAY"
  };
  int index = (int)((days + 4) % 7);
  if (index < 0) index += 7;
  return String(names[index]);
}

String twoDigits(int value) {
  char buffer[4];
  snprintf(buffer, sizeof(buffer), "%02d", value);
  return String(buffer);
}

bool parseClockFields(
    const String& timeText,
    const String& dateText,
    const String& secondsText,
    int64_t& epoch) {
  if (timeText.length() < 5 || dateText.length() < 10) {
    return false;
  }

  int hour = timeText.substring(0, 2).toInt();
  int minute = timeText.substring(3, 5).toInt();
  int year = dateText.substring(0, 4).toInt();
  int month = dateText.substring(5, 7).toInt();
  int day = dateText.substring(8, 10).toInt();
  int second = secondsText.length() >= 2 ? secondsText.toInt() : 0;

  if (hour < 0 || hour > 23 || minute < 0 || minute > 59 ||
      second < 0 || second > 59 || year < 2000 || year > 2200 ||
      month < 1 || month > 12 || day < 1 || day > 31) {
    return false;
  }

  epoch = daysFromCivil(year, (unsigned)month, (unsigned)day) * 86400 +
    (int64_t)hour * 3600 + (int64_t)minute * 60 + second;
  return true;
}

void syncLocalClockFromScene(const SceneData& scene) {
  int64_t epoch = 0;
  if (!parseClockFields(scene.p, scene.m1, scene.m3, epoch)) {
    return;
  }

  localClockBaseEpoch = epoch;
  localClockBaseMillis = millis();
  lastPcClockMillis = millis();
  localClockValid = true;
  localClockWeekday = scene.m2;
}

void syncLocalClockFromNtp() {
  if (!wifiEnabled || configPortalActive || WiFi.status() != WL_CONNECTED) {
    return;
  }

  time_t utc = time(nullptr);
  if (utc < 1700000000) {
    return;
  }

  // time() is UTC; the display uses Beijing time (UTC+8).
  int64_t beijingEpoch = (int64_t)utc + 8 * 3600;
  localClockBaseEpoch = beijingEpoch;
  localClockBaseMillis = millis();
  localClockValid = true;
}

void updateLocalClock() {
  if (!localClockValid) {
    return;
  }

  SceneData* scene = findScene("clock");
  if (scene == nullptr) {
    return;
  }

  int64_t now = localClockBaseEpoch +
    (int64_t)((millis() - localClockBaseMillis) / 1000);
  int64_t days = now / 86400;
  int secondOfDay = (int)(now % 86400);
  if (secondOfDay < 0) {
    secondOfDay += 86400;
    days--;
  }

  int hour = secondOfDay / 3600;
  int minute = (secondOfDay % 3600) / 60;
  int second = secondOfDay % 60;
  int year = 0;
  unsigned month = 0;
  unsigned day = 0;
  civilFromDays(days, year, month, day);

  String mode = scene->cm.length() ? scene->cm : "tech";
  String timeText = twoDigits(hour) + ":" + twoDigits(minute);
  String dateText = String(year) + "-" + twoDigits((int)month) + "-" + twoDigits((int)day);
  String weekday = weekdayFromDays(days);
  String seconds = mode == "flip" ? "" : twoDigits(second);

  bool changed = scene->p != timeText || scene->m1 != dateText ||
    scene->m2 != weekday || scene->m3 != seconds;
  if (!changed) {
    return;
  }

  scene->p = timeText;
  scene->m1 = dateText;
  scene->m2 = weekday;
  scene->m3 = seconds;
  scene->valid = true;
  localClockWeekday = weekday;
  if (activeScene == "clock") {
    clockDirty = true;
  }
}

void printLocalClock() {
  if (!localClockValid) {
    Serial.println("TIME INVALID");
    return;
  }

  SceneData* scene = findScene("clock");
  if (scene == nullptr) {
    Serial.println("TIME INVALID");
    return;
  }

  int64_t now = localClockBaseEpoch +
    (int64_t)((millis() - localClockBaseMillis) / 1000);
  Serial.print("TIME ");
  Serial.print((long long)now);
  Serial.print(" ");
  Serial.print(scene->p);
  Serial.print(" ");
  Serial.print(scene->m1);
  Serial.print(" ");
  Serial.print(scene->m2);
  Serial.print(" ");
  Serial.println(scene->m3);
}

void drawSystemCpu(const SceneData& scene) {
  display.fillRect(0, 30, SCREEN_WIDTH, 70, COLOR_BG);
  display.setTextSize(7);
  display.setTextColor(percentColor(scene.p.toInt()));
  String cpu = scene.p + "%";
  int width = textWidth(cpu, 7);
  display.setCursor((SCREEN_WIDTH - width) / 2, 38);
  display.print(cpu);
}

void drawSystemCards(const SceneData& scene) {
  drawMetricCard(12, 126, 104, 62, "RAM", scene.m1 + "%", COLOR_BLUE);
  drawMetricCard(124, 126, 104, 62, "NET", scene.m2, COLOR_GREEN);
}

void drawSystemScene(const SceneData& scene) {
  drawSceneHeader("SYSTEM");
  drawSystemCpu(scene);
  drawSystemCards(scene);
  drawSceneFooter(scene.s, "");
}

void updateSystemScene(const SceneData& scene) {
  drawSystemCpu(scene);
  drawSystemCards(scene);
  display.fillRect(0, 216, SCREEN_WIDTH, 24, COLOR_BG);
  drawSceneFooter(scene.s, "");
}

void updateCodexScene(const SceneData& scene) {
  fiveHourRemaining = constrain(scene.p.toInt(), 0, 100);
  weeklyRemaining = constrain(scene.m1.toInt(), 0, 100);
  fiveHourReset = scene.m2;
  weeklyReset = scene.m3;
  overallStatus = scene.s;
  if (scene.f.length() > 0) {
    lastRefresh = scene.f;
  }

  // Header refresh time (the title/rule stay untouched).
  display.fillRect(140, 0, 100, 27, COLOR_BG);
  display.setTextSize(2);
  display.setTextColor(COLOR_DIM);
  int refreshWidth = textWidth(lastRefresh, 2);
  display.setCursor(SCREEN_WIDTH - refreshWidth - 12, 6);
  display.print(lastRefresh);

  // Main percentage.
  display.fillRect(0, 30, SCREEN_WIDTH, 74, COLOR_BG);
  String bigText = String(fiveHourRemaining) + "%";
  display.setTextSize(7);
  display.setTextColor(percentColor(fiveHourRemaining));
  int bigW = textWidth(bigText, 7);
  display.setCursor((SCREEN_WIDTH - bigW) / 2, 36);
  display.print(bigText);

  drawGradientBar(12, 108, 216, 12, fiveHourRemaining);
  drawMiniCard(12, 130, 104, 56, fiveHourLabel, fiveHourRemaining);
  drawMiniCard(124, 130, 104, 56, weeklyLabel, weeklyRemaining);

  display.fillRect(0, 186, SCREEN_WIDTH, 30, COLOR_BG);
  display.setTextSize(2);
  display.setTextColor(COLOR_DIM);
  String fiveResetShort = compactReset(fiveHourReset);
  String weeklyResetShort = compactReset(weeklyReset);
  display.setCursor(12 + (104 - textWidth(fiveResetShort, 2)) / 2, 192);
  display.print(fiveResetShort);
  display.setCursor(124 + (104 - textWidth(weeklyResetShort, 2)) / 2, 192);
  display.print(weeklyResetShort);

  display.fillRect(0, 216, SCREEN_WIDTH, 24, COLOR_BG);
  display.setTextSize(1);
  display.setTextColor(COLOR_DIM);
  String statusText = statusTextFor(overallStatus);
  int stw = textWidth(statusText, 1);
  display.setCursor((SCREEN_WIDTH - stw) / 2, 220);
  display.print(statusText);
}

void updateScenePartial() {
  SceneData* scene = findScene(activeScene);
  if (scene == nullptr) {
    sceneDirty = true;
    return;
  }

  if (scene->id == "deepseek") {
    updateDeepSeekScene(*scene);
  } else if (scene->id == "system") {
    updateSystemScene(*scene);
  } else if (scene->id == "codex") {
    updateCodexScene(*scene);
  } else {
    sceneDirty = true;
  }
}

void drawWaitingScene() {
  drawSceneHeader(sceneTitleFor(activeScene));
  display.setTextSize(2);
  display.setTextColor(COLOR_DIM);
  display.setCursor(12, 56);
  display.print("WAITING FOR PC");
  display.setTextSize(2);
  display.setTextColor(COLOR_DIM);
  display.setCursor(12, 90);
  display.print("Open DisplayHub");
  drawSceneFooter("starting", "");
}

void loadDisplayTransform() {
  preferences.begin("displayhub", true);
  displayRotation = preferences.getUChar("rot", 3);
  mirrorX = preferences.getBool("mx", false);
  mirrorY = preferences.getBool("my", false);
  blackTheme = preferences.getBool("black", false);
  preferences.end();
  if (displayRotation > 3) {
    displayRotation = 3;
  }
}

void saveDisplayTransform() {
  preferences.begin("displayhub", false);
  preferences.putUChar("rot", displayRotation);
  preferences.putBool("mx", mirrorX);
  preferences.putBool("my", mirrorY);
  preferences.putBool("black", blackTheme);
  preferences.end();
}

void applyTheme() {
  if (blackTheme) {
    COLOR_BG = 0x0000;                       // pure black
    COLOR_CARD = rgb565(4, 12, 8);           // near-black green card
    COLOR_TEXT = rgb565(134, 239, 172);      // #86EFAC, not white
    COLOR_DIM = rgb565(34, 197, 94);         // #22C55E
    COLOR_GREEN = rgb565(74, 222, 128);
    COLOR_AMBER = rgb565(251, 191, 36);
    COLOR_RED = rgb565(248, 113, 113);
    COLOR_BLUE = rgb565(56, 189, 248);
  } else {
    COLOR_BG = rgb565(241, 245, 249);
    COLOR_CARD = rgb565(255, 255, 255);
    COLOR_TEXT = rgb565(15, 23, 42);
    COLOR_DIM = rgb565(100, 116, 139);
    COLOR_GREEN = rgb565(22, 163, 74);
    COLOR_AMBER = rgb565(217, 119, 6);
    COLOR_RED = rgb565(220, 38, 38);
    COLOR_BLUE = rgb565(37, 99, 235);
  }

  sceneDirty = true;
}

void applyThemeJson(String body) {
  StaticJsonDocument<96> doc;
  if (deserializeJson(doc, body)) {
    return;
  }

  blackTheme = String((const char*)(doc["theme"] | "light")) == "black";
  saveDisplayTransform();
  applyTheme();
  Serial.print("Theme: ");
  Serial.println(blackTheme ? "black" : "light");
}

void applyDisplayTransform() {
  if (!displayReady) {
    return;
  }

  uint8_t rotation = displayRotation & 3;
  // A vertical mirror is implemented as "180° rotation + horizontal mirror".
  // Toggling MADCTL_MY directly shifts the 240x240 window on this panel and
  // makes the image off-center; this form stays centered.
  uint8_t effectiveRotation = (rotation + (mirrorY ? 2 : 0)) & 3;
  display.setRotation(effectiveRotation);

  uint8_t madctl;
  switch (effectiveRotation) {
    case 0: madctl = 0x40 | 0x80 | 0x08; break; // MX | MY | RGB
    case 1: madctl = 0x80 | 0x20 | 0x08; break; // MY | MV | RGB
    case 2: madctl = 0x08; break;               // RGB
    default: madctl = 0x40 | 0x20 | 0x08; break; // MX | MV | RGB
  }
  if (mirrorX ^ mirrorY) madctl ^= 0x40;

  display.sendCommand(0x36, &madctl, 1);
  sceneDirty = true;
}

void applyDisplayJson(String body) {
  StaticJsonDocument<128> doc;
  DeserializationError error = deserializeJson(doc, body);
  if (error) {
    return;
  }

  displayRotation = constrain(doc["rot"] | 3, 0, 3);
  mirrorX = (doc["mx"] | 0) != 0;
  mirrorY = (doc["my"] | 0) != 0;
  saveDisplayTransform();
  applyDisplayTransform();
  Serial.print("Display transform: ");
  Serial.print(displayRotation);
  Serial.print(" mirror ");
  Serial.print(mirrorX);
  Serial.print("/");
  Serial.println(mirrorY);
}

void drawStudyLoading() {
  display.fillScreen(COLOR_BG);
  display.fillRoundRect(4, 4, 232, 232, 10, COLOR_CARD);
  display.setTextColor(COLOR_TEXT);
  display.setTextSize(2);
  display.setCursor(16, 24);
  display.print("maimemo");
  display.setTextColor(COLOR_DIM);
  display.setTextSize(1);
  display.setCursor(16, 56);
  display.print("正在加载学习卡片...");
  renderedSceneId = "maimemo";
}

void drawStudyImage() {
  if (!displayReady) {
    return;
  }

  if (!studyImageValid) {
    drawStudyLoading();
    return;
  }

  // Two 1-bit masks: primary text and accent (brand/progress/dividers).
  // Clearing first also avoids the previous scene showing through black pixels.
  display.fillScreen(COLOR_BG);
  display.fillRoundRect(4, 4, 232, 232, 10, COLOR_CARD);
  display.drawBitmap(0, 0, studyImage, SCREEN_WIDTH, SCREEN_HEIGHT, COLOR_TEXT);
  display.drawBitmap(0, 0, studyImage + STUDY_MASK_BYTES, SCREEN_WIDTH, SCREEN_HEIGHT, COLOR_BLUE);
  if (studyRating == "know") {
    display.fillCircle(studyDotX, studyDotY, 6, COLOR_MARK_KNOW);
  } else if (studyRating == "vague") {
    display.fillCircle(studyDotX, studyDotY, 6, COLOR_MARK_VAGUE);
  } else if (studyRating == "forget") {
    display.fillCircle(studyDotX, studyDotY, 6, COLOR_MARK_FORGET);
  }
  clockInitialized = false;
  renderedSceneId = "maimemo";
}

void sendStudyKey(const char* key) {
  Serial.print("EVENT {\"v\":3,\"op\":\"key\",\"module\":\"maimemo\",\"key\":\"");
  Serial.print(key);
  Serial.println("\"}");
}

int base64Value(char c) {
  if (c >= 'A' && c <= 'Z') return c - 'A';
  if (c >= 'a' && c <= 'z') return c - 'a' + 26;
  if (c >= '0' && c <= '9') return c - '0' + 52;
  if (c == '+') return 62;
  if (c == '/') return 63;
  return -1;
}

int decodeBase64(const char* input, uint8_t* output, int maxLength) {
  int value = 0;
  int bits = 0;
  int written = 0;
  for (const char* p = input; *p != '\0'; p++) {
    if (*p == '=') break;
    int digit = base64Value(*p);
    if (digit < 0) continue;
    value = (value << 6) | digit;
    bits += 6;
    if (bits >= 8) {
      bits -= 8;
      if (written < maxLength) {
        output[written++] = (uint8_t)((value >> bits) & 0xFF);
      }
    }
  }
  return written;
}

void drawAboutScene() {
  uint16_t background = rgb565(8, 13, 24);
  uint16_t card = rgb565(17, 28, 46);
  uint16_t white = rgb565(255, 255, 255);
  uint16_t dim = rgb565(148, 163, 184);
  uint16_t accent = rgb565(94, 234, 212);

  display.fillScreen(background);
  display.fillRoundRect(4, 4, 232, 232, 10, card);

  display.drawBitmap(60, 14, aboutLogo, ABOUT_LOGO_WIDTH, ABOUT_LOGO_HEIGHT, white);

  display.setTextColor(white);
  display.setTextSize(2);
  display.setCursor(60, 142);
  display.print("LuminaGoGo");

  display.setTextColor(accent);
  display.setTextSize(1);
  display.setCursor(66, 166);
  display.print("Designed by LeongBro");

  display.setTextColor(dim);
  display.setCursor(77, 182);
  display.print("GitHub @OFLIANG");

  display.setTextColor(dim);
  display.setCursor(79, 204);
  display.print("DisplayHub 1.0.0");

  clockInitialized = false;
  renderedSceneId = "about";
}

void drawActiveScene() {
  if (!displayReady) {
    return;
  }

  // The study image is drawn directly when a transfer completes. Avoid a
  // second full refresh from select/scene heartbeat packets, which otherwise
  // looks like flicker after every action.
  if (activeScene == "about") {
    drawAboutScene();
    return;
  }

  if (activeScene == "maimemo" && renderedSceneId == "maimemo" && studyImageValid) {
    return;
  }

  SceneData* scene = findScene(activeScene);
  if (scene == nullptr) {
    clockInitialized = false;
    renderedSceneId = "";
    drawWaitingScene();
    return;
  }

  if (scene->id != "clock") {
    clockInitialized = false;
  }

  if (scene->id == "codex") {
    fiveHourRemaining = constrain(scene->p.toInt(), 0, 100);
    weeklyRemaining = constrain(scene->m1.toInt(), 0, 100);
    fiveHourReset = scene->m2;
    weeklyReset = scene->m3;
    fiveHourLabel = "5H";
    weeklyLabel = "7D";
    overallStatus = scene->s;
    if (scene->f.length() > 0) {
      lastRefresh = scene->f;
    }
    drawScreen();
  } else if (scene->id == "deepseek") {
    drawDeepSeekScene(*scene);
  } else if (scene->id == "clock") {
    drawClockScene(*scene);
  } else if (scene->id == "system") {
    drawSystemScene(*scene);
  } else if (scene->id == "maimemo") {
    drawStudyImage();
  } else {
    drawWaitingScene();
  }

  renderedSceneId = scene->id;
}

void applySceneJson(String body) {
  StaticJsonDocument<1200> doc;
  DeserializationError error = deserializeJson(doc, body);
  if (error) {
    Serial.print("Scene JSON parse failed: ");
    Serial.println(error.c_str());
    return;
  }

  String op = doc["op"] | "scene";
  String id = doc["id"] | "";

  if (op == "image") {
    int length = doc["len"] | 0;
    Serial.print("IMG_HEADER ");
    Serial.println(length);
    studyImageExpected = (uint16_t)constrain(length, 0, STUDY_IMAGE_BYTES);
    studyImageReceived = 0;
    studyImageReceiving = true;
    studyImageSeq = doc["seq"] | 0;
    studyPhase = String((const char*)(doc["phase"] | "prompt"));
    studyRating = String((const char*)(doc["rating"] | ""));
    studyDotX = doc["dx"] | 0;
    studyDotY = doc["dy"] | 64;
    SceneData* studyScene = ensureScene("maimemo");
    if (studyScene != nullptr) {
      studyScene->valid = true;
      studyScene->p = "";
    }
    if (activeScene == "maimemo" && !studyImageValid) {
      drawStudyLoading();
    }
    return;
  }

  if (op == "imgdata") {
    int index = doc["idx"] | -1;
    const char* data = doc["data"] | "";
    if (index < 0 || data[0] == '\0') {
      return;
    }

    int offset = index * STUDY_IMAGE_CHUNK;
    if (offset < 0 || offset >= STUDY_IMAGE_BYTES) {
      return;
    }

    int decoded = decodeBase64(
      data,
      studyImageReceive + offset,
      min(STUDY_IMAGE_CHUNK, STUDY_IMAGE_BYTES - offset));
    studyImageReceived += decoded;
    if (index % 10 == 0 || studyImageReceived >= studyImageExpected) {
      Serial.print("IMG_RX ");
      Serial.print(index);
      Serial.print(" ");
      Serial.println(studyImageReceived);
    }
    if (studyImageReceived >= studyImageExpected &&
        studyImageExpected == STUDY_IMAGE_BYTES) {
      uint8_t* completed = studyImageReceive;
      studyImageReceive = studyImage;
      studyImage = completed;
      studyImageValid = true;
      studyImageReceiving = false;
      Serial.println("IMG_DONE");
      if (activeScene == "maimemo") {
        drawStudyImage();
      }
    }
    return;
  }

  if (op == "select") {
    if (id.length() > 0) {
      if (id == "maimemo") {
        SceneData* studyScene = ensureScene("maimemo");
        if (studyScene != nullptr) {
          studyScene->valid = true;
          studyScene->p = "";
        }
      }
      activeScene = id;
      Serial.print("Scene selected: ");
      Serial.println(activeScene);
      sceneDirty = true;
      notifyActiveScene();
    }
    return;
  }

  if (op == "display") {
    applyDisplayJson(body);
    return;
  }

  if (op == "theme") {
    applyThemeJson(body);
    return;
  }

  if (id.length() == 0) {
    return;
  }

  SceneData* scene = ensureScene(id);
  if (scene == nullptr) {
    return;
  }

  String p = String((const char*)(doc["p"] | ""));
  String u = String((const char*)(doc["u"] | ""));
  String m1 = String((const char*)(doc["m1"] | ""));
  String m2 = String((const char*)(doc["m2"] | ""));
  String m3 = String((const char*)(doc["m3"] | ""));
  String s = String((const char*)(doc["s"] | "online"));
  String f = String((const char*)(doc["f"] | ""));
  String cm = String((const char*)(doc["cm"] | ""));
  String pt = String((const char*)(doc["pt"] | ""));
  bool peak = (doc["pk"] | 0) != 0;
  bool modeChanged = scene->cm != cm;

  // The PC sends a heartbeat every 5 seconds. Do not repaint the whole
  // screen when the payload is identical, otherwise the display visibly
  // flickers while the balance is unchanged.
  bool changed = scene->p != p || scene->u != u || scene->m1 != m1 ||
    scene->m2 != m2 || scene->m3 != m3 || scene->s != s || scene->f != f ||
    scene->cm != cm || scene->pt != pt || scene->peak != peak;

  scene->p = p;
  scene->u = u;
  scene->m1 = m1;
  scene->m2 = m2;
  scene->m3 = m3;
  scene->s = s;
  scene->f = f;
  scene->cm = cm;
  scene->pt = pt;
  scene->peak = peak;
  scene->valid = true;

  if (id == "clock") {
    syncLocalClockFromScene(*scene);
  }

  if (changed && activeScene == id) {
    if (id == "clock" && clockInitialized && !modeChanged) {
      clockDirty = true;
    } else if (renderedSceneId == id) {
      partialDirty = true;
    } else {
      sceneDirty = true;
    }
  }
}

void notifyActiveScene() {
  if (stateCharacteristic == nullptr) {
    return;
  }

  String json = "{\"v\":2,\"op\":\"state\",\"id\":\"" + activeScene + "\"}";
  stateCharacteristic->setValue((uint8_t*)json.c_str(), json.length());
  Serial.print("STATE ");
  Serial.println(json);
  if (bleConnected) {
    stateCharacteristic->notify();
  }
}

void cycleScene() {
  if (sceneCount == 0) {
    return;
  }

  int current = -1;
  int lastValid = -1;
  for (int index = 0; index < sceneCount; index++) {
    if (!scenes[index].valid) {
      continue;
    }

    lastValid = index;
    if (scenes[index].id == activeScene) {
      current = index;
    }
  }

  if (lastValid < 0) {
    return;
  }

  // The about screen is not a data module: it always comes after the last
  // configured module and is skipped when cycling forward from it.
  if (current == lastValid) {
    activeScene = "about";
    sceneDirty = true;
    notifyActiveScene();
    Serial.println("BOOT scene: about");
    return;
  }

  for (int step = 1; step <= sceneCount; step++) {
    int next = (current + step + sceneCount) % sceneCount;
    if (scenes[next].valid) {
      activeScene = scenes[next].id;
      sceneDirty = true;
      notifyActiveScene();
      Serial.print("BOOT scene: ");
      Serial.println(activeScene);
      return;
    }
  }
}

// ===== BLE =====

void applyBleUsageJson(String body) {
  StaticJsonDocument<256> doc;
  DeserializationError error = deserializeJson(doc, body);
  if (error) {
    Serial.print("BLE JSON parse failed: ");
    Serial.println(error.c_str());
    return;
  }

  if ((doc["v"] | 0) == 2) {
    applySceneJson(body);
    return;
  }

  // Status-only packet: no quota values, never touch the last valid sample.
  const char* statusOnly = doc["st"] | "";
  if (statusOnly[0] != '\0') {
    overallStatus = statusOnly;
    Serial.print("BLE status ");
    Serial.println(overallStatus);
    showStatusScreen(overallStatus);
    return;
  }

  // BLE uses a deliberately compact schema so one GATT write remains below
  // the negotiated MTU. Reject malformed data instead of replacing the last
  // valid quota with zeroes.
  if (!doc["h"].is<int>() || !doc["w"].is<int>()) {
    Serial.println("BLE JSON missing quota fields");
    showMessage("BLE data error");
    return;
  }

  lastRefresh = doc["t"] | "--:--";
  fiveHourRemaining = constrain(doc["h"] | 0, 0, 100);
  fiveHourUsed = 100 - fiveHourRemaining;
  fiveHourReset = doc["hr"] | "--";
  fiveHourLabel = "5H";
  weeklyRemaining = constrain(doc["w"] | 0, 0, 100);
  weeklyUsed = 100 - weeklyRemaining;
  weeklyReset = doc["wr"] | "--";
  weeklyLabel = "7D";
  overallStatus = doc["s"] | "online";
  drawScreen();
}

class UsageCharacteristicCallbacks : public NimBLECharacteristicCallbacks {
  void onWrite(NimBLECharacteristic* characteristic, NimBLEConnInfo& connInfo) override {
    String body = characteristic->getValue().c_str();
    Serial.print("BLE usage ");
    Serial.println(body);
    applyBleUsageJson(body);
  }
};

class DisplayServerCallbacks : public NimBLEServerCallbacks {
  void onConnect(NimBLEServer* server, NimBLEConnInfo& connInfo) override {
    bleConnected = true;
    restartAdvertising = false;
    Serial.println("BLE connected");
  }

  void onDisconnect(NimBLEServer* server, NimBLEConnInfo& connInfo, int reason) override {
    bleConnected = false;
    restartAdvertising = true;
    Serial.println("BLE disconnected");
  }
};

void startBleAdvertising() {
  NimBLEAdvertising* advertising = NimBLEDevice::getAdvertising();
  bool started = advertising->start();
  Serial.print("BLE advertising start: ");
  Serial.println(started);
}

void setupBle() {
  NimBLEDevice::init(BLE_DEVICE_NAME);
  NimBLEDevice::setPower(ESP_PWR_LVL_P9);
  NimBLEDevice::setMTU(128);

  NimBLEServer* bleServer = NimBLEDevice::createServer();
  bleServer->setCallbacks(new DisplayServerCallbacks());
  NimBLEService* service = bleServer->createService(BLE_SERVICE_UUID);
  NimBLECharacteristic* usage = service->createCharacteristic(
    BLE_USAGE_UUID,
    NIMBLE_PROPERTY::WRITE | NIMBLE_PROPERTY::WRITE_NR
  );
  usage->setCallbacks(new UsageCharacteristicCallbacks());

  stateCharacteristic = service->createCharacteristic(
    BLE_STATE_UUID,
    NIMBLE_PROPERTY::READ | NIMBLE_PROPERTY::NOTIFY
  );
  String initial = "{\"v\":2,\"op\":\"state\",\"id\":\"clock\"}";
  stateCharacteristic->setValue((uint8_t*)initial.c_str(), initial.length());

  service->start();

  NimBLEAdvertising* advertising = NimBLEDevice::getAdvertising();
  advertising->setName(BLE_DEVICE_NAME);
  advertising->addServiceUUID(BLE_SERVICE_UUID);
  advertising->enableScanResponse(true);
  advertising->setMinInterval(160);
  advertising->setMaxInterval(240);
  startBleAdvertising();
  Serial.println("BLE advertising");
}

// ===== WiFi =====

String htmlEscape(String value) {
  value.replace("&", "&amp;");
  value.replace("<", "&lt;");
  value.replace(">", "&gt;");
  value.replace("\"", "&quot;");
  return value;
}

String savedWifiSsid() {
  preferences.begin(WIFI_PREF_NAMESPACE, true);
  String ssid = preferences.getString("ssid", "");
  preferences.end();
  return ssid;
}

String savedWifiPassword() {
  preferences.begin(WIFI_PREF_NAMESPACE, true);
  String password = preferences.getString("password", "");
  preferences.end();
  return password;
}

void saveWifiConfig(String ssid, String password) {
  preferences.begin(WIFI_PREF_NAMESPACE, false);
  preferences.putString("ssid", ssid);
  preferences.putString("password", password);
  preferences.end();
}

void clearWifiConfig() {
  preferences.begin(WIFI_PREF_NAMESPACE, false);
  preferences.remove("ssid");
  preferences.remove("password");
  preferences.end();
}

bool connectWiFi(unsigned long timeoutMs) {
  String ssid = savedWifiSsid();
  String password = savedWifiPassword();
  if (ssid.length() == 0) {
    Serial.println("No saved Wi-Fi config");
    return false;
  }

  configPortalActive = false;
  if (dnsServerStarted) {
    dnsServer.stop();
    dnsServerStarted = false;
  }
  WiFi.mode(WIFI_STA);
  WiFi.disconnect();
  delay(300);
  WiFi.begin(ssid.c_str(), password.c_str());

  Serial.print("Connecting Wi-Fi: ");
  Serial.println(ssid);
  showMessage("WiFi connecting");

  unsigned long startedAt = millis();
  int dotCount = 0;

  while (WiFi.status() != WL_CONNECTED) {
    delay(500);
    Serial.print(".");
    dotCount++;

    if (dotCount % 10 == 0) {
      wl_status_t status = WiFi.status();
      Serial.print(" status=");
      Serial.println(wifiStatusText(status));
      showMessage("WiFi connecting", wifiStatusText(status));
    }

    if (millis() - startedAt > timeoutMs) {
      wl_status_t status = WiFi.status();
      Serial.println();
      Serial.print("Wi-Fi connect timeout, status=");
      Serial.println(wifiStatusText(status));
      showMessage("WiFi failed", wifiStatusText(status));
      WiFi.disconnect();
      return false;
    }
  }

  Serial.println();
  Serial.print("Wi-Fi connected, IP: ");
  Serial.println(WiFi.localIP());
  configTime(0, 0, "ntp.aliyun.com", "ntp1.aliyun.com");
  syncLocalClockFromNtp();
  showMessage("WiFi connected", WiFi.localIP().toString());
  return true;
}

const char* wifiStatusText(wl_status_t status) {
  switch (status) {
    case WL_IDLE_STATUS: return "IDLE";
    case WL_NO_SSID_AVAIL: return "NO_SSID";
    case WL_SCAN_COMPLETED: return "SCAN_DONE";
    case WL_CONNECTED: return "CONNECTED";
    case WL_CONNECT_FAILED: return "AUTH_FAIL";
    case WL_CONNECTION_LOST: return "LOST";
    case WL_DISCONNECTED: return "DISCONNECTED";
    default: return "UNKNOWN";
  }
}

// ===== HTTP =====

void sendJson(int statusCode, String body) {
  server.sendHeader("Access-Control-Allow-Origin", "*");
  server.send(statusCode, "application/json", body);
}

void sendHtml(int statusCode, String body) {
  server.send(statusCode, "text/html; charset=utf-8", body);
}

void handleConfigPage() {
  String ssid = htmlEscape(savedWifiSsid());
  String body = "<!doctype html><html><head><meta charset=\"utf-8\">"
    "<meta name=\"viewport\" content=\"width=device-width,initial-scale=1\">"
    "<title>EchoMelonCod Setup</title>"
    "<style>*{box-sizing:border-box}body{margin:0;min-height:100vh;display:grid;place-items:center;padding:24px;"
    "font-family:Inter,system-ui,-apple-system,Segoe UI,sans-serif;background:#0f172a;color:#f1f5f9}"
    "main{width:min(460px,100%);background:#1e293b;border:1px solid #334155;border-radius:18px;box-shadow:0 18px 50px rgba(0,0,0,.4);overflow:hidden}"
    ".head{padding:24px 24px 18px;border-bottom:1px solid #334155}.mark{width:38px;height:38px;border-radius:12px;background:#2563eb;color:#fff;"
    "display:grid;place-items:center;font-weight:800;margin-bottom:14px}.eyebrow{margin:0 0 6px;color:#60a5fa;font-size:12px;font-weight:800;letter-spacing:.04em;text-transform:uppercase}"
    "h1{font-size:24px;line-height:1.15;margin:0}.hint{margin:10px 0 0;color:#94a3b8;font-size:14px;line-height:1.5}"
    ".body{padding:20px 24px 24px}.notice{display:flex;justify-content:space-between;gap:12px;padding:10px 12px;margin-bottom:18px;"
    "border-radius:12px;background:#0f172a;border:1px solid #334155;color:#94a3b8;font-size:13px}.notice b{color:#f1f5f9}"
    "label{display:block;margin:14px 0 7px;font-size:13px;font-weight:800;color:#e2e8f0}input{width:100%;height:44px;padding:0 13px;border:1px solid #475569;"
    "border-radius:11px;font-size:15px;outline:none;background:#0f172a;color:#f1f5f9}input:focus{border-color:#2563eb;box-shadow:0 0 0 3px rgba(37,99,235,.2)}"
    "button{width:100%;height:44px;margin-top:18px;border:0;border-radius:11px;background:#2563eb;color:#fff;font-weight:800;font-size:15px;cursor:pointer}"
    "button:active{transform:translateY(1px)}.steps{margin:18px 0 0;padding:14px 16px;border-radius:14px;background:#0f172a;color:#94a3b8;font-size:13px;line-height:1.7}"
    ".steps strong{color:#e2e8f0}.reset{display:block;margin-top:16px;color:#94a3b8;text-align:center;font-size:13px;text-decoration:none}.reset:hover{color:#60a5fa}"
    "</style></head><body><main>"
    "<section class=\"head\"><div class=\"mark\">E</div><p class=\"eyebrow\">EchoMelonCod</p><h1>Connect to your Wi-Fi</h1>"
    "<p class=\"hint\">Save the network used by this screen. After reboot, use the shown IP in EchoMelonCod desktop app.</p></section>"
    "<section class=\"body\"><div class=\"notice\"><span>Setup network</span><b>AP: EchoMelonCod-Setup</b></div>"
    "<form method=\"post\" action=\"/save\">"
    "<label for=\"ssid\">Wi-Fi name</label><input id=\"ssid\" name=\"ssid\" value=\"" + ssid + "\" placeholder=\"Home Wi-Fi\" required maxlength=\"64\" autocomplete=\"off\">"
    "<label for=\"password\">Password</label><input id=\"password\" name=\"password\" type=\"password\" placeholder=\"Leave blank for open Wi-Fi\" maxlength=\"64\">"
    "<button type=\"submit\">Save and reboot</button></form>"
    "<div class=\"steps\"><strong>Next:</strong> wait for restart, read the IP on screen or serial monitor, then enter it in the desktop app Settings.</div>"
    "<a class=\"reset\" href=\"/reset\">Clear saved Wi-Fi</a></section></main></body></html>";
  sendHtml(200, body);
}

void handleSaveWifi() {
  String ssid = server.arg("ssid");
  String password = server.arg("password");
  ssid.trim();

  if (ssid.length() == 0) {
    sendHtml(400, "<p>Missing Wi-Fi name.</p><p><a href=\"/\">Back</a></p>");
    return;
  }

  saveWifiConfig(ssid, password);
  sendHtml(200, "<p>Saved. EchoMelonCod is rebooting.</p>");
  showMessage("WiFi saved", "Restarting");
  delay(800);
  ESP.restart();
}

void handleResetWifi() {
  clearWifiConfig();
  sendHtml(200, "<p>Wi-Fi config cleared. EchoMelonCod is rebooting.</p>");
  showMessage("WiFi cleared", "Restarting");
  delay(800);
  ESP.restart();
}

void handlePing() {
  StaticJsonDocument<192> doc;
  doc["ok"] = true;
  doc["device"] = "DisplayHub ESP32-C3";
  doc["version"] = FIRMWARE_VERSION;
  doc["ip"] = configPortalActive ? WiFi.softAPIP().toString() : WiFi.localIP().toString();
  doc["mode"] = configPortalActive ? "setup" : "station";

  String body;
  serializeJson(doc, body);
  sendJson(200, body);
}

void handleQuota() {
  if (!server.hasArg("plain")) {
    sendJson(400, "{\"ok\":false,\"error\":\"missing_body\"}");
    return;
  }

  String body = server.arg("plain");
  Serial.print("POST usage ");
  Serial.println(body);

  StaticJsonDocument<768> doc;
  DeserializationError error = deserializeJson(doc, body);

  if (error) {
    Serial.print("JSON parse failed: ");
    Serial.println(error.c_str());
    sendJson(400, "{\"ok\":false,\"error\":\"invalid_json\"}");
    showMessage("JSON error");
    return;
  }

  JsonObject fiveHour = doc["fiveHour"];
  JsonObject weekly = doc["weekly"];

  // A partial/old payload must never overwrite a valid sample with zeroes.
  // BLE already gets this guard; keep HTTP on the same contract.
  if (fiveHour.isNull() || weekly.isNull() ||
      !fiveHour["remaining"].is<int>() || !weekly["remaining"].is<int>()) {
    Serial.println("Quota payload missing required fields");
    sendJson(400, "{\"ok\":false,\"error\":\"invalid_quota\"}");
    return;
  }

  planName = doc["plan"] | "Codex";
  lastRefresh = doc["lastRefresh"] | "--:--";

  fiveHourRemaining = constrain(fiveHour["remaining"].as<int>(), 0, 100);
  fiveHourUsed = constrain(fiveHour["used"] | (100 - fiveHourRemaining), 0, 100);
  fiveHourStatus = fiveHour["status"] | "online";
  fiveHourReset = fiveHour["reset"] | "--";
  fiveHourLabel = fiveHour["label"] | "5H";

  weeklyRemaining = constrain(weekly["remaining"].as<int>(), 0, 100);
  weeklyUsed = constrain(weekly["used"] | (100 - weeklyRemaining), 0, 100);
  weeklyStatus = weekly["status"] | "online";
  weeklyReset = weekly["reset"] | "--";
  weeklyLabel = weekly["label"] | "7D";

  // Derive overall status from window status (prefer fiveHour, fallback weekly)
  overallStatus = fiveHourStatus;
  if (overallStatus == "online" || overallStatus == "starting") {
    overallStatus = weeklyStatus;
  }
  if (overallStatus == "" || overallStatus == "empty") {
    overallStatus = "online";
  }

  drawScreen();
  sendJson(200, "{\"ok\":true}");
}

void handleStatus() {
  if (!server.hasArg("plain")) {
    sendJson(400, "{\"ok\":false,\"error\":\"missing_body\"}");
    return;
  }

  String body = server.arg("plain");
  Serial.print("POST status ");
  Serial.println(body);

  StaticJsonDocument<192> doc;
  DeserializationError error = deserializeJson(doc, body);
  if (error) {
    sendJson(400, "{\"ok\":false,\"error\":\"invalid_json\"}");
    return;
  }

  overallStatus = doc["status"] | "error";
  showStatusScreen(overallStatus);
  sendJson(200, "{\"ok\":true}");
}

void handleScene() {
  if (!server.hasArg("plain")) {
    sendJson(400, "{\"ok\":false,\"error\":\"missing_body\"}");
    return;
  }

  String body = server.arg("plain");
  Serial.print("POST scene ");
  Serial.println(body);
  applySceneJson(body);
  sendJson(200, "{\"ok\":true}");
}

void handleOptions() {
  server.sendHeader("Access-Control-Allow-Origin", "*");
  server.sendHeader("Access-Control-Allow-Methods", "GET,POST,OPTIONS");
  server.sendHeader("Access-Control-Allow-Headers", "Content-Type");
  server.send(204);
}

void setupRoutes() {
  if (routesRegistered) {
    return;
  }

  Serial.println("Registering HTTP routes");
  server.on("/", HTTP_GET, handleConfigPage);
  server.on("/save", HTTP_POST, handleSaveWifi);
  server.on("/reset", HTTP_GET, handleResetWifi);
  server.on("/ping", HTTP_GET, handlePing);
  server.on("/api/usage", HTTP_POST, handleQuota);
  server.on("/api/usage", HTTP_OPTIONS, handleOptions);
  server.on("/api/status", HTTP_POST, handleStatus);
  server.on("/api/status", HTTP_OPTIONS, handleOptions);
  server.on("/api/scene", HTTP_POST, handleScene);
  server.on("/api/scene", HTTP_OPTIONS, handleOptions);
  server.onNotFound([]() {
    if (configPortalActive) {
      handleConfigPage();
      return;
    }
    sendJson(404, "{\"ok\":false,\"error\":\"not_found\"}");
  });
  routesRegistered = true;

  if (!serverStarted) {
    Serial.println("Starting HTTP server");
    server.begin();
    serverStarted = true;
    Serial.println("HTTP server started");
  }
}

void startConfigPortal(String reason) {
  configPortalActive = true;
  WiFi.mode(WIFI_AP);
  bool apStarted = WiFi.softAP(SETUP_AP_SSID, SETUP_AP_PASSWORD);
  delay(300);

  IPAddress apIp = WiFi.softAPIP();
  if (apStarted) {
    dnsServer.start(DNS_PORT, "*", apIp);
    dnsServerStarted = true;
  }

  Serial.print("Config portal active: ");
  Serial.println(reason);
  Serial.print("AP started: ");
  Serial.println(apStarted ? "YES" : "NO");
  Serial.print("AP SSID: ");
  Serial.println(SETUP_AP_SSID);
  Serial.print("AP password: ");
  Serial.println(SETUP_AP_PASSWORD);
  Serial.print("AP IP: ");
  Serial.println(apIp);
  showMessage(apStarted ? "Setup WiFi" : "AP failed", apIp.toString());
  setupRoutes();
}

void setup() {
  Serial.setRxBufferSize(8192);
  Serial.begin(921600);
  delay(1000);

  Serial.println();
  Serial.println("DisplayHub ESP32-C3 HTTP+BLE START");

  pinMode(BOOT_PIN, INPUT_PULLUP);

  SPI.begin(TFT_SCLK, -1, TFT_MOSI, -1);

  display.init(240, 240, SPI_MODE3);
  display.setSPISpeed(40000000);
  display.setRotation(3);
  display.fillScreen(COLOR_BG);

  pinMode(TFT_BL, OUTPUT);
  digitalWrite(TFT_BL, HIGH);

  displayReady = true;
  buildGradientLut();
  loadDisplayTransform();
  applyTheme();
  applyDisplayTransform();
  Serial.println("ST7789 init OK");

  showMessage("Booting");

  if (!connectWiFi()) {
    // BLE-only is the normal mode for DisplayHub. Keeping the WiFi AP alive
    // together with BLE exhausts NimBLE buffers on the C3 and causes periodic
    // disconnects, so turn WiFi off unless a saved network was available.
    Serial.println("WiFi unavailable, BLE-only mode");
    WiFi.mode(WIFI_OFF);
    wifiEnabled = false;
  } else {
    wifiEnabled = true;
    setupRoutes();
  }
  setupBle();
  drawWaitingScene();
}

void loop() {
  if (Serial.available() > 0) {
    String command = Serial.readStringUntil('\n');
    command.trim();
    if (command == "boot" || command == "cycle") {
      cycleScene();
    } else if (command == "ping") {
      Serial.println("PONG");
    } else if (command == "time" || command == "TIME") {
      printLocalClock();
    } else if (command == "version" || command == "VERSION") {
      Serial.print("VERSION ");
      Serial.println(FIRMWARE_VERSION);
    } else if (command.startsWith("{")) {
      applySceneJson(command);
    }
  }

  static uint32_t lastLocalClockTick = 0;
  if (millis() - lastLocalClockTick >= 200) {
    lastLocalClockTick = millis();
    updateLocalClock();
  }

  static uint32_t lastNtpSync = 0;
  if (millis() - lastNtpSync >= 30000) {
    lastNtpSync = millis();
    // Only use Wi-Fi/NTP when the PC clock has been absent for a while.
    if (millis() - lastPcClockMillis > 5000) {
      syncLocalClockFromNtp();
    }
  }

  if (sceneDirty) {
    sceneDirty = false;
    clockDirty = false;
    partialDirty = false;
    drawActiveScene();
  } else if (clockDirty) {
    clockDirty = false;
    updateClockScene();
  } else if (partialDirty) {
    partialDirty = false;
    updateScenePartial();
  }

  static bool lastBoot = digitalRead(BOOT_PIN);
  static bool bootDown = false;
  static unsigned long bootAt = 0;
  bool bootNow = digitalRead(BOOT_PIN);
  if (lastBoot == HIGH && bootNow == LOW) {
    bootDown = true;
    bootAt = millis();
  } else if (lastBoot == LOW && bootNow == HIGH) {
    if (bootDown) {
      unsigned long held = millis() - bootAt;
      if (activeScene == "maimemo") {
        if (held >= 2800) {
          cycleScene();
        } else if (held >= 1800) {
          sendStudyKey("forget");
          studyPhase = "prompt";
        } else if (held >= 800) {
          sendStudyKey("vague");
          studyPhase = "prompt";
        } else if (studyPhase == "answer") {
          sendStudyKey("know");
          studyPhase = "prompt";
        } else {
          sendStudyKey("reveal");
          studyPhase = "answer";
        }
      } else if (held >= 60) {
        cycleScene();
      }
    }
    bootDown = false;
  }
  lastBoot = bootNow;

  if (restartAdvertising) {
    delay(300);
    startBleAdvertising();
    restartAdvertising = false;
    Serial.println("BLE advertising restarted");
  }

  if (configPortalActive && dnsServerStarted) {
    dnsServer.processNextRequest();
  }
  server.handleClient();

  if (wifiEnabled && !configPortalActive && WiFi.status() != WL_CONNECTED) {
    Serial.println("Wi-Fi disconnected, reconnecting");
    showMessage("WiFi reconnect");
    if (!connectWiFi(15000)) {
      startConfigPortal("Reconnect failed");
    }
  }
}
