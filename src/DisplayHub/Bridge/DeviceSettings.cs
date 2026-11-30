namespace CodexBridge.Bridge;

public enum TransportMode
{
    HttpOnly,
    BleOnly,
    HttpAndBle,
    SerialOnly
}

public sealed record DeviceSettings(
    string IpAddress,
    bool AutoPush,
    TransportMode Transport,
    int Rotation = 3,
    bool MirrorX = false,
    bool MirrorY = false,
    string Theme = "light",
    string ClockMode = "tech",
    bool MaimemoMuted = true)
{
    public static DeviceSettings Default { get; } =
        new(
            string.Empty,
            AutoPush: true,
            Transport: TransportMode.HttpAndBle,
            Rotation: 3);
}