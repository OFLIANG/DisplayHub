using System.Diagnostics;
using Microsoft.Win32;

namespace CodexBridge.Services;

/// <summary>
/// HKCU Run-key startup for DisplayHub itself (not the Codex-follow mode).
/// </summary>
public static class StartupRegistration
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValueName = "DisplayHub";
    private const string AutostartArgument = "--autostart";

    public static bool IsEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
        return key?.GetValue(RunValueName) is string value &&
            !string.IsNullOrWhiteSpace(value);
    }

    public static bool TryHandleCommand(string[] args)
    {
        if (args.Any(arg => string.Equals(arg, "--enable-autostart", StringComparison.OrdinalIgnoreCase)))
        {
            SetEnabled(true);
            return true;
        }

        if (args.Any(arg => string.Equals(arg, "--disable-autostart", StringComparison.OrdinalIgnoreCase)))
        {
            SetEnabled(false);
            return true;
        }

        return false;
    }

    public static void SetEnabled(bool enabled)
    {
        if (enabled)
        {
            var executable = Environment.ProcessPath ??
                Process.GetCurrentProcess().MainModule?.FileName ??
                throw new InvalidOperationException("无法获取 DisplayHub 的程序路径。");
            using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true) ??
                throw new InvalidOperationException("无法写入当前用户的启动项。");
            key.SetValue(
                RunValueName,
                $"\"{executable}\" {AutostartArgument}",
                RegistryValueKind.String);
            return;
        }

        using var runKey = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
        runKey?.DeleteValue(RunValueName, throwOnMissingValue: false);
    }
}
