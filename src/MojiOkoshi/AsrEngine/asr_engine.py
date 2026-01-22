#!/usr/bin/env python3
"""
MojiOkoshi ASR Engine
Whisper-based speech recognition with OPUS-MT translation
"""

import sys
import json
import base64
import numpy as np
import threading
import queue
import time
from typing import Optional
import warnings

# Suppress warnings
warnings.filterwarnings("ignore")

# Check for required packages
def check_dependencies():
    missing = []
    try:
        import torch
    except ImportError:
        missing.append("torch")

    try:
        from transformers import MarianMTModel, MarianTokenizer
    except ImportError:
        missing.append("transformers")

    # Check for whisper
    try:
        from faster_whisper import WhisperModel
    except ImportError:
        try:
            import whisper
        except ImportError:
            missing.append("faster-whisper or openai-whisper")

    if missing:
        print(json.dumps({
            "type": "error",
            "error_code": "MISSING_DEPENDENCIES",
            "message": f"Missing packages: {', '.join(missing)}. Run: pip install {' '.join(missing)}"
        }), flush=True)
        sys.exit(1)

check_dependencies()

import torch

# Try faster-whisper first, fall back to original whisper
try:
    from faster_whisper import WhisperModel
    USE_FASTER_WHISPER = True
except ImportError:
    import whisper
    USE_FASTER_WHISPER = False

from transformers import MarianMTModel, MarianTokenizer


class AsrEngine:
    def __init__(self):
        self.whisper_model = None
        self.translator = None
        self.tokenizer = None
        self.device = "cpu"
        self.config = {}
        self.translation_cache = {}
        self.cache_max_size = 1000

    def initialize(self, config: dict) -> bool:
        """Initialize models"""
        try:
            self.config = config

            # Determine device
            if config.get("device") == "cuda" and torch.cuda.is_available():
                self.device = "cuda"
            else:
                self.device = "cpu"

            self._send_status(f"Using device: {self.device}")

            # Load Whisper model
            model_name = config.get("whisper_model", "small")
            self._send_status(f"Loading Whisper model: {model_name}")

            if USE_FASTER_WHISPER:
                compute_type = "float16" if self.device == "cuda" else "int8"
                self.whisper_model = WhisperModel(
                    model_name,
                    device=self.device,
                    compute_type=compute_type
                )
            else:
                self.whisper_model = whisper.load_model(model_name, device=self.device)

            # Load translation model (Chinese -> Japanese)
            translation_model = "Helsinki-NLP/opus-mt-tc-big-zh-ja"
            self._send_status(f"Loading translation model: {translation_model}")
            self.tokenizer = MarianTokenizer.from_pretrained(translation_model)
            self.translator = MarianMTModel.from_pretrained(translation_model)
            self.translator.to(self.device)
            self.translator.eval()

            self._send_status("All models loaded successfully")
            return True

        except Exception as e:
            self._send_error("INIT_FAILED", str(e))
            return False

    def process_audio(self, audio_data: bytes, request_id: str) -> None:
        """Process audio data and return transcription + translation"""
        import time
        start_time = time.time()

        try:
            # Convert bytes to numpy array (16-bit PCM -> float32)
            audio_np = np.frombuffer(audio_data, dtype=np.int16).astype(np.float32) / 32768.0

            # Debug: log audio stats
            audio_max = np.abs(audio_np).max()
            audio_len = len(audio_np)
            self._send_status(f"[Debug] Audio: {audio_len} samples, max amplitude: {audio_max:.4f}")

            # Skip if audio is too short
            if len(audio_np) < 1600:  # Less than 0.1 seconds at 16kHz
                self._send_status(f"[Debug] Skipped: too short ({audio_len} < 1600)")
                return

            # Check if audio has actual content (not just silence)
            if audio_max < 0.01:
                self._send_status(f"[Debug] Skipped: silence (max={audio_max:.4f})")
                return

            # Transcribe with Whisper
            language_hint = self._get_language_hint()

            if USE_FASTER_WHISPER:
                segments, info = self.whisper_model.transcribe(
                    audio_np,
                    language=language_hint,
                    beam_size=5,
                    vad_filter=True,
                    vad_parameters=dict(
                        min_silence_duration_ms=500,
                        threshold=self._get_vad_threshold()
                    )
                )
                text = " ".join([seg.text for seg in segments]).strip()
                detected_lang = info.language
            else:
                result = self.whisper_model.transcribe(
                    audio_np,
                    language=language_hint,
                    fp16=(self.device == "cuda")
                )
                text = result["text"].strip()
                detected_lang = result.get("language", "unknown")

            self._send_status(f"[Debug] Whisper result: lang={detected_lang}, text='{text[:50] if text else '(empty)'}...'")

            if not text:
                return

            # Translate only if Chinese (not Japanese)
            translated_text = ""

            # Check if text contains Japanese-specific characters (hiragana/katakana)
            has_japanese = any('\u3040' <= c <= '\u309f' or '\u30a0' <= c <= '\u30ff' for c in text)

            # Only translate if detected as Chinese AND no Japanese characters
            if detected_lang in ["zh", "chinese", "yue"] and not has_japanese:
                translated_text = self._translate(text)
                self._send_status(f"[Debug] Translated: {translated_text[:50] if translated_text else '(empty)'}...")
            elif has_japanese:
                self._send_status(f"[Debug] Japanese detected, skipping translation")
                detected_lang = "ja"  # Correct the language

            elapsed_ms = int((time.time() - start_time) * 1000)

            # Always send result
            self._send_status(f"[Debug] Sending result: lang={detected_lang}, text_len={len(text)}, trans_len={len(translated_text)}")
            self._send_result(
                request_id=request_id,
                text=text,
                language=detected_lang,
                translated_text=translated_text,
                elapsed_ms=elapsed_ms
            )

        except Exception as e:
            self._send_error("PROCESS_FAILED", str(e), request_id)

    def _translate(self, text: str) -> str:
        """Translate Chinese to Japanese"""
        if not text:
            return ""

        # Check cache
        if text in self.translation_cache:
            return self.translation_cache[text]

        try:
            inputs = self.tokenizer(text, return_tensors="pt", padding=True, truncation=True, max_length=512)
            inputs = {k: v.to(self.device) for k, v in inputs.items()}

            with torch.no_grad():
                translated = self.translator.generate(**inputs, max_length=512)

            result = self.tokenizer.decode(translated[0], skip_special_tokens=True)

            # Add to cache (with size limit)
            if len(self.translation_cache) >= self.cache_max_size:
                # Remove oldest entry
                first_key = next(iter(self.translation_cache))
                del self.translation_cache[first_key]
            self.translation_cache[text] = result

            return result

        except Exception as e:
            self._send_error("TRANSLATION_FAILED", str(e))
            return ""

    def _get_vad_threshold(self) -> float:
        """Get VAD threshold based on sensitivity setting"""
        sensitivity = self.config.get("vad_sensitivity", "normal")
        thresholds = {"low": 0.7, "normal": 0.5, "high": 0.3}
        return thresholds.get(sensitivity, 0.5)

    def _get_language_hint(self) -> Optional[str]:
        """Get language hint for Whisper"""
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


class AudioProcessor:
    """Async audio processor with queue to handle backpressure"""

    def __init__(self, engine: AsrEngine):
        self.engine = engine
        self.audio_queue = queue.Queue(maxsize=5)  # Max 5 chunks queued
        self.running = False
        self.worker_thread = None
        self.accumulated_audio = []
        self.last_process_time = 0
        self.min_process_interval = 1.0  # Process at most every 1 second

    def start(self):
        self.running = True
        self.worker_thread = threading.Thread(target=self._worker, daemon=True)
        self.worker_thread.start()

    def stop(self):
        self.running = False
        if self.worker_thread:
            self.worker_thread.join(timeout=2)

    def add_audio(self, audio_data: bytes, request_id: str):
        """Add audio to queue, dropping old data if full"""
        try:
            # Try to add to queue, if full, remove oldest and add new
            if self.audio_queue.full():
                try:
                    self.audio_queue.get_nowait()  # Drop oldest
                except queue.Empty:
                    pass
            self.audio_queue.put_nowait((audio_data, request_id))
        except queue.Full:
            pass  # Skip if still full

    def _worker(self):
        """Worker thread that processes audio from queue"""
        while self.running:
            try:
                # Collect all available audio chunks
                chunks = []
                try:
                    # Wait for at least one chunk
                    chunk = self.audio_queue.get(timeout=0.5)
                    chunks.append(chunk)

                    # Grab any additional queued chunks
                    while not self.audio_queue.empty():
                        try:
                            chunks.append(self.audio_queue.get_nowait())
                        except queue.Empty:
                            break
                except queue.Empty:
                    continue

                if not chunks:
                    continue

                # Combine all audio chunks
                combined_audio = b''.join([c[0] for c in chunks])
                request_id = chunks[-1][1]  # Use last chunk's ID

                # Process combined audio
                self.engine.process_audio(combined_audio, request_id)

            except Exception as e:
                self.engine._send_error("WORKER_ERROR", str(e))


def main():
    engine = AsrEngine()
    processor = None

    # Main loop - read JSON commands from stdin
    for line in sys.stdin:
        try:
            line = line.strip()
            if not line:
                continue

            request = json.loads(line)
            req_type = request.get("type")

            if req_type == "init":
                config = request.get("config", {})
                if engine.initialize(config):
                    processor = AudioProcessor(engine)
                    processor.start()
                    print(json.dumps({"type": "ready"}), flush=True)
                else:
                    sys.exit(1)

            elif req_type == "audio":
                if processor:
                    audio_data = base64.b64decode(request["data"])
                    processor.add_audio(audio_data, request["id"])

            elif req_type == "shutdown":
                if processor:
                    processor.stop()
                break

        except json.JSONDecodeError as e:
            engine._send_error("INVALID_JSON", f"Failed to parse request: {e}")
        except KeyError as e:
            engine._send_error("MISSING_FIELD", f"Missing required field: {e}")
        except Exception as e:
            engine._send_error("UNKNOWN_ERROR", str(e))

    if processor:
        processor.stop()


if __name__ == "__main__":
    main()
