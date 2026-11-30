# Security

[简体中文](SECURITY.md) · **English**

## No data collection

DisplayHub has no backend server. API keys, balances and local usage stay on your PC.

- DeepSeek key is encrypted with Windows DPAPI and can only be decrypted by the current Windows user
- Balance requests are sent directly from your PC to `https://api.deepseek.com`
- Local DSH sessions are read locally and never uploaded

## Do not commit

- `%APPDATA%\DisplayHub\credentials.json`
- `%APPDATA%\DeepSeekCost\settings.json`
- Any `sk-...` API key, key visible in a screenshot, or Authorization header in a log

## Local network page

The web page listens on `0.0.0.0:5090` without login by default. Use it only on a trusted LAN, or restrict the source in Windows Firewall.

## Reporting

If you find a credential leak, command injection, path traversal or similar issue, report it privately through the repository's Security Advisory instead of opening a public issue.
