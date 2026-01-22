using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using MojiOkoshi.Models;

namespace MojiOkoshi.Services;

public class PythonAsrEngine : IAsrEngine
{
    private Process? _process;
    private bool _isReady;
    private bool _disposed;
    private int _requestCounter;
    private readonly AsrSettings _settings;
    private readonly object _sendLock = new();

    public event Action<TranscriptionResult>? OnTranscriptionReceived;
    public event Action<string>? OnStatus;
    public event Action<string>? OnError;

    public bool IsReady => _isReady;

    public PythonAsrEngine(AsrSettings settings)
    {
        _settings = settings;
    }

    public async Task<bool> InitializeAsync()
    {
        try
        {
            OnStatus?.Invoke("Starting ASR engine...");

            var pythonPath = FindPythonExecutable();
            if (pythonPath == null)
            {
                OnError?.Invoke("Python not found. Please install Python 3.10 or 3.11.");
                return false;
            }

            OnStatus?.Invoke($"Found Python: {pythonPath}");

            var scriptPath = GetAsrEnginePath();
            if (!File.Exists(scriptPath))
            {
                OnError?.Invoke($"ASR engine script not found: {scriptPath}");
                return false;
            }

            OnStatus?.Invoke($"Starting: {scriptPath}");

            var startInfo = new ProcessStartInfo
            {
                FileName = pythonPath,
                Arguments = $"-u \"{scriptPath}\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                WorkingDirectory = Path.GetDirectoryName(scriptPath),
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };

            // Set PYTHONIOENCODING for proper UTF-8 handling
            startInfo.EnvironmentVariables["PYTHONIOENCODING"] = "utf-8";

            _process = new Process { StartInfo = startInfo };
            _process.OutputDataReceived += OnOutputReceived;
            _process.ErrorDataReceived += OnErrorReceived;

            _process.Start();
            _process.BeginOutputReadLine();
            _process.BeginErrorReadLine();

            // Send initialization config
            var initConfig = new
            {
                type = "init",
                config = new
                {
                    whisper_model = _settings.Model,
                    device = _settings.Device,
                    language = _settings.Language,
                    vad_sensitivity = _settings.VadSensitivity,
                    max_segment_length = _settings.MaxSegmentLength
                }
            };

            SendJson(initConfig);

            // Wait for ready signal (with timeout)
            var timeout = TimeSpan.FromMinutes(5); // Model download can take time
            var startTime = DateTime.Now;

            while (!_isReady && DateTime.Now - startTime < timeout)
            {
                if (_process.HasExited)
                {
                    OnError?.Invoke("ASR engine process exited unexpectedly");
                    return false;
                }
                await Task.Delay(100);
            }

            if (!_isReady)
            {
                OnError?.Invoke("ASR engine initialization timeout");
                return false;
            }

            OnStatus?.Invoke("ASR engine ready");
            return true;
        }
        catch (Exception ex)
        {
            OnError?.Invoke($"Failed to initialize ASR engine: {ex.Message}");
            return false;
        }
    }

    public async Task ProcessAudioAsync(byte[] audioData, int length)
    {
        if (!_isReady || _process == null || _process.HasExited)
        {
            return;
        }

        try
        {
            var requestId = $"chunk-{Interlocked.Increment(ref _requestCounter):D6}";
            var base64Audio = Convert.ToBase64String(audioData, 0, length);

            var request = new
            {
                type = "audio",
                id = requestId,
                sample_rate = 16000,
                channels = 1,
                data = base64Audio
            };

            SendJson(request);
            await Task.CompletedTask; // Async for future enhancements
        }
        catch (Exception ex)
        {
            OnError?.Invoke($"Failed to send audio: {ex.Message}");
        }
    }

    private void SendJson(object obj)
    {
        if (_process?.HasExited != false) return;

        lock (_sendLock)
        {
            try
            {
                var json = JsonSerializer.Serialize(obj);
                _process.StandardInput.WriteLine(json);
                _process.StandardInput.Flush();
            }
            catch (Exception ex)
            {
                OnError?.Invoke($"Send error: {ex.Message}");
            }
        }
    }

    private void OnOutputReceived(object sender, DataReceivedEventArgs e)
    {
        if (string.IsNullOrEmpty(e.Data)) return;

        try
        {
            using var doc = JsonDocument.Parse(e.Data);
            var root = doc.RootElement;
            var type = root.GetProperty("type").GetString();

            switch (type)
            {
                case "ready":
                    _isReady = true;
                    OnStatus?.Invoke("ASR engine ready");
                    break;

                case "status":
                    var statusMsg = root.GetProperty("message").GetString();
                    OnStatus?.Invoke(statusMsg ?? "");
                    break;

                case "transcription":
                    var result = new TranscriptionResult
                    {
                        Id = root.TryGetProperty("id", out var idProp) ? idProp.GetString() ?? "" : "",
                        Success = root.TryGetProperty("success", out var successProp) && successProp.GetBoolean(),
                        Text = root.TryGetProperty("text", out var textProp) ? textProp.GetString() ?? "" : "",
                        Language = root.TryGetProperty("language", out var langProp) ? langProp.GetString() ?? "" : "",
                        TranslatedText = root.TryGetProperty("translated_text", out var transProp) ? transProp.GetString() ?? "" : "",
                        ElapsedMs = root.TryGetProperty("elapsed_ms", out var elapsedProp) ? elapsedProp.GetInt32() : 0
                    };

                    if (!string.IsNullOrWhiteSpace(result.Text))
                    {
                        OnTranscriptionReceived?.Invoke(result);
                    }
                    break;

                case "error":
                    var errorCode = root.TryGetProperty("error_code", out var codeProp) ? codeProp.GetString() : "UNKNOWN";
                    var errorMsg = root.TryGetProperty("message", out var msgProp) ? msgProp.GetString() : "Unknown error";
                    OnError?.Invoke($"[{errorCode}] {errorMsg}");
                    break;
            }
        }
        catch (JsonException)
        {
            // Non-JSON output (debug messages, etc.)
            OnStatus?.Invoke($"[Python] {e.Data}");
        }
        catch (Exception ex)
        {
            OnError?.Invoke($"Parse error: {ex.Message}");
        }
    }

    private void OnErrorReceived(object sender, DataReceivedEventArgs e)
    {
        if (!string.IsNullOrEmpty(e.Data))
        {
            OnError?.Invoke($"[Python stderr] {e.Data}");
        }
    }

    public void Shutdown()
    {
        if (_process != null && !_process.HasExited)
        {
            try
            {
                SendJson(new { type = "shutdown" });
                _process.WaitForExit(3000);

                if (!_process.HasExited)
                {
                    _process.Kill();
                }
            }
            catch { }
        }

        _isReady = false;
    }

    private static string? FindPythonExecutable()
    {
        var candidates = new[] { "python", "python3", "py" };

        foreach (var candidate in candidates)
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = candidate,
                    Arguments = "--version",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };

                using var process = Process.Start(psi);
                process?.WaitForExit(5000);

                if (process?.ExitCode == 0)
                {
                    return candidate;
                }
            }
            catch { }
        }

        // Check common installation paths on Windows
        var commonPaths = new[]
        {
            @"C:\Python311\python.exe",
            @"C:\Python310\python.exe",
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\Python\Python311\python.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\Python\Python310\python.exe")
        };

        foreach (var path in commonPaths)
        {
            if (File.Exists(path))
            {
                return path;
            }
        }

        return null;
    }

    private static string GetAsrEnginePath()
    {
        var baseDir = AppDomain.CurrentDomain.BaseDirectory;
        var scriptPath = Path.Combine(baseDir, "AsrEngine", "asr_engine.py");

        if (!File.Exists(scriptPath))
        {
            // Try development path
            var devPath = Path.Combine(baseDir, "..", "..", "..", "AsrEngine", "asr_engine.py");
            if (File.Exists(devPath))
            {
                return Path.GetFullPath(devPath);
            }
        }

        return scriptPath;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        Shutdown();
        _process?.Dispose();
    }
}
