using System.IO;
using System.Text;
using MojiOkoshi.Models;

namespace MojiOkoshi.Services;

public class LogService
{
    private readonly List<LogEntry> _entries = new();
    private DateTime _sessionStart;
    private string _logDirectory;
    private string? _realtimeLogPath;
    private readonly object _logLock = new();

    public LogService(string logDirectory)
    {
        _logDirectory = logDirectory;
        _sessionStart = DateTime.Now;
    }

    public void StartSession()
    {
        _entries.Clear();
        _sessionStart = DateTime.Now;

        // Create real-time log file
        Directory.CreateDirectory(_logDirectory);
        var baseName = $"MojiOkoshi_{_sessionStart:yyyyMMdd_HHmmss}_realtime.txt";
        _realtimeLogPath = Path.Combine(_logDirectory, baseName);

        // Write header
        var header = $"================================================================================\r\n" +
                     $"MojiOkoshi Real-time Log\r\n" +
                     $"Session Start: {_sessionStart:yyyy-MM-dd HH:mm:ss}\r\n" +
                     $"================================================================================\r\n\r\n";
        File.WriteAllText(_realtimeLogPath, header, Encoding.UTF8);
    }

    public void AddEntry(TranscriptionResult result)
    {
        var entry = new LogEntry
        {
            Timestamp = result.Timestamp,
            Language = result.Language,
            OriginalText = result.Text,
            TranslatedText = result.TranslatedText
        };
        _entries.Add(entry);

        // Write to real-time log file immediately
        WriteRealtimeEntry(entry);
    }

    private void WriteRealtimeEntry(LogEntry entry)
    {
        if (string.IsNullOrEmpty(_realtimeLogPath)) return;

        try
        {
            lock (_logLock)
            {
                var langTag = GetLanguageTag(entry.Language);
                var line = $"[{entry.Timestamp:HH:mm:ss}] [{langTag}] {entry.OriginalText}\r\n";

                if (!string.IsNullOrEmpty(entry.TranslatedText))
                {
                    line += $"[{entry.Timestamp:HH:mm:ss}] [JA] {entry.TranslatedText}\r\n";
                }
                line += "\r\n";

                File.AppendAllText(_realtimeLogPath, line, Encoding.UTF8);
            }
        }
        catch
        {
            // Ignore write errors to not interrupt transcription
        }
    }

    public void SaveLog(IEnumerable<string> formats)
    {
        if (_entries.Count == 0) return;

        Directory.CreateDirectory(_logDirectory);
        var baseName = $"MojiOkoshi_{_sessionStart:yyyyMMdd_HHmmss}";

        foreach (var format in formats)
        {
            var path = Path.Combine(_logDirectory, $"{baseName}.{format.ToLower()}");

            switch (format.ToLower())
            {
                case "txt":
                    SaveAsTxt(path);
                    break;
                case "srt":
                    SaveAsSrt(path);
                    break;
                case "vtt":
                    SaveAsVtt(path);
                    break;
            }
        }
    }

    public string SaveLogNow(IEnumerable<string> formats)
    {
        SaveLog(formats);
        var baseName = $"MojiOkoshi_{_sessionStart:yyyyMMdd_HHmmss}";
        return Path.Combine(_logDirectory, baseName);
    }

    private void SaveAsTxt(string path)
    {
        var sb = new StringBuilder();
        sb.AppendLine("=".PadLeft(80, '='));
        sb.AppendLine("MojiOkoshi Log");
        sb.AppendLine($"Session Start: {_sessionStart:yyyy-MM-dd HH:mm:ss}");
        sb.AppendLine($"Session End:   {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        sb.AppendLine("=".PadLeft(80, '='));
        sb.AppendLine();

        foreach (var entry in _entries)
        {
            var langTag = GetLanguageTag(entry.Language);
            sb.AppendLine($"[{entry.Timestamp:HH:mm:ss}] [{langTag}] {entry.OriginalText}");

            if (!string.IsNullOrEmpty(entry.TranslatedText))
            {
                sb.AppendLine($"[{entry.Timestamp:HH:mm:ss}] [JA] {entry.TranslatedText}");
            }
            sb.AppendLine();
        }

        sb.AppendLine("=".PadLeft(80, '='));
        sb.AppendLine($"Total entries: {_entries.Count}");
        sb.AppendLine("=".PadLeft(80, '='));

        File.WriteAllText(path, sb.ToString(), Encoding.UTF8);
    }

    private void SaveAsSrt(string path)
    {
        var sb = new StringBuilder();
        int index = 1;

        for (int i = 0; i < _entries.Count; i++)
        {
            var entry = _entries[i];
            var startTime = entry.Timestamp - _sessionStart;
            var endTime = i + 1 < _entries.Count
                ? _entries[i + 1].Timestamp - _sessionStart
                : startTime + TimeSpan.FromSeconds(3);

            sb.AppendLine(index.ToString());
            sb.AppendLine($"{FormatSrtTime(startTime)} --> {FormatSrtTime(endTime)}");
            sb.AppendLine(entry.OriginalText);
            if (!string.IsNullOrEmpty(entry.TranslatedText))
            {
                sb.AppendLine(entry.TranslatedText);
            }
            sb.AppendLine();

            index++;
        }

        File.WriteAllText(path, sb.ToString(), Encoding.UTF8);
    }

    private void SaveAsVtt(string path)
    {
        var sb = new StringBuilder();
        sb.AppendLine("WEBVTT");
        sb.AppendLine();

        for (int i = 0; i < _entries.Count; i++)
        {
            var entry = _entries[i];
            var startTime = entry.Timestamp - _sessionStart;
            var endTime = i + 1 < _entries.Count
                ? _entries[i + 1].Timestamp - _sessionStart
                : startTime + TimeSpan.FromSeconds(3);

            sb.AppendLine($"{FormatVttTime(startTime)} --> {FormatVttTime(endTime)}");
            sb.AppendLine(entry.OriginalText);
            if (!string.IsNullOrEmpty(entry.TranslatedText))
            {
                sb.AppendLine(entry.TranslatedText);
            }
            sb.AppendLine();
        }

        File.WriteAllText(path, sb.ToString(), Encoding.UTF8);
    }

    private static string FormatSrtTime(TimeSpan ts)
    {
        return $"{(int)ts.TotalHours:D2}:{ts.Minutes:D2}:{ts.Seconds:D2},{ts.Milliseconds:D3}";
    }

    private static string FormatVttTime(TimeSpan ts)
    {
        return $"{(int)ts.TotalHours:D2}:{ts.Minutes:D2}:{ts.Seconds:D2}.{ts.Milliseconds:D3}";
    }

    private static string GetLanguageTag(string language)
    {
        return language switch
        {
            "ja" or "japanese" => "JA",
            "zh" or "chinese" => "ZH",
            "en" or "english" => "EN",
            _ => language.ToUpper()
        };
    }

    public int EntryCount => _entries.Count;
}

public class LogEntry
{
    public DateTime Timestamp { get; set; }
    public string Language { get; set; } = "";
    public string OriginalText { get; set; } = "";
    public string TranslatedText { get; set; } = "";
}
