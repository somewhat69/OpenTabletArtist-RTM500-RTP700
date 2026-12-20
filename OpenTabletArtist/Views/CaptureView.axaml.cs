using Avalonia.Controls;
using Avalonia.Interactivity;

namespace OpenTabletArtist.Views;

public partial class CaptureView : UserControl
{
    public CaptureView() => InitializeComponent();

    private async void OnScreenshotAllPages(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this) is not MainWindow window) return;
        ScreenshotStatus.IsVisible = true;
        ScreenshotStatus.Text = "Capturing all pages…";
        try
        {
            var (count, dir) = await window.CaptureAllPagesAsync();
            ScreenshotStatus.Text = $"Saved {count} screenshot(s) to {dir}";
        }
        catch (System.Exception ex)
        {
            ScreenshotStatus.Text = $"Failed: {ex.Message}";
        }
    }
}
