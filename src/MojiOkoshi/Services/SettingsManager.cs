using System.IO;
using System.Text.Json;
using MojiOkoshi.Models;

namespace MojiOkoshi.Services;

public class SettingsManager
{
    private readonly string _settingsPath;
    private AppSettings _settings;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public SettingsManager()
    {
        var appDataPath = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var settingsDir = Path.Combine(appDataPath, "MojiOkoshi");
        Directory.CreateDirectory(settingsDir);
        _settingsPath = Path.Combine(settingsDir, "settings.json");
        _settings = new AppSettings();
    }

    public AppSettings Settings => _settings;

    public void Load()
    {
        try
        {
            if (File.Exists(_settingsPath))
            {
                var json = File.ReadAllText(_settingsPath);
                _settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();
            }
            else
            {
                _settings = new AppSettings();
                Save();
            }

            // Ensure log directory is set
            if (string.IsNullOrEmpty(_settings.Log.Directory))
            {
                _settings.Log.Directory = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                    "MojiOkoshi", "Logs");
            }
        }
        catch
        {
            _settings = new AppSettings();
        }
    }

    public void Save()
    {
        try
        {
            var json = JsonSerializer.Serialize(_settings, JsonOptions);
            File.WriteAllText(_settingsPath, json);
        }
        catch
        {
            // Ignore save errors
        }
    }

    public void Reset()
    {
        _settings = new AppSettings();
        Save();
    }
}
