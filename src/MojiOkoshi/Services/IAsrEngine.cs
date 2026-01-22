using MojiOkoshi.Models;

namespace MojiOkoshi.Services;

public interface IAsrEngine : IDisposable
{
    event Action<TranscriptionResult>? OnTranscriptionReceived;
    event Action<string>? OnStatus;
    event Action<string>? OnError;

    Task<bool> InitializeAsync();
    Task ProcessAudioAsync(byte[] audioData, int length);
    void Shutdown();
    bool IsReady { get; }
}
