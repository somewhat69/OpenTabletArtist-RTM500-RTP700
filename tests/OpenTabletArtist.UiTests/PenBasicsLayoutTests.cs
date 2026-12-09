using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpenTabletArtist.Controls;
using OpenTabletArtist.Views;

namespace OpenTabletArtist.UiTests;

/// <summary>
/// The pen basics page's third column: movement, with position smoothing directly under its choice, then
/// pressing. Position smoothing steadies where the pen lands on screen, so it belongs with movement; it
/// used to sit last in the column, under pressing, which put it with the wrong setting.
/// </summary>
public class PenBasicsLayoutTests
{
    private static (Window Window, PenDetailView View) Page()
    {
        var view = new PenDetailView();
        var window = new Window { Content = view, Width = 1400, Height = 900 };
        window.Show();
        window.Measure(new Size(1400, 900));
        window.Arrange(new Rect(0, 0, 1400, 900));
        Dispatcher.UIThread.RunJobs();
        return (window, view);
    }

    private static TextBlock Heading(PenDetailView v, string text) =>
        v.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == text && t.Classes.Contains("section"));

    private static LabeledSlider PositionSmoothing(PenDetailView v) =>
        v.GetVisualDescendants().OfType<LabeledSlider>().Single(s => s.Label == "Position smoothing");

    [AvaloniaFact]
    public void PositionSmoothing_IsInTheMovementColumn_BetweenMovementAndPressing()
    {
        var (window, view) = Page();
        var order = view.GetVisualDescendants().ToList();
        int movement = order.IndexOf(Heading(view, "Movement"));
        int slider = order.IndexOf(PositionSmoothing(view));
        int pressing = order.IndexOf(Heading(view, "Pressing"));

        Assert.True(movement >= 0 && slider >= 0 && pressing >= 0);
        Assert.True(movement < slider, "position smoothing should come after the movement heading");
        Assert.True(slider < pressing, "position smoothing should come before the pressing section, not under it");
        window.Close();
    }

    [AvaloniaFact]
    public void PositionSmoothing_SharesTheMovementColumn()
    {
        var (window, view) = Page();
        var column = Heading(view, "Movement").GetVisualAncestors().OfType<StackPanel>().First();
        Assert.Contains(PositionSmoothing(view), column.GetVisualDescendants());
        Assert.Contains(Heading(view, "Pressing"), column.GetVisualDescendants());
        window.Close();
    }

    // The slider's tick marks sit just above the pressing heading, so the heading needs its own gap.
    [AvaloniaFact]
    public void ThereIsRoomBetweenThePositionSliderAndThePressingHeading()
    {
        var (window, view) = Page();
        var slider = PositionSmoothing(view);
        var heading = Heading(view, "Pressing");
        var sliderBottom = slider.TranslatePoint(new Point(0, slider.Bounds.Height), view)!.Value.Y;
        var headingTop = heading.TranslatePoint(new Point(0, 0), view)!.Value.Y;

        Assert.True(headingTop - sliderBottom >= 16, $"only {headingTop - sliderBottom}px between them");
        window.Close();
    }

    [AvaloniaFact]
    public void PressingSection_ExplainsWinTabAppSwitchForWindowsInk()
    {
        var (window, view) = Page();
        var order = view.GetVisualDescendants().ToList();
        int pressing = order.IndexOf(Heading(view, "Pressing"));
        var hint = view.GetVisualDescendants()
            .OfType<TextBlock>()
            .Single(t => t.Text is { } s && s.Contains("Krita", StringComparison.Ordinal) && s.Contains("WinTab", StringComparison.Ordinal));

        Assert.True(order.IndexOf(hint) > pressing, "WinTab/Krita hint should appear under the Pressing heading");
        window.Close();

        foreach (UserControl driverView in new UserControl[] { new WindowsInkView(), new VMultiView() })
        {
            var driverWindow = HarnessTests.Show(driverView);
            Assert.Contains(
                driverView.GetVisualDescendants().OfType<TextBlock>(),
                t => t.Text is { } s && s.Contains("Krita", StringComparison.Ordinal) && s.Contains("WinTab", StringComparison.Ordinal));
            driverWindow.Close();
        }
    }
}
