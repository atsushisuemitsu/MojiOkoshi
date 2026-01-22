using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace MojiOkoshi.Services;

public class DeepLTranslationService : IDisposable
{
    private readonly HttpClient _httpClient;
    private readonly string _apiKey;
    private readonly bool _isFreeApi;
    private bool _disposed;

    // DeepL API endpoints
    private const string FREE_API_URL = "https://api-free.deepl.com/v2/translate";
    private const string PRO_API_URL = "https://api.deepl.com/v2/translate";

    public event Action<string>? OnError;

    public DeepLTranslationService(string apiKey)
    {
        _apiKey = apiKey;
        // Free API keys end with ":fx"
        _isFreeApi = apiKey.EndsWith(":fx");

        _httpClient = new HttpClient();
        _httpClient.DefaultRequestHeaders.Add("Authorization", $"DeepL-Auth-Key {apiKey}");
        _httpClient.Timeout = TimeSpan.FromSeconds(10);
    }

    public async Task<string?> TranslateAsync(string text, string sourceLang, string targetLang)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;

        try
        {
            var apiUrl = _isFreeApi ? FREE_API_URL : PRO_API_URL;

            var requestBody = new Dictionary<string, string>
            {
                { "text", text },
                { "target_lang", targetLang.ToUpper() }
            };

            // Add source language if specified (not auto)
            if (!string.IsNullOrEmpty(sourceLang) && sourceLang != "auto")
            {
                requestBody["source_lang"] = sourceLang.ToUpper();
            }

            var content = new FormUrlEncodedContent(requestBody);
            var response = await _httpClient.PostAsync(apiUrl, content);

            if (!response.IsSuccessStatusCode)
            {
                var errorBody = await response.Content.ReadAsStringAsync();
                OnError?.Invoke($"DeepL API Error: {response.StatusCode} - {errorBody}");
                return null;
            }

            var responseJson = await response.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(responseJson);

            var translations = doc.RootElement.GetProperty("translations");
            if (translations.GetArrayLength() > 0)
            {
                return translations[0].GetProperty("text").GetString();
            }

            return null;
        }
        catch (TaskCanceledException)
        {
            OnError?.Invoke("DeepL translation timed out");
            return null;
        }
        catch (Exception ex)
        {
            OnError?.Invoke($"DeepL Error: {ex.Message}");
            return null;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _httpClient.Dispose();
    }
}
