using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace CodexBridge.Services;

public static class NetworkAddressHelper
{
    public static string GetLanUrl(int port)
    {
        var address = GetLanAddress();
        return address is null
            ? $"http://127.0.0.1:{port}"
            : $"http://{address}:{port}";
    }

    public static string? GetLanAddress()
    {
        try
        {
            var candidates = new List<(int Score, string Address)>();
            foreach (var network in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (network.OperationalStatus != OperationalStatus.Up ||
                    network.NetworkInterfaceType == NetworkInterfaceType.Loopback ||
                    network.NetworkInterfaceType == NetworkInterfaceType.Tunnel)
                {
                    continue;
                }

                foreach (var unicast in network.GetIPProperties().UnicastAddresses)
                {
                    if (unicast.Address.AddressFamily != AddressFamily.InterNetwork)
                    {
                        continue;
                    }

                    var value = unicast.Address.ToString();
                    if (IPAddress.IsLoopback(unicast.Address) ||
                        value.StartsWith("169.254.", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    var score = value.StartsWith("192.168.", StringComparison.Ordinal) ? 0
                        : value.StartsWith("10.", StringComparison.Ordinal) ? 1
                        : value.StartsWith("172.", StringComparison.Ordinal) ? 2
                        : 3;
                    candidates.Add((score, value));
                }
            }

            return candidates
                .OrderBy(candidate => candidate.Score)
                .Select(candidate => candidate.Address)
                .FirstOrDefault();
        }
        catch
        {
            return null;
        }
    }
}
