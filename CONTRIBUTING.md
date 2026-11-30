# Contributing

**简体中文** · [English](CONTRIBUTING.en.md)

感谢你愿意改进 DisplayHub。

## 开发环境

- Windows 10/11
- .NET 8 SDK
- 可选：Arduino CLI + ESP32 core 3.3.11（修改固件时）

## 本地构建

```powershell
dotnet build src\DisplayHub\DisplayHub.csproj -c Debug
.\package.ps1
```

## 提交前

- `dotnet build` 无错误
- 涉及界面的改动请附截图或 GIF
- 不要提交任何 API Key、`%APPDATA%` 配置、`bin/`、`obj/`、`dist/`
- 固件协议字段变更请同步更新 README 的协议表

## Pull Request

请描述：

1. 解决什么问题
2. 如何验证
3. 是否有破坏性协议变更
