# Contributing

[简体中文](CONTRIBUTING.md) · **English**

Thanks for improving DisplayHub.

## Development environment

- Windows 10 / 11
- .NET 8 SDK
- Optional: Arduino CLI + ESP32 core 3.3.11 (for firmware changes)

## Local build

```powershell
dotnet build src\DisplayHub\DisplayHub.csproj -c Debug
.\package.ps1
```

## Before submitting

- `dotnet build` completes without errors
- UI changes include a screenshot or GIF
- Do not commit API keys, `%APPDATA%` config, `bin/`, `obj/` or `dist/`
- If firmware protocol fields change, update the protocol table in README

## Pull request

Please describe:

1. What problem is solved
2. How it was verified
3. Whether there is a breaking protocol change
