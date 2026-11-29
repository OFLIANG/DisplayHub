# 墨墨背单词联动：最终方案

> 官方 OpenAPI 已核对：<https://open.maimemo.com/>  
> 结论版本：DisplayHub 0.4.0  
> 目标：小屏可学习、官方后台可同步、多端一致、模块可独立启停。
>
> **2026-11-29 最终调整：不使用 iPhone 常亮方案。改为 PC 后台 WebView2 打开墨墨网页版，切到墨墨场景时自动启动、自动恢复登录、自动进入学习页。**

## 0. 后台网页引擎（当前最终方向）

```text
硬件切到“墨墨”场景
  ↓
DisplayHub 启动隐藏的 WebView2
  ↓
恢复墨墨网页登录态，打开学习页
  ↓
读取当前单词/官方释义/DOM
  ↓
渲染 240×240 图像，串口发给 ESP32
  ↓
用户按 BOOT
  ↓
DisplayHub 通过 JS/DOM 触发网页按钮
  ↓
墨墨网页完成学习并同步后台
```

特点：

- 不需要 iPhone 亮屏/前台
- 不需要手机蓝牙键盘
- 不需要系统键盘焦点
- 浏览器窗口隐藏，用户只看到 ESP32 屏幕
- 官方网页是学习写入口，后台自动同步
- 离开墨墨场景时停止/挂起 WebView2，释放资源

前提：

- 第一次需要登录墨墨网页版
- 登录态会持久化；过期时需要一次重新登录
- 墨墨网页版必须允许在 WebView2 中运行
- PC 必须开机
- 需要验证网页 DOM 能读到当前单词和释义

## 1. 最终决策

采用：

```text
电脑端 DisplayHub（API 读取/卡片渲染）
  + iPhone 墨墨 App（唯一学习写入口）
  + 墨墨 Open API（只读进度/队列/拼写）
  + ESP32 小屏 + BLE HID 键盘（显示 + 控制）
```

iPhone 专用链路：

```text
PC 读 API → 串口发图像/进度 → ESP32
ESP32 BOOT → BLE HID 键盘 → iPhone 墨墨 App
iPhone 墨墨 App → 官方后台同步
```

不采用：

- ESP32 直接调用墨墨写接口提交“认识/忘记”
- 逆向墨墨 App 私有协议/伪造官方手柄
- 让 ESP32 成为完全独立的学习客户端
- 用本地数据库伪造学习记录再“补同步”
- 从 Windows 读取 iPhone 屏幕（不稳定、无可靠系统接口）

原因：官方 Open API 提供学习进度、队列、拼写、加词、提前复习，但**没有公开“提交复习反馈”的写接口**。复习结果必须由官方 App 产生。

官方介绍页也明确：

- 开放 API 核心是云词本、词汇查询、学习数据读取
- 个人使用直接在墨墨 App 获取个人 Token
- 只有对外分享给其他用户时，才需要开放平台创建应用
- 官方没有把“提交某次复习结果”列为 API 能力

参考：<https://www.maimemo.com/pages/openapi/introduction>

## 2. 数据流（iPhone 最终版）

```text
墨墨 Open API（只读）
   │ 今日进度 / 未完成词 / 单词拼写
   ▼
DisplayHub MaimemoModule
   │ 1. 生成 240×240 单色卡片（本地词典兜底释义）
   │ 2. 串口发送图像
   ▼
ESP32 显示单词/进度
   │ 用户按 BOOT
   ▼
ESP32 BLE HID 键盘
   │ 3. 直接向 iPhone 发送键盘按键
   ▼
iPhone 墨墨 App
   │ 4. 原生完成复习，写入墨墨后台
   ▼
手机 / 网页 / 其他端自动同步
   │
   └─ PC 再通过 Open API 读取最新进度
```

关键点：

- **写入口只有一个：iPhone 墨墨 App**
- ESP32 不再依赖电脑键盘桥接
- PC 只负责 API 读取和图像渲染
- ESP32 不保存 Token，不直连墨墨
- 硬件按键最终变成 iPhone 官方 App 的键盘动作
- 官方后台同步后，PC 再读最新进度刷新屏幕

## 3. 账号与 Token 方案

### 3.1 个人自用：不要创建开放平台应用

从墨墨 App 获取个人 Token：

```text
我的 → 更多设置 → 实验功能 → 开放 API
```

- 不需要主页、回调、应用审核
- Token 有效期以 App 页面显示为准；网页来源约 7 天，App 个人 Token 通常更稳
- 不是每天更换；过期后重新复制
- 过期后重新获取
- 适合 0.4.0 原型

### 3.1.4 官方 API 不返回内置中文释义

实测（个人 Token，已开启自动同步）：

```text
GET /study/get_study_progress       成功，total=300
POST /study/get_today_items         成功，返回未完成单词拼写
POST /study/query_study_records     成功，计划单词数 641
GET /vocabulary?spelling=relation   成功，只返回 id + spelling
GET /interpretations?voc_id=...     成功，但返回空数组
GET /phrases?voc_id=...             成功，但返回空数组
```

结论：

- Open API 能返回**单词拼写、学习进度、计划记录**
- `/interpretations` 只返回用户自定义释义，不返回墨墨内置中文释义
- 不能只靠 API 在硬件上显示“墨墨官方释义”

因此最终显示方案改为：

```text
当前词/释义：优先读取官方 App/网页当前卡片
进度/队列：Open API
兜底：本地词典
```

电脑端增加 `IStudyCardSource` 抽象：

| 实现 | 用途 |
|---|---|
| `WebDomStudyCardSource` | 墨墨网页版，直接读 DOM，最稳 |
| `WindowsUiaStudyCardSource` | Windows 客户端，UI Automation |
| `OcrStudyCardSource` | 前两者不可用时的 OCR 兜底 |
| `LocalDictionaryStudyCardSource` | 完全离线兜底，释义可能与墨墨不同 |

硬件仍然只显示 PC 渲染的 240×240 图像，不直接依赖 API 释义。

### 3.5 iPhone 路线（当前用户）

iPhone 不能像网页版一样被电脑读取 DOM，也不能在 Windows 上稳定镜像当前页面。因此最终路线是：

```text
iPhone 墨墨 App = 学习动作发生地 + 官方同步
ESP32 = BLE HID 蓝牙键盘 + 进度/单词显示
PC = Open API 读取进度/队列 + 渲染图像
```

链路：

```text
BOOT 按键
  ↓
ESP32 通过 BLE HID 向 iPhone 发送键盘按键
  ↓
iPhone 墨墨 App 原生完成显示答案/认识/模糊/忘记
  ↓
墨墨后台自动同步
  ↓
PC 通过 Open API 读取最新进度/队列
  ↓
ESP32 更新屏幕
```

限制：

- iPhone 屏幕内容电脑读不到
- Open API 不返回内置中文释义
- 小屏只能显示：单词拼写、进度、队列、可选的本地词典释义
- 完整官方释义仍然要看 iPhone
- PC 仍需开机，负责 API 和图像渲染
- 需要 iPhone 能识别 ESP32 的 BLE 键盘，并在墨墨 App 里完成按键映射

**必须先用一个普通蓝牙键盘在 iPhone 墨墨 App 里测试**：

1. iPhone 蓝牙连接键盘
2. 进入墨墨复习页
3. 我的 → 手柄设置，确认能看到键盘/手柄映射
4. 测试显示答案、认识、忘记是否能被触发

如果普通蓝牙键盘都不能控制墨墨，ESP32 HID 也做不到，需要改 Android 镜像/OCR 或官方合作。

已确认：普通蓝牙键盘连接 iPhone 后，**空格 / 1 / 2 / 3 均可以控制墨墨**：

```text
Space = 显示答案
1     = 认识
2     = 模糊
3     = 忘记
```

因此路线正式锁定：

```text
ESP32 BLE HID 键盘
+ 单 BOOT
+ PC Open API 读取
+ PC 渲染图像
+ 本地词典兜底
```

不再需要 PC 键盘桥接手机。

常见默认键位（以 App 内「键盘设置」为准）：

| 按键 | 动作 |
|---|---|
| Space | 显示答案 |
| 1 | 认识 |
| 2 | 模糊 |
| 3 | 忘记 |
| Esc / Backspace | 返回上一个 |

注意：部分用户的「认识 / 模糊 / 忘记」在 App 里显示为“未设”，需要在：

```text
我的 → 手柄设置 → 键盘设置
```

手动绑定。只有 Space 有反应、数字键没反应，通常不是 HID 问题，而是这些动作没有绑定。

### 3.2 对外分发：才需要「新建应用」

- 应用模板：**后端应用**
- 需要公网 HTTPS 主页和回调
- 需要后端保管 `client_secret`
- 用户 OAuth 授权一次
- 用 `refresh_token` 自动换新 `access_token`
- 不在桌面客户端/ESP32 固件中放 secret

截图中的 24 小时 Access Token 如果直接写死，确实需要每天换；产品化必须做刷新，不能要求用户每天操作。

### 3.3 权限范围

MVP 只需要：

```text
open.memo.content.read   读单词/释义
open.memo.study.read     读学习进度/记录
```

不需要：

```text
open.memo.content        写内容
open.memo.study          写学习计划
open.markji.*            记忆卡
```

### 3.4 安全

- Token 使用 Windows DPAPI 加密
- 不写日志、不进截图、不进仓库
- 显示到期时间
- 鉴权失败提示重新授权
- 已经出现在截图/聊天中的 Token 立即撤销

## 4. 模块架构

### 4.1 电脑端

```text
ModuleHost
 ├─ MaimemoModule
 │   ├─ MaimemoTokenStore
 │   ├─ MaimemoApiClient（只读官方 API）
 │   ├─ MaimemoStudySession（当前词/阶段/进度）
 │   ├─ MaimemoCardRenderer（240×240 图像）
 │   └─ MaimemoKeyController（官方 App 快捷键）
 ├─ SceneHost（通用场景发布）
 ├─ HotkeyRegistry（热键注册/冲突检测）
 └─ WebRouteRegistry（/api/modules/maimemo）
```

模块规则：

- 独立 `CancellationTokenSource`
- 独立启动/停止/故障状态
- 不直接操作 `SceneStore`
- 不直接注册全局热键
- 禁用模块时注销全部订阅/定时器/路由
- 单个模块异常不影响时钟/系统/DeepSeek/Codex

### 4.2 固件端

固件只增加**通用学习场景**，不绑定墨墨：

```json
{"v":3,"op":"scene","id":"maimemo","kind":"study",
 "phase":"prompt","word":"abandon","phonetic":"/əˈbændən/",
 "progress":"3/20","image":1,"seq":42}
```

图像：

```json
{"v":3,"op":"image","id":"maimemo","seq":42,
 "format":"mono","width":240,"height":240,"crc":123456}
```

按键：

```json
{"v":3,"op":"key","module":"maimemo","key":"reveal","seq":42}
```

语义键固定：

```text
reveal / know / vague / forget / undo / prev / next / speak
```

以后接入其他学习模块时复用同一套场景和事件，不需要改固件主架构。

## 5. 中文显示

当前固件没有中文字库，不能可靠显示中文释义和音标。

最终选择：

- **PC 渲染整张 240×240 单色卡片**
- 串口发送 1-bit 图像
- 约 7.2KB/屏，115200 下约 0.7 秒
- 只在换词/翻面/进度变化时发送
- ESP32 只负责显示，不处理字体

这样中文、音标、例句、排版都在 PC 侧解决，模块之间保持低耦合。

释义来源优先级：

1. 官方网页版当前卡片 DOM（推荐 MVP）
2. Windows 客户端 UI Automation
3. OCR 兜底
4. 本地词典兜底（界面标注“本地释义”）

Open API 只提供单词拼写/进度/计划，不提供内置中文释义。

## 6. 硬件按键：最终只使用 BOOT 一个键

当前硬件约束：**只有 GPIO9 BOOT 一个可用按键**。因此 0.4.0 不再要求增加 GPIO4/5/6/7，硬件不改。

### 6.1 单键状态机

学习模块外：

| 操作 | 行为 |
|---|---|
| 短按 | 切换场景（保留原行为） |
| 长按 0.8 秒 | 进入墨墨学习模块 |

学习模块内、显示单词时：

| 操作 | 行为 |
|---|---|
| 短按 | 显示答案 |
| 双击 | 模糊 + 下一词 |
| 长按 0.8–2 秒 | 忘记 + 下一词 |
| 长按超过 2 秒 | 退出学习模块 |

学习模块内、已显示答案时：

| 操作 | 行为 |
|---|---|
| 短按 | 认识 + 下一词 |
| 双击 | 模糊 + 下一词 |
| 长按 0.8–2 秒 | 忘记 + 下一词 |
| 长按超过 2 秒 | 退出学习模块 |

电脑快捷键仍保留完整的：

```text
显示答案 / 认识 / 模糊 / 忘记 / 撤销 / 上一个 / 下一个
```

其中**撤销**只放在电脑快捷键，避免单键手势过多。

### 6.2 单键的取舍

- 好处：完全不用改硬件，不焊按键
- 好处：短按仍然保留原来的场景切换
- 代价：无法一眼看到“认识/模糊/忘记”三个独立键
- 代价：误操作只能靠电脑 `Ctrl+Alt+Z` 撤销
- 代价：连续快速操作不如四键顺手

如果以后想提升手感，再把四键作为 **可选扩展**：

```text
GPIO4 REVEAL / GPIO5 KNOW / GPIO6 VAGUE / GPIO7 FORGET
```

0.4.0 不依赖这四个键。

### 6.3 iPhone 模式下的单键去向

iPhone 场景下 BOOT 不再只是本地状态机，而是产生 **BLE HID 键盘事件**：

| BOOT 手势 | 发送到 iPhone 的语义 |
|---|---|
| 短按（提示态） | 显示答案 |
| 短按（答案态） | 认识 / 下一词 |
| 双击 | 模糊 |
| 长按 0.8–2 秒 | 忘记 |
| 长按超过 2 秒 | 退出学习 |

具体键码由设置页配置，必须和 iPhone 墨墨 App「手柄设置」保持一致。

## 7. 电脑快捷键

保留现有场景键：

```text
Ctrl+Alt+1  时钟
Ctrl+Alt+2  系统
Ctrl+Alt+3  DeepSeek
Ctrl+Alt+4  Codex
```

新增墨墨模块：

| 快捷键 | 动作 |
|---|---|
| `Ctrl+Alt+M` | 进入/退出墨墨模块 |
| `Ctrl+Alt+Space` | 显示答案 / 下一张 |
| `Ctrl+Alt+Enter` | 认识 |
| `Ctrl+Alt+;` | 模糊 |
| `Ctrl+Alt+Backspace` | 忘记 |
| `Ctrl+Alt+Z` | 撤销 |
| `Ctrl+Alt+Up` | 上一个 |
| `Ctrl+Alt+Down` | 下一个（预览） |
| `Ctrl+Alt+Shift+1..9` | 预留给后续模块 |

全部可自定义；注册时检测冲突；模块禁用自动注销。

## 8. API 使用策略

| 数据 | 频率 | 说明 |
|---|---:|---|
| Token 校验 | 启动/手动 | 过期提示 |
| 今日进度 | 15 秒 | finished/total |
| 未完成词 | 5 秒（学习中） | 推断当前词 |
| 单词释义/例句 | 按词缓存 | 不重复请求 |
| 学习记录 | 低频/手动 | 不写入 |

限速控制：

```text
10 秒 20 次
60 秒 40 次
5 小时 2000 次
```

请求串行队列、失败退避、缓存优先。

## 9. 当前词准确性

官方 API 没有“当前屏幕单词”字段，只有今日列表和完成状态。

MVP：

1. `get_today_items(is_finished:false)` 按 `order` 取第一条
2. 用户完成反馈后等待 1~2 秒
3. 重新拉取列表
4. 以官方 App 当前状态为准

风险：用户同时在手机操作时，硬件可能短暂显示旧词。

缓解：

- 屏幕显示“以墨墨 App 当前词为准”
- 下一轮轮询校正
- 后续可加 Windows UI Automation/OCR 校验当前词

不根据猜测结果写后台，避免和官方算法冲突。

## 10. 失败降级

| 情况 | 行为 |
|---|---|
| Token 过期 | 提示重新授权 |
| API 限流 | 退避，显示缓存 |
| 官方 App 未打开 | 提示“请打开墨墨”，不按键 |
| 窗口未聚焦 | 尝试聚焦，失败提示 |
| 串口断开 | 保留最后一屏，显示“等待电脑” |
| 电脑关机 | 不能学习；硬件时钟继续走 |
| 用户同时用手机 | 轮询校正 |

## 11. 版本计划

### 0.4.0 MVP

- ModuleHost / IDisplayModule / 热键注册表
- 个人 Token 保存与校验
- Open API 读取进度/未完成词/队列
- PC 渲染 1-bit 图像，串口传输
- **ESP32 BLE HID 键盘**，直接控制 iPhone 墨墨 App
- 单 BOOT：显示答案/认识/模糊/忘记/退出
- PC 快捷键用于调试和备份操作
- 本地词典兜底中文释义
- 模块开关；禁用不影响其他场景

### 0.4.1（可选）

- 只有你以后想加实体键时才做
- GPIO4/5/6/7 四键
- 去抖/长按/事件队列
- 不阻塞 0.4.0 的单 BOOT 方案

### 0.5.0

- OAuth + refresh token（仅对外分发时）
- BLE 图像分块/压缩
- 发音、错词本、统计
- 官方开放平台应用审核（对外分发）

## 12. 验收标准

- 显示今日进度、队列和当前词
- 单 BOOT 通过 iPhone 墨墨 App 完成显示答案/认识/模糊/忘记
- 官方 App 后台记录变化，手机/网页同步
- 不向墨墨 API 提交伪造复习结果
- 禁用模块后其他场景、串口、烧录正常
- 中文释义/音标可读（本地词典或官方页面）
- Token 过期/鉴权失败有明确提示
- 热键冲突可检测、可恢复默认

## 13. 你现在需要做的（iPhone 个人自用）

1. **撤销截图里已经暴露的 Token**
2. 从 iPhone 墨墨 App 获取个人 Token：
   - 我的 → 更多设置 → 实验功能 → 开放 API
   - **不要**创建开放平台应用
3. 用一个普通蓝牙键盘测试 iPhone 墨墨：
   - iPhone 蓝牙连接键盘
   - 进入墨墨复习页
   - 我的 → 手柄设置，确认能看到键盘/手柄映射
   - 测试显示答案、认识、忘记是否能触发
4. 硬件不需要改：
   - 只用现有 BOOT / GPIO9
   - 不需要焊 GPIO4/5/6/7
5. Token 保持本地保存，不发聊天/截图
6. 确认是否接受：
   - 小屏显示单词/进度/本地词典释义
   - 完整官方释义仍看 iPhone

## 14. 我会实现的 0.4.0

- 模块宿主 + 独立生命周期
- 个人 Token 本地保存（DPAPI）+ 过期提示
- Open API 只读进度/未完成词/队列
- PC 渲染 240×240 单色卡片，串口发送
- ESP32 BLE HID 键盘，配对 iPhone
- BOOT 单键手势 → HID 按键
- 本地词典兜底释义
- 不创建应用、不做 OAuth、不改硬件

## 15. 最终结论

```text
能做：iPhone 墨墨 App 学习 + ESP32 单键遥控 + 进度显示
不能做：电脑读取 iPhone 屏幕/官方释义，或硬件独立写回
个人自用：个人 Token + PC 读 API + ESP32 BLE HID
硬件：只用现有 BOOT，一个键
Token：以实际有效期为准，不需要每天换；过期后重新获取
```

## 16. 参考

- [墨墨 Open API](https://open.maimemo.com/)
- [开放 API 功能介绍](https://memodocs.maimemo.com/docs/PNvOw2E1AivPtlkRlQgce1W1n2c)
- [开放平台](https://memodocs.maimemo.com/docs/open)
- [学习 API](https://github.com/maimemo/memo-skills/blob/main/memo-api/references/study-api.md)
- [外接键盘/手柄](https://memodocs.maimemo.com/docs/OxvKwPNcTi8PR4k6Xzyc8Ad5nMd)
