# DisplayHub 公众号文章

## 文件

- `displayhub-wechat.html`：本地预览版，图片使用 `images/` 相对路径
- `displayhub-wechat-cdn.html`：公众号导入版，图片使用 jsDelivr CDN
- `cover.png`：公众号封面（1080×460，2.35:1）
- `images/`：文章所有配图

## 推荐使用流程

1. 先把仓库推送到 GitHub（默认分支为 `master`）
2. 打开 `displayhub-wechat-cdn.html` 检查图片能否正常加载
3. 使用 **135 编辑器 / 秀米 / 壹伴** 的「导入 HTML / 导入文章」功能导入该文件
4. 在公众号后台新建图文，粘贴/同步文章
5. 封面单独上传 `cover.png`
6. 如果第三方编辑器没有导入 HTML 功能：
   - 浏览器打开本地版 HTML
   - 全选复制，粘贴到编辑器
   - 缺失图片从 `images/` 手动上传替换
7. 抖音视频无法在公众号内直接嵌入，保留卡片 + 二维码跳转

## 全自动创建公众号草稿（推荐）

公众号后台的图片上传有反自动化校验，直接在编辑器里粘贴 base64 图片会提示“图片粘贴失败”。更稳定的方式是通过公众号官方 API：

1. 公众号后台 → 设置与开发 → 基本配置，获取 **AppID / AppSecret**
2. 把本机公网 IP 加入 **IP 白名单**
3. 在本机创建（不要提交到 Git）：

```text
%USERPROFILE%\wechat-credentials.json
```

```json
{
  "appid": "wx...",
  "secret": "..."
}
```

4. 运行：

```powershell
python docs\wechat\wechat_draft.py
```

脚本会：

- 获取 access_token
- 上传文章内所有图片到微信素材
- 上传封面，取得 thumb_media_id
- 调用 `draft/add` 创建草稿
- **只创建草稿，不发布**

如果报 `40164`，说明 IP 白名单没配好；如果报权限错误，说明账号未开通草稿 API。

## 浏览器自动化说明

已尝试通过 Playwright 控制已登录的公众号编辑器：

- 标题、作者、正文富文本可以自动填入
- 微信编辑器的图片上传组件不接受自动化文件选择/base64 粘贴，会提示“图片粘贴失败”
- 因此没有保存半成品草稿，测试页已关闭

结论：正文可以浏览器自动化，图片必须走官方 API 或手动上传；全自动优先用 `wechat_draft.py`。


## CDN 说明

CDN 地址格式：

```text
https://cdn.jsdelivr.net/gh/OFLIANG/DisplayHub@master/docs/assets/xxx.png
```

如果仓库默认分支改成 `main`，把 HTML 里的 `@master` 全部替换为 `@main` 即可。

## 标题备选

- 把 AI 额度和北京时间，做进一块 240×240 的小屏
- 我用一块 ESP32 小屏，盯住了 Codex 和 DeepSeek 的额度
- 桌面副屏毕业设计：Codex / DeepSeek / 北京时间 / 电脑状态

## 注意

- 公众号对外链有限制，文中的 GitHub/抖音链接可能需要换成二维码
- 文章里的硬件画面是按固件字体、坐标和实时数据渲染的，不是实拍照片
- 实拍视频通过抖音卡片/二维码观看
- 不要在文章里放任何 API Key、`%APPDATA%` 路径截图或个人信息（个人网站联系方式除外）
