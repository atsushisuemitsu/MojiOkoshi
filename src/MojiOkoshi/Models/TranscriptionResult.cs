namespace MojiOkoshi.Models;

public class TranscriptionResult
{
    public string Id { get; set; } = "";
    public bool Success { get; set; }
    public string Text { get; set; } = "";
    public string Language { get; set; } = "";
    public string TranslatedText { get; set; } = "";
    public float Confidence { get; set; }
    public int ElapsedMs { get; set; }
    public DateTime Timestamp { get; set; } = DateTime.Now;

    public bool IsJapanese => Language == "ja" || Language == "japanese";
    public bool IsChinese => Language == "zh" || Language == "chinese";

    public string DisplayText => IsChinese && !string.IsNullOrEmpty(TranslatedText)
        ? TranslatedText
        : Text;
}

public enum DetectedLanguage
{
    Japanese,
    ChineseSimplified,
    ChineseTraditional,
    English,
    Unknown
}
