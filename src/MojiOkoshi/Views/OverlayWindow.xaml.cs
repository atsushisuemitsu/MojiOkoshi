using System.Windows;
using System.Windows.Input;
using MojiOkoshi.Models;
using MojiOkoshi.ViewModels;

namespace MojiOkoshi.Views;

public partial class OverlayWindow : Window
{
    private readonly OverlayViewModel _viewModel;
    private const int MaxLines = 6;

    public OverlayWindow()
    {
        InitializeComponent();
        _viewModel = (OverlayViewModel)DataContext;

        // Auto-scroll when new captions are added
        _viewModel.CaptionLines.CollectionChanged += (s, e) =>
        {
            CaptionScrollViewer.ScrollToEnd();
        };
    }

    public void AddCaption(TranscriptionResult result)
    {
        Dispatcher.Invoke(() =>
        {
            _viewModel.AddCaption(result);
            _viewModel.TrimLines(MaxLines);
        });
    }

    public void Clear()
    {
        Dispatcher.Invoke(() =>
        {
            _viewModel.Clear();
        });
    }

    public void UpdateDisplayMode(DisplayMode mode)
    {
        Dispatcher.Invoke(() =>
        {
            _viewModel.UpdateDisplayMode(mode);
        });
    }

    private void Grid_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 1)
        {
            DragMove();
        }
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        Hide();
    }
}
