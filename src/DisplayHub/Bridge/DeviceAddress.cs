using System.Net;
using System.Net.Sockets;

namespace CodexBridge.Bridge;

/// <summary>
/// Validates and normalizes the ESP32 address entered in settings.
/// Keeps invalid input away from <see cref="HttpClient"/>, which throws
/// <see cref="UriFormatException"/> for malformed URIs.
/// </summary>
public static class DeviceAddress
{
    public static bool TryNormalize(string? input, out string address, out string error)
    {
        address = string.Empty;
        error = string.Empty;

        var text = input?.Trim() ?? string.Empty;
        if (text.Length == 0)
        {
            error = "请先输入 ESP32 的 IP 地址";
            return false;
        }

        if (!IPAddress.TryParse(text, out var parsed))
        {
            error = "IP 地址格式无效，例如 192.168.1.23";
            return false;
        }

        if (parsed.AddressFamily == AddressFamily.InterNetwork &&
            text.Count(character => character == '.') != 3)
        {
            error = "IP 地址格式无效，需要完整的四段，例如 192.168.1.23";
            return false;
        }

        address = parsed.AddressFamily == AddressFamily.InterNetworkV6
            ? $"[{parsed}]"
            : parsed.ToString();
        return true;
    }
}
