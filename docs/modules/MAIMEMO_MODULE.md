# 墨墨背单词联动模块：可行性、架构与 MVP 方案

> 目标版本：DisplayHub 0.4.0  
> 最终决策与实施版本：[MAIMEMO_FINAL_PLAN.md](MAIMEMO_FINAL_PLAN.md)  
> 本文是完整分析文档，不代表已经获得墨墨官方合作或写权限。

## 1. 结论先行

### 可以做

- **在 ESP32 小屏上显示当前单词、音标、释义、例句、今日进度**
- **用硬件按键/电脑快捷键完成“显示答案、认识、模糊、忘记、撤销、发音”等复习操作**
- **学习结果通过墨墨官方 App/网页写入墨墨后台**，手机、网页、硬件保持同步
- **以“官方客户端作为唯一写入口”的方式实现双向一致**，不伪造学习记录

### 不能直接做

- 不能用墨墨开放 API 直接提交“认识/模糊/忘记”的复习结果
- 不能绕过墨墨 App/网页，让 ESP32 单独成为学习客户端并把结果写回后台
- 不能保证完全离线、无电脑、无手机时的学习与同步

### 关键依据

墨墨已经有官方开放 API，但学习接口目前主要是**读取**：

- 今日进度：`POST /study/get_study_progress`
- 今日单词：`POST /study/get_today_items`
- 学习记录：`POST /study/query_study_records`
- 加入学习计划：`POST /study/add_words`
- 提前复习：`POST /study/advance_study`

文档中没有“提交某次复习反馈（认识/模糊/忘记）”的写接口。  
因此，**复习结果必须回到官方 App/网页里产生**。

好消息是墨墨官方支持**外接键盘/手柄**：

- 仅限 App 复习页面
- 支持记忆反馈按钮、显示答案、发音、返回上一个、确认/取消
- 按键映射可在 App「我的 → 手柄设置」中自定义
- 支持手机、平板、Windows/Mac

这给了一个合规、稳定的落地方案：

```text
ESP32 按键 / 电脑快捷键
        ↓
电脑端把操作转成官方 App 的键盘快捷键
        ↓
墨墨官方 App 完成复习并同步后台
        ↓
电脑端用官方 Open API 读取最新进度/下一个词
        ↓
ESP32 屏幕更新
```

## 2. 可行性矩阵

| 能力 | 可行性 | 方案 |
|---|---|---|
| 读取今日进度、待复习词 | 高 | 官方 Open API |
| 读取单词释义、例句、助记 | 高 | 官方 Open API |
| 小屏显示单词/释义 | 高 | PC 渲染成 240×240 图像传输 |
| 硬件按键完成复习 | 高 | 官方 App 外接键盘/手柄 + PC 转发 |
| 学习结果写回墨墨后台 | 高，但必须经官方 App | 官方 App 原生复习动作 |
| 多端实时一致 | 高 | 官方 App 同步；PC 只读 API |
| 完全脱离电脑/手机学习 | 低 | 官方没有嵌入式 SDK/写接口 |
| 直接调用后台提交复习结果 | 不可行 | 无公开写接口，且不应逆向 |
| 无官方客户端时同步 | 不可行 | 需要官方 App/网页参与 |

## 3. 官方能力与限制

### 3.1 Open API

Base URL：

```text
https://open.maimemo.com/open/api/v1
```

鉴权：

```http
Authorization: Bearer <MAIMEMO_TOKEN>
```

Token 获取：

- App：我的 → 更多设置 → 实验功能 → 开放 API
- 网页：`https://open.maimemo.com/open/api/v1/tokens/openapi`
- 网页来源 Token 约 7 天有效；开放平台 OAuth 应用的 access token 可能只有 24 小时
- 实际有效期以响应里的 `expires_in` 或授权页面显示为准，不能当成永久 Token

限制：

- 学习接口是 **Beta**，可能调整
- 需要打开「自动同步」
- 当日未打开 App 初始化时，数据可能不准确
- 限速：约 20 次/10 秒、40 次/60 秒、2000 次/5 小时
- 没有提交复习反馈的接口
- 对外分发工具需要走开放平台应用审核；个人自用可用个人 Token

### 3.1.1 个人 Token 与「新建应用」的区别

**个人自用**（当前 DisplayHub 原型）：

- 不需要创建开放平台应用
- 从墨墨 App/网页获取个人 access token
- Token 短则 1 天、长则约 7 天，会过期
- 过期后由用户重新复制
- 适合先验证功能，不适合对外分发

**对外分发**（其他墨墨用户也能用）：

- 需要在开放平台「新建应用」
- 用户通过 OAuth 授权，应用获得 access token + refresh token
- 需要处理 refresh token 续期，不能让用户每天重新授权
- 需要应用审核、隐私说明、主页/回调域名
- 需要服务器保管 client_secret（后端应用）

「新建应用」页面各项含义：

| 字段 | 含义 | 注意 |
|---|---|---|
| 应用名称 | 对外展示名称 | 不能包含「墨墨」「MaiMemo」「官方」或暗示官方 |
| 应用描述 | 用途和接入场景 | 说明是 ESP32 学习辅助屏，不冒充官方客户端 |
| 主页 URL | 应用官网 | 必须公网 HTTPS、不能带端口、通常需备案 |
| 应用模板 | 后端应用 / 纯前端应用 | **创建后不可改**；本地桌面程序不适合把 secret 写进客户端 |
| 登录回调地址 | OAuth 回调 | 必须 HTTPS 域名，不允许 localhost、IP、通配符、URL 片段 |
| 授权范围 | API 权限 | 只申请实际用到的：内容读取、学习记录读取；写入权限谨慎 |

对 DisplayHub 这种**本地 Windows 程序**：

- 最简方案是个人 Token，不做 OAuth 应用
- 若以后要分发给其他用户，建议做一个小后端处理 OAuth 回调与 refresh token；桌面端只拿短期 token
- 不要把 client_secret 写进 ESP32 固件或公开仓库

### 3.1.2 Token 会过期

会。Token 不是永久凭证。

- 截图类型的 access token 可能只有约 24 小时
- 个人 Token 也可能约 7 天
- OAuth 应用通常还有 refresh token，可换取新的 access token
- 过期后 API 返回鉴权失败，需要重新授权或刷新
- DisplayHub 0.4.0 必须显示 Token 状态/过期时间，并提供「重新授权」

> 任何出现在截图、聊天、日志里的 Token 都应视为已泄露，应立即撤销并重新生成。

### 3.1.3 是否需要每天换 Token

不一定，取决于 Token 来源：

| 使用方式 | 有效期 | 是否要手动换 |
|---|---:|---|
| 开放平台应用/OAuth Access Token | 约 24 小时 | 有 refresh_token 时自动续期；没有就每天手动换 |
| 墨墨 App 个人 Token | 通常比网页版更稳，但仍会过期 | 过期后手动重新获取，通常不是每天 |
| 网页个人 Token | 约 7 天 | 约每周手动换一次 |
| 对外分发的 OAuth 应用 | Access Token 短期，Refresh Token 较长 | 用户授权一次，程序自动刷新 |

因此：

- **截图里的 24 小时 Token，如果直接写死使用，确实每天要换**
- 正确做法是 OAuth 授权 + `refresh_token` 自动续期
- 个人自用可以先接受约 7 天手动续期，但产品化不能要求用户每天换

0.4.0 的实现顺序：

1. 先用个人 Token 打通原型（接受约 7 天续期）
2. 再做 OAuth + refresh_token；桌面端不保存 client_secret
3. Token 用 DPAPI 保存，界面显示到期时间
4. 过期时提示重新授权，不静默失败

> 截图里的 Access Token 已暴露，无论有效期多长都应立即撤销。

### 3.2 官方外接键盘/手柄

官方文档明确支持：

- 点击认识/模糊/忘记
- 播放单词/例句发音
- 显示答案
- 返回上一个单词
- 确认/取消
- iOS 震动反馈

限制：

- 只支持 App 复习页面
- 需要在 App 内完成按键映射
- 官方手柄使用专用蓝牙名称/协议；第三方设备不能假设能伪装成官方手柄
- **普通键盘快捷键**是更稳妥的第三方路径；具体映射以 App「手柄设置」为准
- 需要官方 App 在前台/获得焦点

### 3.3 不能做的事

- 逆向墨墨 App 私有协议、伪造设备签名
- 直接写墨墨数据库/后台
- 用 API 伪造学习记录
- 把官方手柄的蓝牙名称/协议当作开放协议使用

## 4. 总体架构：模块化、低耦合

### 4.1 电脑端模块宿主

```mermaid
flowchart LR
    H[ModuleHost] --> M[MaimemoModule]
    H --> S[SceneHost]
    H --> K[HotkeyRegistry]
    H --> W[WebRouteRegistry]
    M --> API[IMaimemoApi]
    M --> CTRL[IStudyController]
    M --> IMG[IStudyCardRenderer]
    API --> OFFICIAL[墨墨 Open API]
    CTRL --> CLIENT[官方墨墨 App/网页]
    IMG --> DEV[DeviceCommandSink]
```

核心接口：

```csharp
public interface IDisplayModule
{
    string Id { get; }
    string DisplayName { get; }
    ModuleState State { get; }
    Task StartAsync(ModuleContext context, CancellationToken ct);
    Task StopAsync(CancellationToken ct);
    ValueTask HandleDeviceEventAsync(DeviceEvent evt, CancellationToken ct);
    ValueTask HandleHotkeyAsync(string action, CancellationToken ct);
}
```

`ModuleContext` 只暴露能力，不暴露全局实现：

```csharp
public sealed class ModuleContext
{
    public IModuleSceneSink Scenes { get; }
    public IDeviceCommandSink Device { get; }
    public IModuleSettings Settings { get; }
    public ICredentialReader Credentials { get; }
    public IDiagnosticLogger Logger { get; }
    public IHotkeyRegistrar Hotkeys { get; }
    public IWebRouteRegistrar WebRoutes { get; }
}
```

规则：

- 每个模块独立 `CancellationTokenSource`、独立启动/停止
- 模块异常只影响自己，ModuleHost 捕获并标记 `Faulted`
- 模块不直接操作 `SceneStore`，只通过 `IModuleSceneSink` 发布场景
- 模块不直接注册全局热键，只声明 `HotkeyBinding` 由宿主统一注册/冲突检测
- 模块不直接改固件协议，使用通用 `study` 场景和 `key` 事件
- 设置里可以单独启用/禁用模块；禁用后不留定时器/事件订阅

### 4.2 固件端

固件不包含墨墨账号、Token、API 逻辑。它只做：

1. 显示通用学习卡片
2. 采集按键事件
3. 维护本地交互状态（显示答案/已作答）
4. 发送语义事件给电脑

新增通用协议：

```json
{"v":3,"op":"scene","id":"maimemo","kind":"study","phase":"prompt",
 "word":"abandon","phonetic":"/əˈbændən/","progress":"3/20",
 "image":1,"seq":42}
```

图片模式：

```json
{"v":3,"op":"image","id":"maimemo","seq":42,
 "format":"mono","width":240,"height":240,"crc":123456}
```

后面跟分块数据（串口优先；BLE 需要分块/流控）。

按键事件：

```json
{"v":3,"op":"key","module":"maimemo","key":"reveal","seq":42}
```

固件只认语义键：

```text
reveal / know / vague / forget / undo / prev / next / speak
```

不认“墨墨”品牌，未来背单词/记忆卡模块可以复用同一套 `study` 场景。

### 4.3 为什么用图片而不是固件中文字库

当前固件使用 Adafruit GFX 默认 5×7 ASCII 字体，无法可靠显示中文释义、音标和长例句。

方案对比：

| 方案 | 优点 | 缺点 |
|---|---|---|
| 固件内置中文字库 | 离线可显示 | 字库大、裁剪困难、音标/多语言麻烦 |
| PC 渲染 1-bit 图像 | 字体完整、布局自由、模块独立 | 需要传输约 7.2KB/屏 |
| 只显示英文单词 | 简单 | 无法显示中文释义，学习体验不完整 |

MVP 选择 **PC 渲染 1-bit 240×240 图像**：

- 串口 115200 下约 0.7 秒传完
- 只在换词/翻面/进度变化时传，不是每秒传
- 固件不需要中文字库，Flash 和 RAM 压力小
- 以后可以加 RLE/差分压缩

## 5. 电脑端与硬件端职责

| 工作 | 电脑端 | ESP32 |
|---|---|---|
| 墨墨账号/Token | 保存、刷新、测试 | 不保存 |
| Open API 轮询 | 负责 | 不负责 |
| 当前单词/释义/例句 | 获取、缓存、渲染 | 只显示图像 |
| 官方 App 键盘操作 | 负责 | 不负责 |
| 学习结果写回 | 官方 App | 不写 |
| 显示 | 生成 240×240 图像 | 绘制图像 |
| 按键 | 接收语义事件 | 采集/去抖/长按 |
| 快捷键 | 全局注册、可配置 | 不参与 |
| 多端同步 | 官方 App/后台 | 不参与 |
| 离线 | 显示缓存/错误提示 | 显示最后一屏 + 等待电脑 |

## 6. MVP 方案

### 6.1 最小闭环

```text
1. 用户在设置里填入墨墨 Open API Token
2. 用户打开墨墨官方 App/网页，进入复习页面
3. DisplayHub 拉取今日进度与未完成单词
4. PC 渲染单词卡，通过 USB 串口发给 ESP32
5. 用户按硬件 A 显示答案
6. ESP32 发 key=reveal
7. PC 向墨墨窗口发送已配置的“显示答案”快捷键
8. 用户按 B/C/D 选择认识/模糊/忘记
9. 官方 App 记录并同步后台
10. PC 1~2 秒后重新拉取进度/下一个词
11. ESP32 更新下一张卡
```

### 6.2 当前单词怎么确定

Open API 提供的是“今日单词列表/完成状态/顺序”，不是“当前屏幕上的那一张卡”。

MVP 策略：

1. 取 `get_today_items(is_finished:false)`，按 `order` 排序
2. 默认取第一条作为当前词
3. 用户完成一次反馈后，等待 1~2 秒再拉取
4. 若 PC 检测到官方窗口标题/可访问文本，可作为校验（后续增强）
5. 若用户同时在手机操作，PC 可能短暂滞后；以官方 App 为准，下一轮轮询校正

不把“猜测的下一词”写回后台，避免和官方算法冲突。

### 6.3 反馈动作如何落地

不在 API 里伪造反馈，而是让官方 App 自己记录：

- PC 使用 Win32 `SendInput` 向墨墨窗口发送按键
- 目标窗口必须前台；必要时先 `SetForegroundWindow`
- 用户可在墨墨 App「手柄设置」里把按键映射成自己习惯的键
- DisplayHub 设置里保存同一套键位
- 若窗口未找到/未聚焦：屏幕提示“请打开墨墨”，不排队、不伪造

### 6.4 数据一致性

- **唯一写入口**：墨墨官方 App/网页
- **电脑端只读**：Open API
- **硬件只读 + 控制事件**：不直接写墨墨
- 因此手机、网页、硬件看到的是同一个官方学习状态
- 代价：必须有一个官方客户端在线；硬件不是独立学习客户端

## 7. 硬件按键设计

### 7.1 推荐 4 键 + BOOT

| 按键 | GPIO | 短按 | 长按 |
|---|---|---|---|
| A / REVEAL | GPIO4 | 显示答案 / 下一张 | 撤销 |
| B / KNOW | GPIO5 | 认识 | — |
| C / VAGUE | GPIO6 | 模糊 | — |
| D / FORGET | GPIO7 | 忘记 | 上一个 |
| BOOT | GPIO9 | 切换场景（保留原行为） | 1.5 秒进入/退出学习模块 |

接线：

```text
GPIOx ── 按键 ── GND
内部上拉；按下为 LOW
```

固件做 20ms 去抖、800ms 长按判定、事件队列；按键处理不阻塞显示。

### 7.2 只有 BOOT 时的最小可用

如果暂时不加实体键：

- BOOT 短按：切换场景
- BOOT 长按 1.5 秒：进入墨墨学习模块
- 学习动作全部用电脑快捷键完成
- 屏幕显示当前词/答案

这样不需要改硬件，先验证软件闭环。

### 7.3 按键与学习流程

```text
看到单词
  ↓
A 显示答案
  ↓
B 认识 / C 模糊 / D 忘记
  ↓
自动下一词
  ↓
A 长按撤销（误触时）
```

- 不做“必须按两次确认”，避免打断节奏
- 危险操作“忘记”可配置是否需要长按确认
- 学习模块内按键只发语义事件，不直接改 UI 数据

## 8. 电脑快捷键设计

### 8.1 默认键位

保留现有场景快捷键：

```text
Ctrl+Alt+1  时钟
Ctrl+Alt+2  系统
Ctrl+Alt+3  DeepSeek
Ctrl+Alt+4  Codex
```

新增墨墨模块默认键：

| 快捷键 | 动作 |
|---|---|
| `Ctrl+Alt+M` | 进入/退出墨墨模块 |
| `Ctrl+Alt+Space` | 显示答案 / 下一张 |
| `Ctrl+Alt+Enter` | 认识 |
| `Ctrl+Alt+;` | 模糊 |
| `Ctrl+Alt+Backspace` | 忘记 |
| `Ctrl+Alt+Z` | 撤销 |
| `Ctrl+Alt+Up` | 上一个词 |
| `Ctrl+Alt+Down` | 下一个词（仅预览，不提交） |
| `Ctrl+Alt+Shift+1..9` | 预留给后续模块快捷入口 |

### 8.2 可配置

设置结构：

```json
{
  "moduleId": "maimemo",
  "enabled": true,
  "hotkeys": {
    "toggle": "Ctrl+Alt+M",
    "reveal": "Ctrl+Alt+Space",
    "know": "Ctrl+Alt+Enter",
    "vague": "Ctrl+Alt+;",
    "forget": "Ctrl+Alt+Backspace",
    "undo": "Ctrl+Alt+Z"
  },
  "appKeys": {
    "reveal": "Space",
    "know": "1",
    "vague": "2",
    "forget": "3",
    "undo": "Backspace"
  }
}
```

`appKeys` 必须和墨墨 App「手柄设置」里的键盘映射一致。

### 8.3 冲突规则

- `Ctrl+Alt+1..4` 是场景保留键，不允许模块覆盖
- `Ctrl+Alt+Shift+1..9` 是未来模块保留区
- 注册时检测重复；冲突时拒绝保存并高亮
- 模块禁用/卸载时统一注销热键
- 不对全局 `Ctrl+Alt+Del`、系统 IME 快捷键做拦截
- 如果用户设置与墨墨 App 映射不一致，设置页显示“测试按键”按钮

## 9. 模块生命周期

```text
Disabled
  → Enabled/Starting
  → Running (Idle / Loading / Prompt / Answer / Error)
  → Stopping
  → Disabled
```

- 启用：读取 Token、注册场景/热键/网页路由、启动轮询
- 禁用：取消轮询、注销热键/路由、释放图像缓存
- 故障：`Faulted`，不阻塞其他模块；设置页可重试
- 学习会话停止：保留最后一屏，不继续请求 API

## 10. API 调用与缓存

### 10.1 轮询

| 数据 | 频率 | 说明 |
|---|---:|---|
| 今日进度 | 15 秒 | 显示 finished/total |
| 未完成单词 | 5 秒（学习会话中） | 取当前词 |
| 当前词释义/例句 | 按词缓存 | 同词不重复请求 |
| Token 校验 | 启动/手动 | 过期提示重新授权 |

限速预留：单模块控制在 20 次/10 秒以内；请求串行队列，失败退避。

### 10.2 图像渲染

- PC 生成 240×240 单色位图
- 版式：单词、音标、释义、例句、进度、状态
- 中文/音标全部由 PC 字体渲染
- 只在内容/阶段变化时传输
- 串口优先；BLE 使用分块 + CRC + 重传

## 11. 失败与降级

| 场景 | 行为 |
|---|---|
| Token 缺失/过期 | 显示“请配置墨墨 Token”，不请求 |
| API 限流 | 指数退避，显示上次数据 |
| 官方 App 未打开 | 显示“请打开墨墨”，按键不写 |
| 窗口未聚焦 | 尝试聚焦；失败则提示 |
| 按键映射不一致 | 设置页测试；不自动猜测 |
| 串口断开 | 屏幕保留最后图像，显示“等待电脑” |
| 电脑关机 | 硬件显示最后一屏；不能继续学习/同步 |
| 用户同时在手机学习 | 下一轮 API 轮询校正；以官方 App 为准 |

## 12. 版本与开发拆分

### 0.4.0 MVP

- `IDisplayModule` / `ModuleHost` / 热键注册表
- 墨墨 Token 设置、Open API 读
- 今日进度 + 当前词 + 释义
- PC 渲染 1-bit 图像，串口传输
- 官方 App 键盘转发（显示答案/认识/模糊/忘记/撤销）
- 默认电脑快捷键 + 可配置
- 只有 BOOT 也能完成最小闭环
- 模块开关；禁用不影响时钟/系统/DeepSeek/Codex

### 0.4.1 硬件按键

- GPIO4/5/6/7 四键
- 去抖/长按/事件队列
- 学习场景按键提示
- 按键映射设置

### 0.5.0 增强

- BLE HID 直接控制手机/平板
- 图像 RLE/差分压缩
- 发音（PC TTS/官方 App 发音快捷键）
- 学习统计、错词本、今日完成动画
- 官方开放平台应用审核（如果要分发给其他用户）

## 13. 验收标准

- 配置 Token 后能显示今日进度和当前单词
- 按硬件/电脑快捷键能触发官方 App 的显示答案、认识、模糊、忘记
- 官方 App 后台记录变化，手机/网页刷新后一致
- 电脑端 API 不提交任何伪造学习记录
- 禁用墨墨模块后，其他四场景和固件烧录正常
- 串口/BLE 断开不影响时钟本地走时
- 中文释义、音标在 240×240 屏幕上可读
- 热键冲突可检测、可恢复默认

## 14. 参考

- [墨墨开放 API 功能介绍](https://memodocs.maimemo.com/docs/PNvOw2E1AivPtlkRlQgce1W1n2c)
- [墨墨开放平台](https://memodocs.maimemo.com/docs/open)
- [学习 API](https://github.com/maimemo/memo-skills/blob/main/memo-api/references/study-api.md)
- [墨墨口袋手柄 / 外设功能](https://memodocs.maimemo.com/docs/OxvKwPNcTi8PR4k6Xzyc8Ad5nMd)
- [Open API 技术文档](https://open.maimemo.com/)
