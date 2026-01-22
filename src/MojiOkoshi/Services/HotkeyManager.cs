using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;

namespace MojiOkoshi.Services;

public class HotkeyManager : IDisposable
{
    private const int WM_HOTKEY = 0x0312;

    private IntPtr _windowHandle;
    private HwndSource? _source;
    private readonly Dictionary<int, Action> _hotkeyActions = new();
    private int _hotkeyIdCounter;
    private bool _disposed;

    [DllImport("user32.dll")]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    private const uint MOD_ALT = 0x0001;
    private const uint MOD_CONTROL = 0x0002;
    private const uint MOD_SHIFT = 0x0004;
    private const uint MOD_NOREPEAT = 0x4000;

    public event Action<string>? OnError;

    public void Initialize(Window window)
    {
        _windowHandle = new WindowInteropHelper(window).Handle;
        _source = HwndSource.FromHwnd(_windowHandle);
        _source?.AddHook(WndProc);
    }

    public bool RegisterHotkey(string hotkeyString, Action callback)
    {
        if (_windowHandle == IntPtr.Zero) return false;

        try
        {
            var (modifiers, key) = ParseHotkeyString(hotkeyString);
            int id = ++_hotkeyIdCounter;

            uint mod = ConvertModifiers(modifiers) | MOD_NOREPEAT;
            uint vk = (uint)KeyInterop.VirtualKeyFromKey(key);

            if (RegisterHotKey(_windowHandle, id, mod, vk))
            {
                _hotkeyActions[id] = callback;
                return true;
            }
            else
            {
                OnError?.Invoke($"Failed to register hotkey: {hotkeyString}");
                return false;
            }
        }
        catch (Exception ex)
        {
            OnError?.Invoke($"Hotkey parse error: {ex.Message}");
            return false;
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_HOTKEY)
        {
            int hotkeyId = wParam.ToInt32();
            if (_hotkeyActions.TryGetValue(hotkeyId, out var action))
            {
                action?.Invoke();
                handled = true;
            }
        }
        return IntPtr.Zero;
    }

    private static (ModifierKeys modifiers, Key key) ParseHotkeyString(string hotkeyString)
    {
        var modifiers = ModifierKeys.None;
        var parts = hotkeyString.Split('+');
        Key key = Key.None;

        foreach (var part in parts)
        {
            var trimmed = part.Trim().ToLower();
            switch (trimmed)
            {
                case "ctrl":
                case "control":
                    modifiers |= ModifierKeys.Control;
                    break;
                case "alt":
                    modifiers |= ModifierKeys.Alt;
                    break;
                case "shift":
                    modifiers |= ModifierKeys.Shift;
                    break;
                default:
                    key = (Key)Enum.Parse(typeof(Key), part.Trim(), true);
                    break;
            }
        }

        return (modifiers, key);
    }

    private static uint ConvertModifiers(ModifierKeys modifiers)
    {
        uint result = 0;
        if (modifiers.HasFlag(ModifierKeys.Alt)) result |= MOD_ALT;
        if (modifiers.HasFlag(ModifierKeys.Control)) result |= MOD_CONTROL;
        if (modifiers.HasFlag(ModifierKeys.Shift)) result |= MOD_SHIFT;
        return result;
    }

    public void UnregisterAll()
    {
        foreach (var id in _hotkeyActions.Keys)
        {
            UnregisterHotKey(_windowHandle, id);
        }
        _hotkeyActions.Clear();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        UnregisterAll();
        _source?.RemoveHook(WndProc);
    }
}
