# MojiOkoshi 設計書 (B案: 完全自前実装)

## 1. システムアーキテクチャ

### 1.1 全体構成

```
┌─────────────────────────────────────────────────────────────────────┐
│                         MojiOkoshi Application                       │
├─────────────────────────────────────────────────────────────────────┤
│  ┌─────────────────────────────────────────────────────────────┐   │
│  │                    Presentation Layer (WPF)                  │   │
│  │  ┌──────────────┐  ┌──────────────┐  ┌──────────────┐       │   │
│  │  │ MainWindow   │  │OverlayWindow │  │SettingsDialog│       │   │
│  │  └──────────────┘  └──────────────┘  └──────────────┘       │   │
│  └─────────────────────────────────────────────────────────────┘   │
│                                │                                    │
│  ┌─────────────────────────────────────────────────────────────┐   │
│  │                    Application Layer (C#)                    │   │
│  │  ┌──────────────┐  ┌──────────────┐  ┌──────────────┐       │   │
│  │  │ AudioCapture │  │TranslateService│ │ LogService   │       │   │
│  │  └──────────────┘  └──────────────┘  └──────────────┘       │   │
│  │  ┌──────────────┐  ┌──────────────┐  ┌──────────────┐       │   │
│  │  │HotkeyManager │  │SettingsManager│ │DeviceManager │       │   │
│  │  └──────────────┘  └──────────────┘  └──────────────┘       │   │
│  └─────────────────────────────────────────────────────────────┘   │
│                                │                                    │
│  ┌─────────────────────────────────────────────────────────────┐   │
│  │                  Infrastructure Layer                        │   │
│  │  ┌──────────────────────┐  ┌────────────────────────────┐   │   │
│  │  │   WASAPI Loopback    │  │   Python ASR/Translation   │   │   │
│  │  │   (NAudio)           │  │   (Whisper + OPUS-MT)      │   │   │
│  │  └──────────────────────┘  └────────────────────────────┘   │   │
│  └─────────────────────────────────────────────────────────────┘   │
└─────────────────────────────────────────────────────────────────────┘
                    │                              │
                    ▼                              ▼
         ┌──────────────────┐          ┌──────────────────┐
         │ Windows Audio    │          │ Local Models     │
         │ (WASAPI)         │          │ Whisper + OPUS-MT│
         └──────────────────┘          └──────────────────┘
```

### 1.2 技術スタック

| レイヤー | 技術 | 理由 |
|----------|------|------|
| UI | C# / .NET 8 / WPF | オーバーレイ・ホットキー・配布が容易 |
| 音声キャプチャ | NAudio (WASAPI) | Windows音声APIの高機能ラッパー |
| ASR | Whisper / faster-whisper | 高精度な多言語音声認識 |
| VAD | Silero VAD | 軽量で高速な音声区間検出 |
| 翻訳 | OPUS-MT (Transformers) | 商用利用可能な翻訳モデル |
| プロセス間通信 | stdin/stdout (JSON) | シンプルで信頼性が高い |
| 設定保存 | JSON ファイル | 人間が読める、編集可能 |

### 1.3 プロセス構成

```
┌─────────────────────────────────────────┐
│           MojiOkoshi.exe (C#)           │
│  - UI 管理                               │
│  - 音声キャプチャ（WASAPI）              │
│  - ホットキー処理                        │
│  - ログ管理                              │
└────────────────┬────────────────────────┘
                 │ stdin/stdout (JSON)
                 │ + 音声データ (WAV chunks)
                 ▼
┌─────────────────────────────────────────┐
│      asr_engine.py (Python)             │
│  - Silero VAD（音声区間検出）            │
│  - Whisper ASR（音声認識）               │
│  - OPUS-MT 翻訳                          │
│  - 結果キャッシュ                        │
└─────────────────────────────────────────┘
```

---

## 2. コンポーネント設計

### 2.1 コンポーネント一覧

| コンポーネント | 責務 | 依存先 |
|----------------|------|--------|
| MainWindow | メイン画面UI、アプリ制御 | Services |
| OverlayWindow | 字幕表示、ドラッグ/リサイズ | DisplayService |
| SettingsDialog | 設定UI | SettingsManager |
| AudioCaptureService | WASAPI経由で音声キャプチャ | NAudio |
| AsrService | Python ASRエンジンとの通信 | Python Process |
| TranslationService | 翻訳処理（ASR結果を翻訳） | Python Process |
| LogService | ログ記録・保存 | FileSystem |
| HotkeyManager | グローバルホットキー管理 | Win32 API |
| SettingsManager | 設定の読み書き | FileSystem |
| DeviceManager | オーディオデバイス列挙 | NAudio |

### 2.2 クラス図

```
┌─────────────────────────────────────────────────────────────────┐
│                           <<interface>>                         │
│                         IAudioSource                            │
├─────────────────────────────────────────────────────────────────┤
│ + StartCapture(): void                                          │
│ + StopCapture(): void                                           │
│ + OnAudioDataReceived: event Action<byte[], int>                │
│ + GetAvailableDevices(): List<AudioDevice>                      │
└─────────────────────────────────────────────────────────────────┘
                                △
                                │
┌─────────────────────────────────────────────────────────────────┐
│                      WasapiLoopbackCapture                      │
├─────────────────────────────────────────────────────────────────┤
│ - _capture: WasapiLoopbackCapture                               │
│ - _waveProvider: BufferedWaveProvider                           │
│ - _resampler: MediaFoundationResampler                          │
├─────────────────────────────────────────────────────────────────┤
│ + StartCapture(): void                                          │
│ + StopCapture(): void                                           │
│ - OnDataAvailable(sender, e): void                              │
│ - ConvertToMono16kHz(data): byte[]                              │
└─────────────────────────────────────────────────────────────────┘

┌─────────────────────────────────────────────────────────────────┐
│                           <<interface>>                         │
│                           IAsrEngine                            │
├─────────────────────────────────────────────────────────────────┤
│ + Initialize(): Task<bool>                                      │
│ + ProcessAudioAsync(audioData: byte[]): Task<AsrResult>         │
│ + Shutdown(): void                                              │
│ + IsReady: bool                                                 │
│ + OnTranscriptionReceived: event Action<TranscriptionResult>    │
└─────────────────────────────────────────────────────────────────┘
                                △
                                │
┌─────────────────────────────────────────────────────────────────┐
│                       PythonAsrEngine                           │
├─────────────────────────────────────────────────────────────────┤
│ - _process: Process                                             │
│ - _audioBuffer: MemoryStream                                    │
│ - _segmentLength: TimeSpan                                      │
├─────────────────────────────────────────────────────────────────┤
│ + Initialize(): Task<bool>                                      │
│ + ProcessAudioAsync(audioData: byte[]): Task<AsrResult>         │
│ + Shutdown(): void                                              │
│ - SendAudioChunk(chunk): void                                   │
│ - ProcessOutputAsync(): Task                                    │
└─────────────────────────────────────────────────────────────────┘

┌─────────────────────────────────────────────────────────────────┐
│                      TranscriptionResult                        │
├─────────────────────────────────────────────────────────────────┤
│ + Text: string                                                  │
│ + Language: DetectedLanguage                                    │
│ + TranslatedText: string                                        │
│ + Timestamp: DateTime                                           │
│ + Confidence: float                                             │
│ + SegmentStart: TimeSpan                                        │
│ + SegmentEnd: TimeSpan                                          │
└─────────────────────────────────────────────────────────────────┘

┌─────────────────────────────────────────────────────────────────┐
│                         AudioDevice                             │
├─────────────────────────────────────────────────────────────────┤
│ + Id: string                                                    │
│ + Name: string                                                  │
│ + DeviceType: AudioDeviceType                                   │
│ + IsDefault: bool                                               │
└─────────────────────────────────────────────────────────────────┘

┌─────────────────────────────────────────────────────────────────┐
│                       <<enumeration>>                           │
│                       AudioDeviceType                           │
├─────────────────────────────────────────────────────────────────┤
│ Loopback                                                        │
│ Microphone                                                      │
└─────────────────────────────────────────────────────────────────┘
```

### 2.3 設定管理

```csharp
public class AppSettings
{
    public string Version { get; set; } = "2.0";
    public AudioSettings Audio { get; set; } = new();
    public AsrSettings Asr { get; set; } = new();
    public DisplaySettings Display { get; set; } = new();
    public HotkeySettings Hotkeys { get; set; } = new();
    public LogSettings Log { get; set; } = new();
}

public class AudioSettings
{
    public bool EnableLoopback { get; set; } = true;
    public bool EnableMicrophone { get; set; } = false;
    public string InputDevice { get; set; } = "default";
    public int SampleRate { get; set; } = 16000;
}

public class AsrSettings
{
    public string Model { get; set; } = "small";        // tiny, base, small, medium, large
    public string Device { get; set; } = "cpu";         // cpu, cuda
    public string Language { get; set; } = "auto";      // auto, ja, zh
    public string VadSensitivity { get; set; } = "normal"; // low, normal, high
    public double MaxSegmentLength { get; set; } = 4.0;  // 秒
}

public class DisplaySettings
{
    public DisplayMode Mode { get; set; } = DisplayMode.Both;
    public string FontFamily { get; set; } = "Yu Gothic UI";
    public int FontSize { get; set; } = 24;
    public double BackgroundOpacity { get; set; } = 0.7;
    public string BackgroundColor { get; set; } = "#000000";
    public string ForegroundColor { get; set; } = "#FFFFFF";
    public int MaxLines { get; set; } = 6;
    public string Position { get; set; } = "bottom-center";
}

public enum DisplayMode
{
    TranslationOnly,  // 翻訳のみ
    Both,             // 原文+翻訳
    OriginalOnly      // 原文のみ
}

public enum DetectedLanguage
{
    Japanese,
    ChineseSimplified,
    ChineseTraditional,
    Unknown
}
```

---

## 3. データフロー

### 3.1 メインフロー（リアルタイム音声認識・翻訳）

```
┌──────────────┐    ┌──────────────┐    ┌──────────────┐
│ PC Audio     │───▶│ WASAPI       │───▶│ AudioBuffer  │
│ (Loopback)   │    │ Capture      │    │ (16kHz mono) │
└──────────────┘    └──────────────┘    └──────┬───────┘
                                               │
      ┌────────────────────────────────────────┘
      │ Audio chunks (every 0.5-1s)
      ▼
┌──────────────┐    ┌──────────────┐    ┌──────────────┐
│ Silero VAD   │───▶│ Whisper ASR  │───▶│ Language     │
│ (音声区間)    │    │ (文字起こし)  │    │ Detection    │
└──────────────┘    └──────────────┘    └──────┬───────┘
                                               │
                    ┌──────────────────────────┘
                    │ TranscriptionResult (text + language)
                    ▼
              ┌─────────────────┐
              │ 言語が中国語？   │
              └────────┬────────┘
                 Yes   │   No
         ┌─────────────┴─────────────┐
         ▼                           ▼
┌──────────────────┐        ┌──────────────────┐
│   OPUS-MT        │        │ そのまま表示      │
│ (中→日翻訳)      │        │ (日本語テキスト)  │
└────────┬─────────┘        └────────┬─────────┘
         │ 翻訳結果                   │
         └─────────────┬─────────────┘
                       ▼
              ┌──────────────────┐
              │  OverlayWindow   │
              │  (字幕表示)      │
              └────────┬─────────┘
                       │
                       ▼
              ┌──────────────────┐
              │   LogService     │
              │  (ログ記録)      │
              └──────────────────┘
```

### 3.2 シーケンス図（音声認識・翻訳フロー）

```
User        MainWindow   AudioCapture   PythonASR    OverlayWindow
 │              │              │            │              │
 │──[開始]─────▶│              │            │              │
 │              │──Initialize()▶│            │              │
 │              │              │◀──Ready────│              │
 │              │──Start()────▶│            │              │
 │              │              │            │              │
 │              │              │──AudioChunk▶│              │
 │              │              │            │──VAD+ASR────▶│
 │              │              │            │              │
 │              │              │◀─Transcription─│          │
 │              │              │            │              │
 │              │◀─OnResult────│            │              │
 │              │              │            │              │
 │              │─────────────────────────────DisplayCaption()
 │              │              │            │              │
 │◀─[字幕表示]──│              │            │              │
```

### 3.3 プロセス間通信プロトコル

**C# → Python（初期化）**:
```json
{
  "type": "init",
  "config": {
    "whisper_model": "small",
    "device": "cpu",
    "language": "auto",
    "vad_sensitivity": "normal",
    "max_segment_length": 4.0
  }
}
```

**C# → Python（音声データ）**:
```json
{
  "type": "audio",
  "id": "chunk-001",
  "sample_rate": 16000,
  "channels": 1,
  "data": "<base64-encoded PCM data>"
}
```

**Python → C#（認識結果）**:
```json
{
  "type": "transcription",
  "id": "chunk-001",
  "success": true,
  "text": "你好，今天的会议开始了",
  "language": "zh",
  "confidence": 0.95,
  "translated_text": "こんにちは、今日の会議が始まりました",
  "segment_start": 0.0,
  "segment_end": 3.5,
  "elapsed_ms": 450
}
```

**Python → C#（エラー）**:
```json
{
  "type": "error",
  "id": "chunk-001",
  "error_code": "ASR_FAILED",
  "message": "Failed to process audio segment"
}
```

---

## 4. ディレクトリ構成

```
MojiOkoshi/
├── docs/
│   ├── SPECIFICATION.md      # 仕様書
│   └── DESIGN.md             # 設計書（本ファイル）
│
├── src/
│   ├── MojiOkoshi/           # C# WPF アプリケーション
│   │   ├── MojiOkoshi.csproj
│   │   ├── App.xaml
│   │   ├── App.xaml.cs
│   │   │
│   │   ├── Views/            # UI (XAML + コードビハインド)
│   │   │   ├── MainWindow.xaml
│   │   │   ├── MainWindow.xaml.cs
│   │   │   ├── OverlayWindow.xaml
│   │   │   ├── OverlayWindow.xaml.cs
│   │   │   ├── SettingsDialog.xaml
│   │   │   └── SettingsDialog.xaml.cs
│   │   │
│   │   ├── ViewModels/       # MVVM ViewModel
│   │   │   ├── MainViewModel.cs
│   │   │   ├── OverlayViewModel.cs
│   │   │   └── SettingsViewModel.cs
│   │   │
│   │   ├── Models/           # データモデル
│   │   │   ├── TranscriptionResult.cs
│   │   │   ├── AudioDevice.cs
│   │   │   ├── AppSettings.cs
│   │   │   └── CaptionLine.cs
│   │   │
│   │   ├── Services/         # ビジネスロジック
│   │   │   ├── IAudioSource.cs
│   │   │   ├── WasapiLoopbackCapture.cs
│   │   │   ├── MicrophoneCapture.cs
│   │   │   ├── IAsrEngine.cs
│   │   │   ├── PythonAsrEngine.cs
│   │   │   ├── LogService.cs
│   │   │   ├── HotkeyManager.cs
│   │   │   ├── SettingsManager.cs
│   │   │   └── DeviceManager.cs
│   │   │
│   │   ├── Converters/       # WPF コンバーター
│   │   │   └── BoolToVisibilityConverter.cs
│   │   │
│   │   └── Resources/        # リソース
│   │       └── Strings.ja.resx
│   │
│   └── AsrEngine/            # Python ASR/翻訳エンジン
│       ├── asr_engine.py     # メインスクリプト
│       ├── vad.py            # Silero VAD ラッパー
│       ├── translator.py     # OPUS-MT 翻訳
│       ├── requirements.txt
│       └── models/           # ダウンロード済みモデル格納先
│
├── tests/
│   ├── MojiOkoshi.Tests/     # C# ユニットテスト
│   │   └── AudioCaptureTests.cs
│   │
│   └── AsrEngine.Tests/      # Python テスト
│       └── test_asr_engine.py
│
├── scripts/
│   ├── setup-python.ps1      # Python 環境セットアップ
│   ├── download-models.ps1   # モデルダウンロード
│   └── build-release.ps1     # リリースビルド
│
├── .gitignore
├── README.md
├── LICENSE
├── CLAUDE.md
└── MojiOkoshi.sln
```

---

## 5. 詳細設計

### 5.1 音声キャプチャ（WasapiLoopbackCapture）

**実装方針**:
- NAudio の WasapiLoopbackCapture を使用してPC音声をキャプチャ
- 16kHz, 16bit, モノラルにリサンプリング（Whisper入力形式）
- バッファリングして一定間隔でPythonに送信

```csharp
public class WasapiAudioCapture : IAudioSource, IDisposable
{
    private WasapiLoopbackCapture _loopbackCapture;
    private WasapiCapture _micCapture;
    private BufferedWaveProvider _buffer;
    private MediaFoundationResampler _resampler;
    private Timer _sendTimer;

    private const int TARGET_SAMPLE_RATE = 16000;
    private const int SEND_INTERVAL_MS = 500;

    public event Action<byte[], int> OnAudioDataReceived;

    public void StartCapture(bool enableLoopback, bool enableMicrophone, string deviceId)
    {
        if (enableLoopback)
        {
            _loopbackCapture = new WasapiLoopbackCapture();
            _loopbackCapture.DataAvailable += OnLoopbackDataAvailable;
            _loopbackCapture.StartRecording();
        }

        if (enableMicrophone)
        {
            var device = GetDeviceById(deviceId);
            _micCapture = new WasapiCapture(device);
            _micCapture.DataAvailable += OnMicDataAvailable;
            _micCapture.StartRecording();
        }

        // 定期的にバッファをPythonに送信
        _sendTimer = new Timer(SendAudioBuffer, null, SEND_INTERVAL_MS, SEND_INTERVAL_MS);
    }

    private void OnLoopbackDataAvailable(object sender, WaveInEventArgs e)
    {
        // リサンプリング: 元の形式 → 16kHz mono
        var resampled = ResampleTo16kHzMono(e.Buffer, e.BytesRecorded, _loopbackCapture.WaveFormat);
        _buffer.AddSamples(resampled, 0, resampled.Length);
    }

    private byte[] ResampleTo16kHzMono(byte[] data, int count, WaveFormat sourceFormat)
    {
        using var inputStream = new RawSourceWaveStream(
            new MemoryStream(data, 0, count), sourceFormat);

        var targetFormat = new WaveFormat(TARGET_SAMPLE_RATE, 16, 1);
        using var resampler = new MediaFoundationResampler(inputStream, targetFormat);

        var outputBuffer = new byte[count * 2]; // 余裕を持って確保
        int bytesRead = resampler.Read(outputBuffer, 0, outputBuffer.Length);

        var result = new byte[bytesRead];
        Array.Copy(outputBuffer, result, bytesRead);
        return result;
    }

    private void SendAudioBuffer(object state)
    {
        if (_buffer.BufferedBytes > 0)
        {
            var data = new byte[_buffer.BufferedBytes];
            int read = _buffer.Read(data, 0, data.Length);
            OnAudioDataReceived?.Invoke(data, read);
        }
    }

    public List<AudioDevice> GetAvailableDevices()
    {
        var devices = new List<AudioDevice>();
        var enumerator = new MMDeviceEnumerator();

        // Loopback (出力デバイス)
        foreach (var device in enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
        {
            devices.Add(new AudioDevice
            {
                Id = device.ID,
                Name = device.FriendlyName,
                DeviceType = AudioDeviceType.Loopback,
                IsDefault = device.ID == enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia).ID
            });
        }

        // Microphone (入力デバイス)
        foreach (var device in enumerator.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active))
        {
            devices.Add(new AudioDevice
            {
                Id = device.ID,
                Name = device.FriendlyName,
                DeviceType = AudioDeviceType.Microphone,
                IsDefault = device.ID == enumerator.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Multimedia).ID
            });
        }

        return devices;
    }

    public void Dispose()
    {
        _sendTimer?.Dispose();
        _loopbackCapture?.StopRecording();
        _loopbackCapture?.Dispose();
        _micCapture?.StopRecording();
        _micCapture?.Dispose();
        _resampler?.Dispose();
    }
}
```

### 5.2 Python ASR/翻訳エンジン（asr_engine.py）

```python
#!/usr/bin/env python3
"""
MojiOkoshi ASR Engine
Whisper-based speech recognition with OPUS-MT translation
"""

import sys
import json
import base64
import numpy as np
from typing import Optional
import torch

# Whisper / faster-whisper
try:
    from faster_whisper import WhisperModel
    USE_FASTER_WHISPER = True
except ImportError:
    import whisper
    USE_FASTER_WHISPER = False

# Silero VAD
from silero_vad import load_silero_vad, get_speech_timestamps

# Translation
from transformers import MarianMTModel, MarianTokenizer


class AsrEngine:
    def __init__(self):
        self.whisper_model = None
        self.vad_model = None
        self.translator = None
        self.tokenizer = None
        self.device = "cpu"
        self.config = {}
        self.translation_cache = {}

    def initialize(self, config: dict) -> bool:
        """モデルを初期化"""
        try:
            self.config = config
            self.device = "cuda" if config.get("device") == "cuda" and torch.cuda.is_available() else "cpu"

            # Whisper モデルロード
            model_name = config.get("whisper_model", "small")
            self._send_status(f"Loading Whisper model: {model_name}")

            if USE_FASTER_WHISPER:
                self.whisper_model = WhisperModel(
                    model_name,
                    device=self.device,
                    compute_type="float16" if self.device == "cuda" else "int8"
                )
            else:
                self.whisper_model = whisper.load_model(model_name, device=self.device)

            # Silero VAD ロード
            self._send_status("Loading Silero VAD")
            self.vad_model = load_silero_vad()

            # OPUS-MT 翻訳モデルロード
            self._send_status("Loading translation model")
            self.tokenizer = MarianTokenizer.from_pretrained("Helsinki-NLP/opus-mt-zh-ja")
            self.translator = MarianMTModel.from_pretrained("Helsinki-NLP/opus-mt-zh-ja")
            self.translator.to(self.device)
            self.translator.eval()

            return True

        except Exception as e:
            self._send_error("INIT_FAILED", str(e))
            return False

    def process_audio(self, audio_data: bytes, request_id: str) -> None:
        """音声データを処理して認識・翻訳結果を返す"""
        import time
        start_time = time.time()

        try:
            # Base64デコード → numpy配列
            audio_np = np.frombuffer(audio_data, dtype=np.int16).astype(np.float32) / 32768.0

            # VADで音声区間を検出
            speech_timestamps = get_speech_timestamps(
                audio_np,
                self.vad_model,
                sampling_rate=16000,
                threshold=self._get_vad_threshold()
            )

            if not speech_timestamps:
                # 音声なし
                return

            # Whisperで認識
            if USE_FASTER_WHISPER:
                segments, info = self.whisper_model.transcribe(
                    audio_np,
                    language=self._get_language_hint(),
                    beam_size=5
                )
                text = " ".join([seg.text for seg in segments])
                detected_lang = info.language
            else:
                result = self.whisper_model.transcribe(
                    audio_np,
                    language=self._get_language_hint()
                )
                text = result["text"]
                detected_lang = result.get("language", "unknown")

            if not text.strip():
                return

            # 翻訳（中国語の場合のみ）
            translated_text = ""
            if detected_lang in ["zh", "chinese"]:
                translated_text = self._translate(text)

            elapsed_ms = int((time.time() - start_time) * 1000)

            self._send_result(
                request_id=request_id,
                text=text.strip(),
                language=detected_lang,
                translated_text=translated_text,
                elapsed_ms=elapsed_ms
            )

        except Exception as e:
            self._send_error("PROCESS_FAILED", str(e), request_id)

    def _translate(self, text: str) -> str:
        """中国語→日本語翻訳"""
        # キャッシュチェック
        if text in self.translation_cache:
            return self.translation_cache[text]

        try:
            inputs = self.tokenizer(text, return_tensors="pt", padding=True)
            inputs = {k: v.to(self.device) for k, v in inputs.items()}

            with torch.no_grad():
                translated = self.translator.generate(**inputs)

            result = self.tokenizer.decode(translated[0], skip_special_tokens=True)

            # キャッシュに保存
            if len(self.translation_cache) < 1000:
                self.translation_cache[text] = result

            return result

        except Exception as e:
            self._send_error("TRANSLATION_FAILED", str(e))
            return ""

    def _get_vad_threshold(self) -> float:
        """VAD感度設定から閾値を取得"""
        sensitivity = self.config.get("vad_sensitivity", "normal")
        thresholds = {"low": 0.7, "normal": 0.5, "high": 0.3}
        return thresholds.get(sensitivity, 0.5)

    def _get_language_hint(self) -> Optional[str]:
        """言語ヒントを取得"""
        lang = self.config.get("language", "auto")
        if lang == "auto":
            return None
        return lang

    def _send_status(self, message: str) -> None:
        print(json.dumps({"type": "status", "message": message}), flush=True)

    def _send_result(self, request_id: str, text: str, language: str,
                     translated_text: str, elapsed_ms: int) -> None:
        response = {
            "type": "transcription",
            "id": request_id,
            "success": True,
            "text": text,
            "language": language,
            "translated_text": translated_text,
            "elapsed_ms": elapsed_ms
        }
        print(json.dumps(response, ensure_ascii=False), flush=True)

    def _send_error(self, error_code: str, message: str, request_id: str = None) -> None:
        response = {
            "type": "error",
            "id": request_id,
            "error_code": error_code,
            "message": message
        }
        print(json.dumps(response, ensure_ascii=False), flush=True)


def main():
    engine = AsrEngine()

    # メインループ
    for line in sys.stdin:
        try:
            request = json.loads(line.strip())
            req_type = request.get("type")

            if req_type == "init":
                if engine.initialize(request.get("config", {})):
                    print(json.dumps({"type": "ready"}), flush=True)
                else:
                    sys.exit(1)

            elif req_type == "audio":
                audio_data = base64.b64decode(request["data"])
                engine.process_audio(audio_data, request["id"])

            elif req_type == "shutdown":
                break

        except json.JSONDecodeError:
            engine._send_error("INVALID_JSON", "Failed to parse request")
        except KeyError as e:
            engine._send_error("MISSING_FIELD", f"Missing required field: {e}")


if __name__ == "__main__":
    main()
```

### 5.3 オーバーレイウィンドウ（OverlayWindow.xaml）

```xml
<Window x:Class="MojiOkoshi.Views.OverlayWindow"
        xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        Title="MojiOkoshi Overlay"
        WindowStyle="None"
        AllowsTransparency="True"
        Topmost="True"
        ShowInTaskbar="False"
        ResizeMode="CanResizeWithGrip"
        Background="Transparent">

    <Window.Resources>
        <Style x:Key="CaptionTextStyle" TargetType="TextBlock">
            <Setter Property="FontFamily" Value="{Binding FontFamily}"/>
            <Setter Property="FontSize" Value="{Binding FontSize}"/>
            <Setter Property="Foreground" Value="{Binding ForegroundColor}"/>
            <Setter Property="TextWrapping" Value="Wrap"/>
            <Setter Property="Margin" Value="10,2"/>
        </Style>
    </Window.Resources>

    <Grid MouseLeftButtonDown="Grid_MouseLeftButtonDown">
        <!-- 半透明背景 -->
        <Border CornerRadius="8"
                Background="{Binding BackgroundColor}"
                Opacity="{Binding BackgroundOpacity}"/>

        <!-- 字幕表示エリア -->
        <ScrollViewer VerticalScrollBarVisibility="Hidden"
                      HorizontalScrollBarVisibility="Disabled"
                      Margin="5">
            <ItemsControl ItemsSource="{Binding CaptionLines}">
                <ItemsControl.ItemTemplate>
                    <DataTemplate>
                        <StackPanel Margin="0,3">
                            <!-- 原文（表示モードに応じて表示/非表示） -->
                            <TextBlock Text="{Binding OriginalText}"
                                       Style="{StaticResource CaptionTextStyle}"
                                       Foreground="#AAAAAA"
                                       Visibility="{Binding ShowOriginal,
                                           Converter={StaticResource BoolToVisibility}}"/>
                            <!-- 翻訳文 / 日本語テキスト -->
                            <TextBlock Text="{Binding DisplayText}"
                                       Style="{StaticResource CaptionTextStyle}"/>
                        </StackPanel>
                    </DataTemplate>
                </ItemsControl.ItemTemplate>
            </ItemsControl>
        </ScrollViewer>

        <!-- リサイズグリップ -->
        <ResizeGrip HorizontalAlignment="Right"
                    VerticalAlignment="Bottom"
                    Cursor="SizeNWSE"/>
    </Grid>
</Window>
```

### 5.4 グローバルホットキー（HotkeyManager）

```csharp
public class HotkeyManager : IDisposable
{
    private const int WM_HOTKEY = 0x0312;

    private IntPtr _windowHandle;
    private Dictionary<int, Action> _hotkeyActions = new();
    private int _hotkeyIdCounter = 0;

    [DllImport("user32.dll")]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    public void Initialize(IntPtr windowHandle)
    {
        _windowHandle = windowHandle;
    }

    public int RegisterHotkey(ModifierKeys modifiers, Key key, Action callback)
    {
        int id = ++_hotkeyIdCounter;
        uint mod = ConvertModifiers(modifiers);
        uint vk = (uint)KeyInterop.VirtualKeyFromKey(key);

        if (!RegisterHotKey(_windowHandle, id, mod, vk))
        {
            throw new InvalidOperationException($"Failed to register hotkey: {modifiers}+{key}");
        }

        _hotkeyActions[id] = callback;
        return id;
    }

    public void ProcessHotkeyMessage(int hotkeyId)
    {
        if (_hotkeyActions.TryGetValue(hotkeyId, out var action))
        {
            action?.Invoke();
        }
    }

    public void Dispose()
    {
        foreach (var id in _hotkeyActions.Keys)
        {
            UnregisterHotKey(_windowHandle, id);
        }
        _hotkeyActions.Clear();
    }

    private uint ConvertModifiers(ModifierKeys modifiers)
    {
        uint result = 0;
        if (modifiers.HasFlag(ModifierKeys.Alt)) result |= 0x0001;
        if (modifiers.HasFlag(ModifierKeys.Control)) result |= 0x0002;
        if (modifiers.HasFlag(ModifierKeys.Shift)) result |= 0x0004;
        return result;
    }
}
```

---

## 6. エラー処理・例外設計

### 6.1 エラー分類

| カテゴリ | エラー | 対処 |
|----------|--------|------|
| 起動時 | Python 環境エラー | セットアップガイド表示 |
| 起動時 | モデルロード失敗 | 再ダウンロードオプション表示 |
| 起動時 | オーディオデバイスなし | デバイス選択画面表示 |
| 起動時 | CUDA利用不可 | CPUモードにフォールバック |
| 実行時 | 音声キャプチャ失敗 | 再接続試行（3回） |
| 実行時 | ASR処理エラー | エラーログ記録、処理継続 |
| 実行時 | 翻訳エラー | 原文のみ表示 |
| 実行時 | Python プロセス異常終了 | 自動再起動 |

### 6.2 リカバリー戦略

```csharp
public class AsrServiceWithRecovery : IAsrEngine
{
    private readonly IAsrEngine _innerEngine;
    private readonly int _maxRetries = 3;
    private int _consecutiveFailures = 0;

    public async Task ProcessWithRecoveryAsync(byte[] audioData)
    {
        try
        {
            await _innerEngine.ProcessAudioAsync(audioData);
            _consecutiveFailures = 0;
        }
        catch (Exception ex)
        {
            _consecutiveFailures++;
            OnError?.Invoke($"ASR error ({_consecutiveFailures}/{_maxRetries}): {ex.Message}");

            if (_consecutiveFailures >= _maxRetries)
            {
                OnError?.Invoke("Restarting ASR engine...");
                await RestartEngineAsync();
                _consecutiveFailures = 0;
            }
        }
    }

    private async Task RestartEngineAsync()
    {
        _innerEngine.Shutdown();
        await Task.Delay(1000);
        await _innerEngine.Initialize();
    }
}
```

---

## 7. テスト計画

### 7.1 ユニットテスト

| テスト対象 | テスト内容 |
|------------|------------|
| AudioCapture | リサンプリング精度 |
| AudioCapture | デバイス列挙 |
| AsrService | リクエスト/レスポンスのシリアライズ |
| SettingsManager | 設定の読み書き |
| LogService | ログフォーマット |

### 7.2 統合テスト

| テスト項目 | 内容 |
|------------|------|
| E2E認識フロー | 音声入力 → 認識 → 翻訳 → 表示 |
| 長時間稼働 | 8時間連続動作 |
| 負荷テスト | 高速連続入力時の挙動 |
| 回復テスト | エンジン再起動後の復帰 |
| 遅延測定 | 発話から表示までの遅延 |

---

## 8. デプロイメント

### 8.1 配布形態

| 形態 | 内容 |
|------|------|
| インストーラー | MSIX パッケージ（推奨） |
| ポータブル | ZIP 展開式 |

### 8.2 依存関係の同梱

```
MojiOkoshi/
├── MojiOkoshi.exe
├── Python/                    # 埋め込み Python
│   ├── python.exe
│   └── Lib/site-packages/
│       ├── torch/
│       ├── transformers/
│       ├── faster_whisper/
│       └── silero_vad/
├── Models/                    # 各種モデル
│   ├── whisper-small/
│   ├── silero_vad.jit
│   └── opus-mt-zh-ja/
└── settings.json
```

### 8.3 初回セットアップフロー

```
1. アプリ起動
2. Python 環境チェック → なければ埋め込み Python 展開
3. モデルチェック → なければダウンロード
   - Whisper small: ~500MB
   - Silero VAD: ~10MB
   - OPUS-MT: ~300MB
4. オーディオデバイス検出
5. メイン画面表示
```

### 8.4 requirements.txt

```
torch>=2.0.0
torchaudio>=2.0.0
transformers>=4.30.0
faster-whisper>=0.10.0
silero-vad>=4.0.0
numpy>=1.24.0
sentencepiece>=0.1.99
```

---

## 9. 改訂履歴

| バージョン | 日付 | 変更内容 |
|------------|------|----------|
| 1.0 | 2025-01-08 | 初版作成（A案: Live Captions連携） |
| 2.0 | 2025-01-09 | B案（完全自前実装）に変更 |
