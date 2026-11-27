using System.Diagnostics;
using System.IO;
using System.Reflection;

namespace CodexBridge.Services;

public sealed class FirmwareFlasher
{
    private readonly string _workingDirectory;

    public FirmwareFlasher()
    {
        _workingDirectory = Path.Combine(Path.GetTempPath(), "DisplayHub", "flash");
        Directory.CreateDirectory(_workingDirectory);
    }

    public async Task<int> FlashAsync(
        string portName,
        Action<string> progress,
        CancellationToken cancellationToken)
    {
        var esptool = Extract("esptool.exe");
        var firmware = Extract("DisplayHubFirmware.bin");

        var startInfo = new ProcessStartInfo
        {
            FileName = esptool,
            Arguments =
                $"--chip esp32c3 --port {portName} --baud 460800 " +
                $"--before default_reset --after hard_reset write_flash -z 0x0 \"{firmware}\"",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        using var process = new Process { StartInfo = startInfo };
        process.OutputDataReceived += (_, args) =>
        {
            if (!string.IsNullOrWhiteSpace(args.Data))
            {
                progress(args.Data);
            }
        };
        process.ErrorDataReceived += (_, args) =>
        {
            if (!string.IsNullOrWhiteSpace(args.Data))
            {
                progress(args.Data);
            }
        };

        if (!process.Start())
        {
            throw new InvalidOperationException("无法启动 esptool。");
        }

        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        return process.ExitCode;
    }

    private string Extract(string resourceSuffix)
    {
        var assembly = Assembly.GetExecutingAssembly();
        var name = assembly.GetManifestResourceNames()
            .FirstOrDefault(candidate => candidate.EndsWith(
                resourceSuffix,
                StringComparison.OrdinalIgnoreCase)) ??
            throw new InvalidOperationException($"缺少内置资源：{resourceSuffix}");

        var path = Path.Combine(_workingDirectory, resourceSuffix);
        using var input = assembly.GetManifestResourceStream(name) ??
            throw new InvalidOperationException($"无法读取内置资源：{resourceSuffix}");
        using var output = File.Create(path);
        input.CopyTo(output);
        return path;
    }
}
