using MojiOkoshi.Models;

namespace MojiOkoshi.Services;

public interface IAudioSource : IDisposable
{
    event Action<byte[], int>? OnAudioDataReceived;
    event Action<string>? OnError;

    void StartCapture();
    void StopCapture();
    bool IsCapturing { get; }
    List<AudioDevice> GetAvailableDevices();
}
