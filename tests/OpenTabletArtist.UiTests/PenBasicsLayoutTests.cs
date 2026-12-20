using System;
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
/// The pen basics page's movement/pressing column and single-location controls:
/// position smoothing lives on the Smoothing tab only (not duplicated on Basics), and Pen output lives on Tablet › About only.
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

    [AvaloniaFact]
    public void PositionSmoothing_LivesOnlyInSmoothingTab_NotDuplicatedOnBasics()
    {
        var (window, view) = Page();
        Assert.DoesNotContain(
            view.GetVisualDescendants().OfType<LabeledSlider>().Where(s => s.IsEffectivelyVisible),
            s => string.Equals(s.Label, "Position smoothing", StringComparison.Ordinal));
        Assert.DoesNotContain(
            view.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible),
            t => t.Classes.Contains("section") && t.Text == "Pen output");

        view.FindControl<RadioButton>("SmoothingTab")!.IsChecked = true;
        Dispatcher.UIThread.RunJobs();
        Assert.Contains(
            view.GetVisualDescendants().OfType<LabeledSlider>().Where(s => s.IsEffectivelyVisible),
            s => string.Equals(s.Label, "Smoothing", StringComparison.Ordinal));
        window.Close();
    }

    [AvaloniaFact]
    public void Pressing_SharesTheMovementColumn_UnderMovement()
    {
        var (window, view) = Page();
        var order = view.GetVisualDescendants().ToList();
        int movement = order.IndexOf(Heading(view, "Movement"));
        int pressing = order.IndexOf(Heading(view, "Pressing"));

        Assert.True(movement >= 0 && pressing >= 0);
        Assert.True(movement < pressing, "pressing should follow movement");

        var column = Heading(view, "Movement").GetVisualAncestors().OfType<StackPanel>().First();
        Assert.Contains(Heading(view, "Pressing"), column.GetVisualDescendants());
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
