using System.IO;
using MojiOkoshi.Models;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace MojiOkoshi.Services;

public class WasapiAudioCapture : IAudioSource
{
    private WasapiLoopbackCapture? _loopbackCapture;
    private WasapiCapture? _micCapture;
    private BufferedWaveProvider? _buffer;
    private Timer? _sendTimer;
    private bool _isCapturing;
    private bool _disposed;

    private const int TARGET_SAMPLE_RATE = 16000;
    private const int TARGET_BITS = 16;
    private const int TARGET_CHANNELS = 1;
    private const int SEND_INTERVAL_MS = 6000; // 6 second chunks for better accuracy
    private const double SILENCE_THRESHOLD = 0.003; // Lower threshold to capture more audio

    public event Action<byte[], int>? OnAudioDataReceived;
    public event Action<double>? OnAudioLevelChanged;
    public event Action<string>? OnError;

    public bool IsCapturing => _isCapturing;

    public bool EnableLoopback { get; set; } = true;
    public bool EnableMicrophone { get; set; } = false;
    public string? MicrophoneDeviceId { get; set; }

    public void StartCapture()
    {
        if (_isCapturing) return;

        OnError?.Invoke($"[Debug] StartCapture called - Loopback: {EnableLoopback}, Mic: {EnableMicrophone}");

        try
        {
            // Initialize buffer for 16kHz, 16-bit, mono
            var targetFormat = new WaveFormat(TARGET_SAMPLE_RATE, TARGET_BITS, TARGET_CHANNELS);
            _buffer = new BufferedWaveProvider(targetFormat)
            {
                BufferDuration = TimeSpan.FromSeconds(10),
                DiscardOnBufferOverflow = true
            };

            if (EnableLoopback)
            {
                OnError?.Invoke("[Debug] Starting loopback capture...");
                StartLoopbackCapture();
            }

            if (EnableMicrophone)
            {
                OnError?.Invoke("[Debug] Starting microphone capture...");
                StartMicrophoneCapture();
            }

            // Start timer to send audio chunks
            _sendTimer = new Timer(SendAudioBuffer, null, SEND_INTERVAL_MS, SEND_INTERVAL_MS);
            _isCapturing = true;
        }
        catch (Exception ex)
        {
            OnError?.Invoke($"Failed to start capture: {ex.Message}");
            StopCapture();
        }
    }

    private void StartLoopbackCapture()
    {
        _loopbackCapture = new WasapiLoopbackCapture();
        _loopbackCapture.DataAvailable += OnLoopbackDataAvailable;
        _loopbackCapture.RecordingStopped += (s, e) =>
        {
            if (e.Exception != null)
            {
                OnError?.Invoke($"Loopback recording error: {e.Exception.Message}");
            }
        };
        _loopbackCapture.StartRecording();
    }

    private void StartMicrophoneCapture()
    {
        try
        {
            var enumerator = new MMDeviceEnumerator();
            MMDevice device;

            if (!string.IsNullOrEmpty(MicrophoneDeviceId) && MicrophoneDeviceId != "default")
            {
                OnError?.Invoke($"[Debug] Using specified mic: {MicrophoneDeviceId}");
                device = enumerator.GetDevice(MicrophoneDeviceId);
            }
            else
            {
                OnError?.Invoke("[Debug] Using default microphone");
                device = enumerator.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Multimedia);
            }

            OnError?.Invoke($"[Debug] Mic device: {device.FriendlyName}, Format: {device.AudioClient.MixFormat}");

            _micCapture = new WasapiCapture(device);
            _micCapture.DataAvailable += OnMicDataAvailable;
            _micCapture.RecordingStopped += (s, e) =>
            {
                if (e.Exception != null)
                {
                    OnError?.Invoke($"Microphone recording error: {e.Exception.Message}");
                }
            };
            _micCapture.StartRecording();
            OnError?.Invoke("[Debug] Microphone capture started successfully");
        }
        catch (Exception ex)
        {
            OnError?.Invoke($"Failed to start microphone: {ex.Message}");
        }
    }

    private void OnLoopbackDataAvailable(object? sender, WaveInEventArgs e)
    {
        if (_buffer == null || _loopbackCapture == null || e.BytesRecorded == 0) return;

        try
        {
            var resampled = ResampleTo16kHzMono(e.Buffer, e.BytesRecorded, _loopbackCapture.WaveFormat);
            if (resampled.Length > 0)
            {
                _buffer.AddSamples(resampled, 0, resampled.Length);
            }
        }
        catch (Exception ex)
        {
            OnError?.Invoke($"Resample error: {ex.Message}");
        }
    }

    private int _micDataCount;
    private void OnMicDataAvailable(object? sender, WaveInEventArgs e)
    {
        if (_buffer == null || _micCapture == null || e.BytesRecorded == 0) return;

        _micDataCount++;
        // Log every 20 callbacks (about every 2 seconds)
        if (_micDataCount % 20 == 1)
        {
            OnError?.Invoke($"[Debug] Mic data received: {e.BytesRecorded} bytes (count: {_micDataCount})");
        }

        try
        {
            var resampled = ResampleTo16kHzMono(e.Buffer, e.BytesRecorded, _micCapture.WaveFormat);
            if (resampled.Length > 0)
            {
                _buffer.AddSamples(resampled, 0, resampled.Length);
            }
        }
        catch (Exception ex)
        {
            OnError?.Invoke($"Mic resample error: {ex.Message}");
        }
    }

    private byte[] ResampleTo16kHzMono(byte[] data, int count, WaveFormat sourceFormat)
    {
        // If already in target format, return as-is
        if (sourceFormat.SampleRate == TARGET_SAMPLE_RATE &&
            sourceFormat.BitsPerSample == TARGET_BITS &&
            sourceFormat.Channels == TARGET_CHANNELS)
        {
            var result = new byte[count];
            Array.Copy(data, result, count);
            return result;
        }

        using var inputStream = new RawSourceWaveStream(new MemoryStream(data, 0, count), sourceFormat);

        // Convert to target format using MediaFoundationResampler
        var targetFormat = new WaveFormat(TARGET_SAMPLE_RATE, TARGET_BITS, TARGET_CHANNELS);

        using var resampler = new MediaFoundationResampler(inputStream, targetFormat);
        resampler.ResamplerQuality = 60;

        // Read resampled data
        var outputBuffer = new byte[count * 4]; // Generous buffer
        int bytesRead = resampler.Read(outputBuffer, 0, outputBuffer.Length);

        var output = new byte[bytesRead];
        Array.Copy(outputBuffer, output, bytesRead);
        return output;
    }

    private void SendAudioBuffer(object? state)
    {
        if (_buffer == null || _buffer.BufferedBytes == 0) return;

        try
        {
            var data = new byte[_buffer.BufferedBytes];
            int read = _buffer.Read(data, 0, data.Length);

            if (read > 0)
            {
                // Calculate RMS audio level
                double rms = CalculateRmsLevel(data, read);
                OnAudioLevelChanged?.Invoke(rms);

                // Only send if above silence threshold (VAD)
                if (rms >= SILENCE_THRESHOLD)
                {
                    OnAudioDataReceived?.Invoke(data, read);
                }
            }
        }
        catch (Exception ex)
        {
            OnError?.Invoke($"Send buffer error: {ex.Message}");
        }
    }

    /// <summary>
    /// Calculate RMS (Root Mean Square) audio level for 16-bit PCM data
    /// </summary>
    private static double CalculateRmsLevel(byte[] data, int length)
    {
        if (length < 2) return 0;

        double sumSquares = 0;
        int sampleCount = length / 2; // 16-bit = 2 bytes per sample

        for (int i = 0; i < length - 1; i += 2)
        {
            short sample = (short)(data[i] | (data[i + 1] << 8));
            double normalized = sample / 32768.0; // Normalize to -1.0 to 1.0
            sumSquares += normalized * normalized;
        }

        return Math.Sqrt(sumSquares / sampleCount);
    }

    public void StopCapture()
    {
        _isCapturing = false;

        _sendTimer?.Dispose();
        _sendTimer = null;

        if (_loopbackCapture != null)
        {
            _loopbackCapture.StopRecording();
            _loopbackCapture.Dispose();
            _loopbackCapture = null;
        }

        if (_micCapture != null)
        {
            _micCapture.StopRecording();
            _micCapture.Dispose();
            _micCapture = null;
        }

        _buffer = null;
    }

    public List<AudioDevice> GetAvailableDevices()
    {
        var devices = new List<AudioDevice>();
        var enumerator = new MMDeviceEnumerator();

        try
        {
            // Get default devices for comparison
            MMDevice? defaultRender = null;
            MMDevice? defaultCapture = null;

            try
            {
                defaultRender = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            }
            catch { }

            try
            {
                defaultCapture = enumerator.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Multimedia);
            }
            catch { }

            // Loopback devices (output devices that can be captured)
            foreach (var device in enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
            {
                devices.Add(new AudioDevice
                {
                    Id = device.ID,
                    Name = $"[Loopback] {device.FriendlyName}",
                    DeviceType = AudioDeviceType.Loopback,
                    IsDefault = defaultRender != null && device.ID == defaultRender.ID
                });
            }

            // Microphone devices
            foreach (var device in enumerator.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active))
            {
                devices.Add(new AudioDevice
                {
                    Id = device.ID,
                    Name = device.FriendlyName,
                    DeviceType = AudioDeviceType.Microphone,
                    IsDefault = defaultCapture != null && device.ID == defaultCapture.ID
                });
            }
        }
        catch (Exception ex)
        {
            OnError?.Invoke($"Failed to enumerate devices: {ex.Message}");
        }

        return devices;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        StopCapture();
    }
}
