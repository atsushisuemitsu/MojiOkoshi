using CommunityToolkit.Mvvm.ComponentModel;

namespace MojiOkoshi.Models;

public partial class CaptionLine : ObservableObject
{
    [ObservableProperty]
    private string _originalText = "";

    [ObservableProperty]
    private string _translatedText = "";

    [ObservableProperty]
    private string _language = "";

    [ObservableProperty]
    private DateTime _timestamp = DateTime.Now;

    [ObservableProperty]
    private bool _showOriginal = true;

    public string DisplayText => !string.IsNullOrEmpty(TranslatedText)
        ? TranslatedText
        : OriginalText;

    public bool IsTranslated => !string.IsNullOrEmpty(TranslatedText);
}
