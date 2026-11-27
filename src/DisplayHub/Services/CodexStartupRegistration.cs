using System.Diagnostics;
using Microsoft.Win32;

namespace CodexBridge.Services;

internal static class CodexStartupRegistration
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValueName = "EchoMelonCod";
    private const string LegacyRunValueName = "CodexBridge";
    private const string FollowCodexArgument = "--follow-codex";
    private const string InstallArgument = "--install-codex-autostart";
    private const string UninstallArgument = "--uninstall-codex-autostart";

    public static bool ShouldFollowCodex(IEnumerable<string> arguments) =>
        arguments.Any(argument =>
            string.Equals(argument, FollowCodexArgument, StringComparison.OrdinalIgnoreCase));

    public static bool TryHandleRegistrationCommand(IEnumerable<string> arguments)
    {
        if (arguments.Any(argument =>
                string.Equals(argument, InstallArgument, StringComparison.OrdinalIgnoreCase)))
        {
            Install();
            return true;
        }

        if (arguments.Any(argument =>
                string.Equals(argument, UninstallArgument, StringComparison.OrdinalIgnoreCase)))
        {
            Uninstall();
            return true;
        }

        return false;
    }

    public static async Task<bool> WaitForCodexAsync(
        CancellationToken cancellationToken,
        TimeSpan timeout)
    {
        if (IsCodexRunning())
        {
            return true;
        }

        var deadline = DateTimeOffset.UtcNow + timeout;
        while (DateTimeOffset.UtcNow < deadline)
        {
            await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken).ConfigureAwait(false);
            if (IsCodexRunning())
            {
                return true;
            }
        }

        return false;
    }

    private static void Install()
    {
        var executablePath = Environment.ProcessPath ??
            throw new InvalidOperationException("无法获取 CodexBridge 程序路径。");
        using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true) ??
            throw new InvalidOperationException("无法写入当前用户的自动启动设置。");
        key.SetValue(
            RunValueName,
            $"\"{executablePath}\" {FollowCodexArgument}",
            RegistryValueKind.String);
        key.DeleteValue(LegacyRunValueName, throwOnMissingValue: false);
    }

    private static void Uninstall()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
        key?.DeleteValue(RunValueName, throwOnMissingValue: false);
        key?.DeleteValue(LegacyRunValueName, throwOnMissingValue: false);
    }

    private static bool IsCodexRunning() =>
        HasMatchingProcess("ChatGPT", @"\OpenAI.Codex_") ||
        HasMatchingProcess("codex", @"\OpenAI\Codex\bin\");

    private static bool HasMatchingProcess(string processName, string pathFragment)
    {
        foreach (var process in Process.GetProcessesByName(processName))
        {
            using (process)
            {
                try
                {
                    var path = process.MainModule?.FileName;
                    if (path?.Contains(pathFragment, StringComparison.OrdinalIgnoreCase) == true)
                    {
                        return true;
                    }
                }
                catch (Exception exception) when (
                    exception is InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                }
            }
        }

        return false;
    }
}
