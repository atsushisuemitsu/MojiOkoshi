namespace MojiOkoshi.Models;

public class AudioDevice
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public AudioDeviceType DeviceType { get; set; }
    public bool IsDefault { get; set; }

    public override string ToString() => Name;
}

public enum AudioDeviceType
{
    Loopback,
    Microphone
}
