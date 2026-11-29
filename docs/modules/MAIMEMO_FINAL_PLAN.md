# 墨墨背单词联动：最终方案

> 官方 OpenAPI 已核对：<https://open.maimemo.com/>  
> 结论版本：DisplayHub 0.4.0  
> 目标：小屏可学习、官方后台可同步、多端一致、模块可独立启停。

## 1. 最终决策

采用：

```text
电脑端 DisplayHub（桥接/渲染）
  + 墨墨官方 App/网页（唯一学习写入口）
  + 墨墨 Open API（只读内容/进度）
  + ESP32 小屏（显示 + 按键）
```

不采用：

- ESP32 直接调用墨墨写接口提交“认识/忘记”
- 逆向墨墨 App 私有协议/伪造官方手柄
- 让 ESP32 成为完全独立的学习客户端
- 用本地数据库伪造学习记录再“补同步”

原因：官方 Open API 提供内容、学习进度、学习记录、加词、提前复习，但**没有公开“提交复习反馈”的写接口**。复习结果必须由官方 App/网页产生。

## 2. 数据流

```text
墨墨 Open API（只读）
   │ 今日进度 / 未完成词 / 释义 / 例句
   ▼
DisplayHub MaimemoModule
   │ 1. 生成 240×240 单色卡片
   │ 2. 串口发送图像
   ▼
ESP32 显示单词/释义/进度
   │ 用户按：显示答案 / 认识 / 模糊 / 忘记
   ▼
DisplayHub
   │ 3. 向墨墨官方 App/网页发送键盘快捷键
   ▼
墨墨官方 App
   │ 4. 原生完成复习，写入墨墨后台
   ▼
手机 / 网页 / 其他端自动同步
```

关键点：

- **写入口只有一个：墨墨官方 App/网页**
- DisplayHub 不写墨墨数据库
- ESP32 不保存 Token，不直连墨墨
- 硬件操作最终变成官方 App 的键盘动作
- 官方后台同步后，DisplayHub 再读最新进度刷新屏幕

## 3. 账号与 Token 方案

### 3.1 个人自用：不要创建开放平台应用

从墨墨 App 获取个人 Token：

```text
我的 → 更多设置 → 实验功能 → 开放 API
```

- 不需要主页、回调、应用审核
- Token 约 7 天（以页面显示为准）
- 过期后重新获取
- 适合 0.4.0 原型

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

## 6. 硬件按键

### 6.1 推荐 4 键 + BOOT

| 按键 | GPIO | 短按 | 长按 |
|---|---|---|---|
| A REVEAL | GPIO4 | 显示答案 / 下一张 | 撤销 |
| B KNOW | GPIO5 | 认识 | — |
| C VAGUE | GPIO6 | 模糊 | — |
| D FORGET | GPIO7 | 忘记 | 上一个 |
| BOOT | GPIO9 | 切换场景（保留） | 1.5 秒进入/退出学习 |

- 按键接 GND，内部上拉
- 20ms 去抖
- 800ms 长按
- 事件队列，不阻塞显示
- GPIO 以实际板子可用引脚为准

### 6.2 只有 BOOT 的最小版本

- BOOT 短按：场景切换
- BOOT 长按 1.5 秒：进入学习
- 显示答案/认识/模糊/忘记全部用电脑快捷键

这样不用改硬件也能先跑通完整闭环。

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
- Open API 读取进度/未完成词/释义
- PC 渲染 1-bit 图像，串口传输
- 官方 App 键盘转发：显示答案/认识/模糊/忘记/撤销
- 只有 BOOT + 电脑快捷键即可完成闭环
- 模块开关；禁用不影响其他场景

### 0.4.1

- GPIO4/5/6/7 实体键
- 去抖/长按/事件队列
- 学习界面按键提示

### 0.5.0

- OAuth + refresh token
- BLE 图像分块/压缩
- 发音、错词本、统计
- 官方开放平台应用审核（对外分发）

## 12. 验收标准

- 显示今日进度与当前词
- 硬件/快捷键可触发官方 App 的显示答案、认识、模糊、忘记
- 官方 App 后台记录变化，手机/网页同步
- 不向墨墨 API 提交伪造复习结果
- 禁用模块后其他场景、串口、烧录正常
- 中文释义/音标可读
- Token 过期/鉴权失败有明确提示
- 热键冲突可检测、可恢复默认

## 13. 最终结论

```text
能做：官方客户端在线时的“小屏学习 + 远程操作 + 官方同步”
不能做：完全脱离官方客户端的独立学习/写回
推荐：0.4.0 先做个人 Token + PC 中转 + 官方 App 键盘桥
产品化：OAuth 后端 + refresh token，用户不需要每天换 Token
```

## 14. 参考

- [墨墨 Open API](https://open.maimemo.com/)
- [开放 API 功能介绍](https://memodocs.maimemo.com/docs/PNvOw2E1AivPtlkRlQgce1W1n2c)
- [开放平台](https://memodocs.maimemo.com/docs/open)
- [学习 API](https://github.com/maimemo/memo-skills/blob/main/memo-api/references/study-api.md)
- [外接键盘/手柄](https://memodocs.maimemo.com/docs/OxvKwPNcTi8PR4k6Xzyc8Ad5nMd)
