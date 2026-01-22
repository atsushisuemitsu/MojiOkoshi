using System.Windows;
using System.Windows.Interop;
using MojiOkoshi.Services;
using MojiOkoshi.ViewModels;

namespace MojiOkoshi.Views;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;
    private readonly HotkeyManager _hotkeyManager;
    private OverlayWindow? _overlayWindow;

    public MainWindow()
    {
        InitializeComponent();

        _viewModel = (MainViewModel)DataContext;
        _hotkeyManager = new HotkeyManager();

        Loaded += MainWindow_Loaded;

        // Auto-scroll log
        _viewModel.LogMessages.CollectionChanged += (s, e) =>
        {
            if (LogListBox.Items.Count > 0)
            {
                LogListBox.ScrollIntoView(LogListBox.Items[^1]);
            }
        };

        // Forward transcriptions to overlay
        _viewModel.OnTranscriptionReceived += result =>
        {
            _overlayWindow?.AddCaption(result);
        };
    }

    private void ApiKeyBox_PasswordChanged(object sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel vm)
        {
            vm.OpenAiApiKey = ApiKeyBox.Password;
        }
    }

    private void DeepLApiKeyBox_PasswordChanged(object sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel vm)
        {
            vm.DeepLApiKey = DeepLApiKeyBox.Password;
        }
    }

    private void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        // Load saved API keys into PasswordBoxes
        if (!string.IsNullOrEmpty(_viewModel.OpenAiApiKey))
        {
            ApiKeyBox.Password = _viewModel.OpenAiApiKey;
        }
        if (!string.IsNullOrEmpty(_viewModel.DeepLApiKey))
        {
            DeepLApiKeyBox.Password = _viewModel.DeepLApiKey;
        }

        // Initialize hotkey manager
        _hotkeyManager.Initialize(this);
        _hotkeyManager.OnError += msg => MessageBox.Show(msg, "Hotkey Error", MessageBoxButton.OK, MessageBoxImage.Warning);

        // Register hotkeys
        _hotkeyManager.RegisterHotkey("Ctrl+Alt+S", () => Dispatcher.Invoke(() =>
        {
            if (_viewModel.IsRunning)
                _viewModel.StopCommand.Execute(null);
            else
                _viewModel.StartCommand.Execute(null);
        }));

        _hotkeyManager.RegisterHotkey("Ctrl+Alt+P", () => Dispatcher.Invoke(() =>
        {
            _viewModel.TogglePauseCommand.Execute(null);
        }));

        _hotkeyManager.RegisterHotkey("Ctrl+Alt+C", () => Dispatcher.Invoke(() =>
        {
            _viewModel.ClearCommand.Execute(null);
            _overlayWindow?.Clear();
        }));

        _hotkeyManager.RegisterHotkey("Ctrl+Alt+M", () => Dispatcher.Invoke(() =>
        {
            _viewModel.ToggleDisplayModeCommand.Execute(null);
            _overlayWindow?.UpdateDisplayMode(_viewModel.DisplayMode);
        }));

        _hotkeyManager.RegisterHotkey("Ctrl+Alt+L", () => Dispatcher.Invoke(() =>
        {
            _viewModel.SaveLogCommand.Execute(null);
        }));

        // Create overlay window
        _overlayWindow = new OverlayWindow();
        _overlayWindow.Show();
    }

    private void Window_Closing(object sender, System.ComponentModel.CancelEventArgs e)
    {
        _hotkeyManager.Dispose();
        _overlayWindow?.Close();
        _viewModel.Dispose();
    }
}
