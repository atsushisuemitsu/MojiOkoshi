using System.Collections.ObjectModel;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using MojiOkoshi.Models;

namespace MojiOkoshi.ViewModels;

public partial class OverlayViewModel : ObservableObject
{
    [ObservableProperty]
    private string _fontFamily = "Yu Gothic UI";

    [ObservableProperty]
    private int _fontSize = 24;

    [ObservableProperty]
    private Brush _foregroundColor = Brushes.White;

    [ObservableProperty]
    private Brush _backgroundColor = Brushes.Black;

    [ObservableProperty]
    private double _backgroundOpacity = 0.7;

    [ObservableProperty]
    private DisplayMode _displayMode = DisplayMode.Both;

    public ObservableCollection<CaptionLine> CaptionLines { get; } = new();

    public void AddCaption(TranscriptionResult result)
    {
        var caption = new CaptionLine
        {
            OriginalText = result.Text,
            TranslatedText = result.TranslatedText,
            Language = result.Language,
            Timestamp = result.Timestamp,
            ShowOriginal = DisplayMode == DisplayMode.Both || DisplayMode == DisplayMode.OriginalOnly
        };

        CaptionLines.Add(caption);
    }

    public void Clear()
    {
        CaptionLines.Clear();
    }

    public void UpdateDisplayMode(DisplayMode mode)
    {
        DisplayMode = mode;
        foreach (var line in CaptionLines)
        {
            line.ShowOriginal = mode == DisplayMode.Both || mode == DisplayMode.OriginalOnly;
        }
    }

    public void ApplySettings(DisplaySettings settings)
    {
        FontFamily = settings.FontFamily;
        FontSize = settings.FontSize;
        BackgroundOpacity = settings.BackgroundOpacity;

        try
        {
            ForegroundColor = new SolidColorBrush((Color)ColorConverter.ConvertFromString(settings.ForegroundColor));
            BackgroundColor = new SolidColorBrush((Color)ColorConverter.ConvertFromString(settings.BackgroundColor));
        }
        catch
        {
            ForegroundColor = Brushes.White;
            BackgroundColor = Brushes.Black;
        }

        DisplayMode = settings.Mode;
    }

    public void TrimLines(int maxLines)
    {
        while (CaptionLines.Count > maxLines)
        {
            CaptionLines.RemoveAt(0);
        }
    }
}
