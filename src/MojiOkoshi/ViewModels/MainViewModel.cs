using System.Collections.ObjectModel;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MojiOkoshi.Models;
using MojiOkoshi.Services;

namespace MojiOkoshi.ViewModels;

public partial class MainViewModel : ObservableObject, IDisposable
{
    private readonly SettingsManager _settingsManager;
    private readonly WasapiAudioCapture _audioCapture;
    private IAsrEngine? _asrEngine;
    private LogService? _logService;
    private bool _disposed;

    [ObservableProperty]
    private string _status = "Stopped";

    [ObservableProperty]
    private bool _isRunning;

    [ObservableProperty]
    private bool _isPaused;

    [ObservableProperty]
    private bool _isInitializing;

    [ObservableProperty]
    private bool _enableLoopback = true;

    [ObservableProperty]
    private bool _enableMicrophone;

    [ObservableProperty]
    private bool _useApi = true;

    [ObservableProperty]
    private string _openAiApiKey = "";

    [ObservableProperty]
    private string _selectedModel = "small";

    [ObservableProperty]
    private string _selectedDevice = "cpu";

    [ObservableProperty]
    private string _selectedLanguage = "ja";

    [ObservableProperty]
    private DisplayMode _displayMode = DisplayMode.Both;

    [ObservableProperty]
    private ObservableCollection<AudioDevice> _audioDevices = new();

    [ObservableProperty]
    private AudioDevice? _selectedAudioDevice;

    [ObservableProperty]
    private ObservableCollection<string> _logMessages = new();

    [ObservableProperty]
    private double _audioLevel; // 0.0 to 1.0 for audio level indicator

    [ObservableProperty]
    private bool _enableTranslation;

    [ObservableProperty]
    private string _deepLApiKey = "";

    [ObservableProperty]
    private string _targetLanguage = "JA";

    private DeepLTranslationService? _translationService;

    public ObservableCollection<CaptionLine> CaptionLines { get; } = new();

    public event Action<TranscriptionResult>? OnTranscriptionReceived;

    public MainViewModel()
    {
        _settingsManager = new SettingsManager();
        _settingsManager.Load();

        _audioCapture = new WasapiAudioCapture();
        _audioCapture.OnError += msg => AddLog($"[Audio] {msg}");

        LoadSettings();
        RefreshAudioDevices();
    }

    private void LoadSettings()
    {
        var settings = _settingsManager.Settings;
        EnableLoopback = settings.Audio.EnableLoopback;
        EnableMicrophone = settings.Audio.EnableMicrophone;
        SelectedModel = settings.Asr.Model;
        SelectedDevice = settings.Asr.Device;
        SelectedLanguage = settings.Asr.Language;
        DisplayMode = settings.Display.Mode;
        UseApi = settings.Api.UseApi;
        OpenAiApiKey = settings.Api.OpenAiApiKey;
        DeepLApiKey = settings.Api.DeepLApiKey;
        EnableTranslation = settings.Api.EnableTranslation;
        TargetLanguage = settings.Api.TargetLanguage;
    }

    private void SaveSettings()
    {
        var settings = _settingsManager.Settings;
        settings.Audio.EnableLoopback = EnableLoopback;
        settings.Audio.EnableMicrophone = EnableMicrophone;
        settings.Asr.Model = SelectedModel;
        settings.Asr.Device = SelectedDevice;
        settings.Asr.Language = SelectedLanguage;
        settings.Display.Mode = DisplayMode;
        settings.Api.UseApi = UseApi;
        settings.Api.OpenAiApiKey = OpenAiApiKey;
        settings.Api.DeepLApiKey = DeepLApiKey;
        settings.Api.EnableTranslation = EnableTranslation;
        settings.Api.TargetLanguage = TargetLanguage;
        _settingsManager.Save();
    }

    [RelayCommand]
    private void RefreshAudioDevices()
    {
        AudioDevices.Clear();
        foreach (var device in _audioCapture.GetAvailableDevices())
        {
            AudioDevices.Add(device);
        }

        if (SelectedAudioDevice == null && AudioDevices.Count > 0)
        {
            SelectedAudioDevice = AudioDevices.FirstOrDefault(d => d.IsDefault && d.DeviceType == AudioDeviceType.Microphone)
                ?? AudioDevices.FirstOrDefault();
        }
    }

    [RelayCommand]
    private async Task StartAsync()
    {
        if (IsRunning || IsInitializing) return;

        try
        {
            IsInitializing = true;
            Status = "Initializing...";
            AddLog("Starting ASR engine...");

            // Initialize ASR engine (API or local)
            if (UseApi)
            {
                if (string.IsNullOrWhiteSpace(OpenAiApiKey))
                {
                    Status = "API Key required";
                    AddLog("Error: OpenAI API Key is required");
                    IsInitializing = false;
                    return;
                }

                AddLog("Using OpenAI Whisper API");
                _asrEngine = new OpenAiWhisperService(OpenAiApiKey, SelectedLanguage);
            }
            else
            {
                AddLog("Using local Whisper model");
                var asrSettings = new AsrSettings
                {
                    Model = SelectedModel,
                    Device = SelectedDevice,
                    Language = SelectedLanguage,
                    VadSensitivity = _settingsManager.Settings.Asr.VadSensitivity,
                    MaxSegmentLength = _settingsManager.Settings.Asr.MaxSegmentLength
                };
                _asrEngine = new PythonAsrEngine(asrSettings);
            }

            _asrEngine.OnStatus += msg => Application.Current?.Dispatcher.Invoke(() => AddLog($"[ASR] {msg}"));
            _asrEngine.OnError += msg => Application.Current?.Dispatcher.Invoke(() => AddLog($"[ASR Error] {msg}"));
            _asrEngine.OnTranscriptionReceived += OnTranscription;

            bool initialized = await _asrEngine.InitializeAsync();
            if (!initialized)
            {
                Status = "Failed to initialize";
                AddLog("Failed to initialize ASR engine");
                IsInitializing = false;
                return;
            }

            // Initialize translation service if enabled
            if (EnableTranslation && !string.IsNullOrWhiteSpace(DeepLApiKey))
            {
                AddLog("Initializing DeepL translation...");
                _translationService = new DeepLTranslationService(DeepLApiKey);
                _translationService.OnError += msg => Application.Current?.Dispatcher.Invoke(() => AddLog($"[Translation] {msg}"));
                AddLog($"DeepL translation enabled (Target: {TargetLanguage})");
            }
            else
            {
                _translationService = null;
            }

            // Initialize log service
            _logService = new LogService(_settingsManager.Settings.Log.Directory);
            _logService.StartSession();

            // Start audio capture
            _audioCapture.EnableLoopback = EnableLoopback;
            _audioCapture.EnableMicrophone = EnableMicrophone;
            _audioCapture.MicrophoneDeviceId = SelectedAudioDevice?.Id;
            _audioCapture.OnAudioDataReceived += OnAudioDataReceived;
            _audioCapture.OnAudioLevelChanged += HandleAudioLevelChanged;
            _audioCapture.StartCapture();

            IsRunning = true;
            IsPaused = false;
            Status = "Running";
            AddLog("Started successfully");

            SaveSettings();
        }
        catch (Exception ex)
        {
            Status = "Error";
            AddLog($"Start error: {ex.Message}");
        }
        finally
        {
            IsInitializing = false;
        }
    }

    [RelayCommand]
    private void Stop()
    {
        if (!IsRunning) return;

        _audioCapture.OnAudioDataReceived -= OnAudioDataReceived;
        _audioCapture.OnAudioLevelChanged -= HandleAudioLevelChanged;
        _audioCapture.StopCapture();

        _asrEngine?.Shutdown();
        _asrEngine?.Dispose();
        _asrEngine = null;

        _translationService?.Dispose();
        _translationService = null;

        // Auto-save log if enabled
        if (_settingsManager.Settings.Log.AutoSave && _logService != null)
        {
            _logService.SaveLog(_settingsManager.Settings.Log.Formats);
            AddLog($"Log saved ({_logService.EntryCount} entries)");
        }

        IsRunning = false;
        IsPaused = false;
        Status = "Stopped";
        AddLog("Stopped");
    }

    [RelayCommand]
    private void TogglePause()
    {
        if (!IsRunning) return;

        IsPaused = !IsPaused;
        Status = IsPaused ? "Paused" : "Running";
        AddLog(IsPaused ? "Paused" : "Resumed");
    }

    [RelayCommand]
    private void Clear()
    {
        CaptionLines.Clear();
        AddLog("Display cleared");
    }

    [RelayCommand]
    private void ToggleDisplayMode()
    {
        DisplayMode = DisplayMode switch
        {
            DisplayMode.Both => DisplayMode.TranslationOnly,
            DisplayMode.TranslationOnly => DisplayMode.OriginalOnly,
            DisplayMode.OriginalOnly => DisplayMode.Both,
            _ => DisplayMode.Both
        };

        foreach (var line in CaptionLines)
        {
            line.ShowOriginal = DisplayMode == DisplayMode.Both || DisplayMode == DisplayMode.OriginalOnly;
        }

        SaveSettings();
        AddLog($"Display mode: {DisplayMode}");
    }

    [RelayCommand]
    private void SaveLog()
    {
        if (_logService == null || _logService.EntryCount == 0)
        {
            AddLog("No entries to save");
            return;
        }

        var path = _logService.SaveLogNow(_settingsManager.Settings.Log.Formats);
        AddLog($"Log saved to: {path}");
    }

    private int _audioChunkCount;
    private int _audioLevelLogCount;

    private void HandleAudioLevelChanged(double rmsLevel)
    {
        // Update audio level indicator (scale RMS to 0-1 range, RMS typically 0-0.5)
        Application.Current?.Dispatcher.Invoke(() =>
        {
            AudioLevel = Math.Min(1.0, rmsLevel * 5); // Scale up for visibility
        });

        _audioLevelLogCount++;
        // Log audio level every 10 checks
        if (_audioLevelLogCount % 10 == 0)
        {
            Application.Current?.Dispatcher.Invoke(() =>
                AddLog($"[Debug] Audio RMS: {rmsLevel:F4}, Level: {AudioLevel:F2}"));
        }
    }

    private void OnAudioDataReceived(byte[] data, int length)
    {
        if (IsPaused || _asrEngine == null || !_asrEngine.IsReady) return;

        _audioChunkCount++;

        // Log every 20 chunks (about every 10 seconds with 500ms interval)
        if (_audioChunkCount % 20 == 0)
        {
            AddLog($"[Debug] Audio chunks sent: {_audioChunkCount}, last size: {length} bytes");
        }

        // Fire-and-forget for parallel API calls (don't block on await)
        _ = ProcessAudioChunkAsync(data, length);
    }

    private async Task ProcessAudioChunkAsync(byte[] data, int length)
    {
        try
        {
            await _asrEngine!.ProcessAudioAsync(data, length);
        }
        catch (Exception ex)
        {
            Application.Current?.Dispatcher.Invoke(() => AddLog($"Audio process error: {ex.Message}"));
        }
    }

    private async void OnTranscription(TranscriptionResult result)
    {
        // Translate if enabled and source language differs from target
        if (_translationService != null && EnableTranslation && !string.IsNullOrWhiteSpace(result.Text))
        {
            // Determine source language for translation
            var sourceLang = result.Language?.ToUpper() switch
            {
                "JA" => "JA",
                "ZH" => "ZH",
                "EN" => "EN",
                _ => "" // Auto-detect
            };

            // Only translate if source and target are different
            if (sourceLang != TargetLanguage)
            {
                var translated = await _translationService.TranslateAsync(result.Text, sourceLang, TargetLanguage);
                if (!string.IsNullOrEmpty(translated))
                {
                    result.TranslatedText = translated;
                }
            }
        }

        Application.Current?.Dispatcher.Invoke(() =>
        {
            AddLog($"[Transcription] lang={result.Language}, text='{result.Text}', trans='{result.TranslatedText}'");

            var caption = new CaptionLine
            {
                OriginalText = result.Text,
                TranslatedText = result.TranslatedText,
                Language = result.Language,
                Timestamp = result.Timestamp,
                ShowOriginal = DisplayMode == DisplayMode.Both || DisplayMode == DisplayMode.OriginalOnly
            };

            CaptionLines.Add(caption);

            // Limit lines
            while (CaptionLines.Count > _settingsManager.Settings.Display.MaxLines)
            {
                CaptionLines.RemoveAt(0);
            }

            // Add to log
            _logService?.AddEntry(result);

            // Notify overlay
            OnTranscriptionReceived?.Invoke(result);
        });
    }

    private void AddLog(string message)
    {
        var logLine = $"[{DateTime.Now:HH:mm:ss}] {message}";

        if (Application.Current?.Dispatcher.CheckAccess() == true)
        {
            LogMessages.Add(logLine);
            while (LogMessages.Count > 100)
            {
                LogMessages.RemoveAt(0);
            }
        }
        else
        {
            Application.Current?.Dispatcher.Invoke(() =>
            {
                LogMessages.Add(logLine);
                while (LogMessages.Count > 100)
                {
                    LogMessages.RemoveAt(0);
                }
            });
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        Stop();
        _audioCapture.Dispose();
    }
}
