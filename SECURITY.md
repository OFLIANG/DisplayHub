# Security

**简体中文** · [English](SECURITY.en.md)

## 不会收集你的数据

DisplayHub 没有后端服务器。API Key、余额和本机用量都留在你的电脑上：

- DeepSeek Key 使用 Windows DPAPI 加密，仅当前 Windows 用户可解密
- 余额请求由本机直接发往 `https://api.deepseek.com`
- 本机 DSH 会话只读，不上传

## 请不要提交

- `%APPDATA%\DisplayHub\credentials.json`
- `%APPDATA%\DeepSeekCost\settings.json`
- 任何 `sk-...` API Key、截图中的 Key、日志中的 Authorization

## 局域网网页

网页默认监听 `0.0.0.0:5090` 且没有登录鉴权。请只在可信局域网使用，或在防火墙中限制来源。

## 报告问题

如果发现凭据泄露、命令注入、路径穿越等问题，请通过仓库的 Security Advisory 私下报告，不要直接公开 Issue。
