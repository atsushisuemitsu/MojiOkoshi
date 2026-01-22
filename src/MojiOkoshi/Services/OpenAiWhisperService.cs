using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Threading;
using MojiOkoshi.Models;

namespace MojiOkoshi.Services;

public class OpenAiWhisperService : IAsrEngine
{
    private readonly HttpClient _httpClient;
    private readonly string _apiKey;
    private readonly string _language;
    private bool _isReady;
    private bool _disposed;

    // Multi-task processing: allow up to 3 concurrent API calls
    private readonly SemaphoreSlim _concurrencySemaphore = new SemaphoreSlim(3, 3);
    private int _activeTaskCount = 0;

    private const string WHISPER_API_URL = "https://api.openai.com/v1/audio/transcriptions";
    private const int MIN_AUDIO_BYTES = 3200; // Minimum 0.1 second of audio at 16kHz 16-bit mono

    // Known hallucination patterns (Whisper outputs these on silence/noise)
    private static readonly string[] HallucinationPatterns = new[]
    {
        // Korean patterns
        "MBC 뉴스", "이덕영입니다", "신선한 경제", "지금까지", "뉴스 스토리", "워싱턴에서",
        // English patterns
        "Subs by", "by H.", "www.", ".com", ".co.uk", "Thank you for watching", "Thanks for watching",
        "Thank you.", "Thank you", "subtitles", "Subscribe", "amara.org", "you", "You",
        "by bwd", "Mata ne", "belongs to",
        // Japanese patterns
        "ご視聴ありがとうございました", "視聴ありがとう", "ご覧いただきありがとう",
        "視聴してくださって", "本当にありがとうございます",
        "チャンネル登録", "高評価", "お待ちしております", "おしまい",
        "見てくれてありがとう", "ご視聴いただき", "ありがとうございました", "謝謝觀看",
        // Chinese Simplified (简体字)
        "字幕由", "Amara.org", "社群提供", "社区提供",
        "MING PAO", "明镜", "点点栏目", "请不吝点赞", "订阅", "转发", "打赏支持",
        "优优独播", "YoYo Television", "大紀元", "本台立場",
        "由 Amara", "拜拜", "謝謝", "中文字幕",
        // Chinese Traditional (繁體字) - same patterns
        "明鏡", "點點欄目", "請不吝點贊", "訂閱", "轉發", "打賞支持",
        "優優獨播", "字幕提供", "中文字幕提供", "請多多指教", "多多指教",
        "感謝收看", "感谢收看", "欢迎订阅", "歡迎訂閱",
        // Short meaningless phrases often hallucinated
        "互相愛", "守四方", "就这样", "就這樣",
        // TV/Video ending phrases
        "下次再見", "下期再见", "下次再见", "下期再見",
        "再見", "再见",
        // Subtitle team names
        "字幕組", "字幕组", "CC字幕", "沛隊",
        // Other common hallucinations
        "小明星", "大跟班",
        // Prompt-related hallucinations (Whisper sometimes outputs these)
        "请准确转录", "准确转录", "这是中文对话",
        "正確に書き起こして", "書き起こしてください", "日本語の会話",
        "transcribe accurately", "English conversation"
    };

    public event Action<TranscriptionResult>? OnTranscriptionReceived;
    public event Action<string>? OnStatus;
    public event Action<string>? OnError;

    public bool IsReady => _isReady;

    public OpenAiWhisperService(string apiKey, string language = "ja")
    {
        _apiKey = apiKey;
        _language = language;
        _httpClient = new HttpClient();
        _httpClient.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", apiKey);
        _httpClient.Timeout = TimeSpan.FromSeconds(15); // Reduced timeout for faster response
    }

    public Task<bool> InitializeAsync()
    {
        _isReady = true;
        OnStatus?.Invoke("OpenAI Whisper API ready");
        return Task.FromResult(true);
    }

    public async Task ProcessAudioAsync(byte[] audioData, int length)
    {
        // Skip if less than minimum duration (prevents hallucinations on short clips)
        if (!_isReady || length < MIN_AUDIO_BYTES) return;

        // Try to acquire semaphore (non-blocking check first)
        if (_activeTaskCount >= 3)
        {
            // Too many concurrent tasks, skip this chunk to prevent backlog
            OnStatus?.Invoke($"[Skip] Too many concurrent tasks ({_activeTaskCount}/3)");
            return;
        }

        // Acquire semaphore for concurrent processing (max 3)
        await _concurrencySemaphore.WaitAsync();
        Interlocked.Increment(ref _activeTaskCount);

        try
        {
            // Convert PCM to WAV format
            var wavData = ConvertPcmToWav(audioData, length, 16000, 16, 1);

            using var content = new MultipartFormDataContent();

            // Add audio file
            var audioContent = new ByteArrayContent(wavData);
            audioContent.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");
            content.Add(audioContent, "file", "audio.wav");

            // Add model
            content.Add(new StringContent("whisper-1"), "model");

            // Add language hint
            if (!string.IsNullOrEmpty(_language) && _language != "auto")
            {
                content.Add(new StringContent(_language), "language");
            }

            // Note: Removed prompt as Whisper was outputting it as transcription

            // Add temperature for more deterministic output (0 = most deterministic)
            content.Add(new StringContent("0"), "temperature");

            // Add response format
            content.Add(new StringContent("json"), "response_format");

            var response = await _httpClient.PostAsync(WHISPER_API_URL, content);

            if (!response.IsSuccessStatusCode)
            {
                var errorBody = await response.Content.ReadAsStringAsync();
                OnError?.Invoke($"API Error: {response.StatusCode} - {errorBody}");
                return;
            }

            var responseJson = await response.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(responseJson);
            var text = doc.RootElement.GetProperty("text").GetString()?.Trim();

            // Filter out hallucinations
            if (!string.IsNullOrWhiteSpace(text) && !IsHallucination(text))
            {
                var result = new TranscriptionResult
                {
                    Id = Guid.NewGuid().ToString(),
                    Success = true,
                    Text = text,
                    Language = _language,
                    TranslatedText = "",
                    Timestamp = DateTime.Now
                };

                OnTranscriptionReceived?.Invoke(result);
            }
        }
        catch (TaskCanceledException)
        {
            OnError?.Invoke("API request timed out");
        }
        catch (Exception ex)
        {
            OnError?.Invoke($"API Error: {ex.Message}");
        }
        finally
        {
            // Release semaphore to allow next task
            Interlocked.Decrement(ref _activeTaskCount);
            _concurrencySemaphore.Release();
        }
    }

    private static byte[] ConvertPcmToWav(byte[] pcmData, int length, int sampleRate, int bitsPerSample, int channels)
    {
        using var ms = new MemoryStream();
        using var writer = new BinaryWriter(ms);

        int byteRate = sampleRate * channels * bitsPerSample / 8;
        int blockAlign = channels * bitsPerSample / 8;

        // RIFF header
        writer.Write(new[] { 'R', 'I', 'F', 'F' });
        writer.Write(36 + length); // File size - 8
        writer.Write(new[] { 'W', 'A', 'V', 'E' });

        // fmt chunk
        writer.Write(new[] { 'f', 'm', 't', ' ' });
        writer.Write(16); // Chunk size
        writer.Write((short)1); // Audio format (PCM)
        writer.Write((short)channels);
        writer.Write(sampleRate);
        writer.Write(byteRate);
        writer.Write((short)blockAlign);
        writer.Write((short)bitsPerSample);

        // data chunk
        writer.Write(new[] { 'd', 'a', 't', 'a' });
        writer.Write(length);
        writer.Write(pcmData, 0, length);

        return ms.ToArray();
    }

    /// <summary>
    /// Check if text is a known Whisper hallucination pattern
    /// </summary>
    private static bool IsHallucination(string text)
    {
        // Very short outputs (1-2 chars) are likely hallucinations
        if (text.Length <= 2) return true;

        // Check against known hallucination patterns
        foreach (var pattern in HallucinationPatterns)
        {
            if (text.Contains(pattern, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        // Single repeated word detection (e.g., "you you you", "謝謝 謝謝 謝謝")
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length > 1 && words.All(w => w.Equals(words[0], StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        // Repeated character detection (e.g., "啊啊啊啊啊")
        if (text.Length >= 3 && text.Distinct().Count() == 1)
        {
            return true;
        }

        // Very long texts with mixed scripts are likely hallucinations
        // (e.g., "我 qu这个老人 belongs to the tree...")
        if (text.Length > 50)
        {
            bool hasLatin = text.Any(c => (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z'));
            bool hasCJK = text.Any(c => c >= 0x4E00 && c <= 0x9FFF);
            if (hasLatin && hasCJK && words.Length > 10)
            {
                return true;
            }
        }

        // Too many short repetitive words (likely gibberish)
        if (words.Length > 5)
        {
            var shortWords = words.Count(w => w.Length <= 2);
            if (shortWords > words.Length * 0.6)
            {
                return true;
            }
        }

        return false;
    }

    public void Shutdown()
    {
        _isReady = false;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Shutdown();
        _httpClient.Dispose();
    }
}
