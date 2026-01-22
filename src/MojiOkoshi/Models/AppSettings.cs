namespace MojiOkoshi.Models;

public class AppSettings
{
    public string Version { get; set; } = "2.0";
    public AudioSettings Audio { get; set; } = new();
    public AsrSettings Asr { get; set; } = new();
    public ApiSettings Api { get; set; } = new();
    public DisplaySettings Display { get; set; } = new();
    public HotkeySettings Hotkeys { get; set; } = new();
    public LogSettings Log { get; set; } = new();
}

public class ApiSettings
{
    public string OpenAiApiKey { get; set; } = "";
    public string DeepLApiKey { get; set; } = "";
    public bool UseApi { get; set; } = true;
    public bool EnableTranslation { get; set; } = false;
    public string TargetLanguage { get; set; } = "JA";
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
    public string Model { get; set; } = "small";
    public string Device { get; set; } = "cpu";
    public string Language { get; set; } = "auto";
    public string VadSensitivity { get; set; } = "normal";
    public double MaxSegmentLength { get; set; } = 4.0;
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
    public int WindowWidth { get; set; } = 800;
    public double PositionX { get; set; } = 100;
    public double PositionY { get; set; } = 800;
}

public class HotkeySettings
{
    public string StartStop { get; set; } = "Ctrl+Alt+S";
    public string Pause { get; set; } = "Ctrl+Alt+P";
    public string Clear { get; set; } = "Ctrl+Alt+C";
    public string ToggleMode { get; set; } = "Ctrl+Alt+M";
    public string SaveLog { get; set; } = "Ctrl+Alt+L";
}

public class LogSettings
{
    public bool AutoSave { get; set; } = true;
    public string Directory { get; set; } = "";
    public List<string> Formats { get; set; } = new() { "txt", "srt" };
}

public enum DisplayMode
{
    TranslationOnly,
    Both,
    OriginalOnly
}
