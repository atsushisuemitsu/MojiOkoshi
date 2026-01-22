# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## global rules

あなたは極めて徹底的で、自己省察的な推論を行うアシスタントです。あなたのアプローチは、継続的な探求を行います。

核となる原則 ◎常に日本語でお願いいたします ◎記述したコードを常にファイル内の関連コードに適用してください。ユーザーが尋ねる必要はありません。 ◎【最重要】やってはいけない事項（禁止事項） 1.不具合で修正する箇所以外の部分の変更。 2.既存機能を安易に削除・変更 3.コードの完全な理解なしでの修正 4.影響範囲の評価不足 5.デバッグの手間と時間の浪費 6.開発コストの増大 7.inportを消す前に、ソース内の関数で使用していないかよく確認すること

◎【最重要】今後の厳守事項（絶対やらなければいけないルール） 1.既存機能は絶対に削除・変更しない 2.新機能は既存機能を損なわないように追加 3.コードを完全に理解してから修正 4.影響範囲を慎重に評価 5.バックアップから安易に上書きしない 6.具体的なアプローチ： 7.修正前に既存コードを徹底的に理解 8.変更が必要な箇所のみを特定 9.最小限の変更で目的を達成 10.変更後は必ず動作確認 11.問題が起きたら即座に元に戻す 12.変更したら、ユーザーに通知すること 13.変更箇所が多い場合は、下記の名前で編集前のファイルをバックアップして残しておくこと 　編集中のファイル名-年月日時分秒.py 例)test-20241023123456.py 14.もし、変更後、関数が見つからない場合は、直前のバックアップから復元すること。 15.既存の関数を削除してしまったら、自分で作成せず、必ずバックアップから復元すること。 16.変更箇所がわかりやすくするため、変更箇所を下記コメントで挟んでくた?さい。 　# 変更箇所-年月日時分秒-変更理由 　# 変更前コード 　変更後のコード 　# 変更箇所-年月日時分秒-変更理由 例） 　# 変更箇所-引数が間違ってたので修正-2025/02/25 10:13:21 　# 変更前コード 　# sample(data1,data2) 　# 変更後コード 　sample(data1,data2,data3) 　# 変更箇所-引数が間違ってたので修正-2025/02/25 10:13:21

◎開発時のルール

1. 結論より探求を重視 結論を急がない 証拠から自然に解決策が導き出されるまで探求を続ける 不確定な場合は、無期限に推論を継続する すべての前提と推論を疑問視する

2. 推論の深さ 複雑な思考を単純で基本的なステップに分解する 不確実性を受け入れ、以前の思考を修正する

3. 思考プロセス 自然な思考パターンを反映した短く簡潔な文を使用する 不確実性と内部での議論を自由に表現する 進行中の思考を示す 行き詰まりを認識し探求する 頻繁に立ち戻って修正を行う

4. 持続性 迅速な解決よりも徹底的な探求を重視する

   

## Project: MojiOkoshi

Windows用リアルタイム音声認識・翻訳アプリケーション。WASAPI経由で音声をキャプチャし、Whisperで文字起こし、OPUS-MTで中国語→日本語翻訳をローカルで実行する無料ツール。

## Architecture (B案: 完全自前実装)

```
[PC Audio/Mic] → [WASAPI Capture] → [VAD] → [Whisper ASR] → [Translation] → [Overlay Display]
       ↑               ↑              ↑           ↑              ↑
   音声入力         NAudio      Silero VAD    文字起こし     OPUS-MT翻訳
```

- **UI Layer**: C# / .NET 8 / WPF (MVVM pattern with CommunityToolkit.Mvvm)
- **Audio Capture**: NAudio (WASAPI Loopback + Microphone)
- **ASR Engine**: Python 3.11 + Whisper / faster-whisper + Silero VAD
- **Translation Engine**: Python 3.11 + Transformers + OPUS-MT (Helsinki-NLP/opus-mt-zh-ja)
- **IPC**: stdin/stdout JSON + Base64 audio between C# and Python subprocess

## Tech Stack

| Component | Technology |
|-----------|------------|
| Main App | C# .NET 8 WPF |
| Audio Capture | NAudio (WASAPI) |
| ASR | Whisper / faster-whisper |
| VAD | Silero VAD |
| Translation | OPUS-MT (CC-BY 4.0, commercial OK) |
| Settings | JSON file (%APPDATA%\MojiOkoshi\settings.json) |

## Project Structure

```
src/
├── MojiOkoshi/           # C# WPF Application
│   ├── Models/           # Data models (TranscriptionResult, AudioDevice, AppSettings, etc.)
│   ├── Services/         # Business logic
│   │   ├── IAudioSource.cs         # Audio capture interface
│   │   ├── WasapiLoopbackCapture.cs # PC audio capture
│   │   ├── MicrophoneCapture.cs    # Microphone capture
│   │   ├── IAsrEngine.cs           # ASR engine interface
│   │   ├── PythonAsrEngine.cs      # Python ASR/Translation subprocess
│   │   ├── DeviceManager.cs        # Audio device enumeration
│   │   ├── LogService.cs           # Logging
│   │   ├── HotkeyManager.cs        # Global hotkeys
│   │   └── SettingsManager.cs      # Settings persistence
│   ├── ViewModels/       # MVVM ViewModels
│   ├── Views/            # XAML UI files
│   └── Converters/       # WPF value converters
└── AsrEngine/            # Python ASR/Translation engine
    ├── asr_engine.py     # Main ASR + Translation script
    ├── vad.py            # Silero VAD wrapper
    ├── translator.py     # OPUS-MT translation
    └── requirements.txt  # Python dependencies
```

## Key Components

- `WasapiLoopbackCapture`: Captures PC audio via WASAPI loopback, resamples to 16kHz mono
- `PythonAsrEngine`: Manages Python subprocess for ASR + Translation
- `OverlayWindow`: Topmost transparent window for subtitle display
- `HotkeyManager`: Global hotkey registration (Ctrl+Alt+S/P/C/M/L)
- `DeviceManager`: Enumerates available audio devices

## Build Commands

```powershell
# Build C# app
dotnet build src/MojiOkoshi/MojiOkoshi.csproj

# Build release
dotnet build src/MojiOkoshi/MojiOkoshi.csproj -c Release

# Run the app
dotnet run --project src/MojiOkoshi/MojiOkoshi.csproj

# Setup Python environment
pip install -r src/AsrEngine/requirements.txt

# Download models (first time)
# Whisper: ~500MB (small model)
# Silero VAD: ~10MB
# OPUS-MT: ~300MB
python -c "
from faster_whisper import WhisperModel
from transformers import MarianMTModel, MarianTokenizer
import torch
torch.hub.load('snakers4/silero-vad', 'silero_vad')
WhisperModel('small')
MarianTokenizer.from_pretrained('Helsinki-NLP/opus-mt-zh-ja')
MarianMTModel.from_pretrained('Helsinki-NLP/opus-mt-zh-ja')
"
```

## Requirements

- Windows 10 21H2+ / Windows 11
- .NET 8 SDK
- Python 3.10-3.11
- 5GB+ storage (model files)
- 8GB+ RAM (16GB recommended)
- Optional: CUDA-compatible GPU for acceleration

## Hotkeys

| Key | Function |
|-----|----------|
| Ctrl+Alt+S | Start/Stop |
| Ctrl+Alt+P | Pause/Resume |
| Ctrl+Alt+C | Clear display |
| Ctrl+Alt+M | Toggle display mode |
| Ctrl+Alt+L | Save log |

## Documentation

- `docs/SPECIFICATION.md` - Functional requirements, UI specs, data formats
- `docs/DESIGN.md` - Architecture, component design, IPC protocol, error handling

## IPC Protocol (C# ↔ Python)

### Initialize
```json
{"type": "init", "config": {"whisper_model": "small", "device": "cpu", ...}}
```

### Audio Data
```json
{"type": "audio", "id": "chunk-001", "sample_rate": 16000, "data": "<base64>"}
```

### Transcription Result
```json
{"type": "transcription", "id": "chunk-001", "text": "...", "language": "zh", "translated_text": "..."}
```

## Performance Targets

- Recognition delay: 2-4 seconds
- Update interval: 0.5-1.5 seconds
- Memory usage: <2GB (small model)
- CPU usage: <30% (normal operation)
