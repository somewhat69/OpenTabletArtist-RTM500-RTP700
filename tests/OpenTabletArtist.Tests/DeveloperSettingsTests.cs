using OpenTabletArtist;
using OpenTabletArtist.Services;
using Xunit;

namespace OpenTabletArtist.Tests;

public class DeveloperSettingsTests
{
    [Fact]
    public void ShowDiagnosticsTab_IsATabVisibilityToggle_NotAHealthFlag()
    {
        // Like the Filters / JSON tab toggles it changes what is shown, never the health catalog — so
        // flipping it must not make the health service re-evaluate.
        Assert.False(DeveloperSettings.AffectsHealth(nameof(DeveloperSettings.ShowDiagnosticsTab)));
        Assert.False(DeveloperSettings.AffectsHealth(nameof(DeveloperSettings.CaptureSaveToFile)));
        Assert.False(DeveloperSettings.AffectsHealth(nameof(DeveloperSettings.CaptureCopyToClipboard)));
        Assert.True(DeveloperSettings.AffectsHealth(nameof(DeveloperSettings.ForceDriverConflict)));
    }

    [Fact]
    public void CaptureSettings_PersistAndRestoreDefaults()
    {
        var ds = DeveloperSettings.Instance;
        var wasSave = ds.CaptureSaveToFile;
        var wasCopy = ds.CaptureCopyToClipboard;
        try
        {
            ds.CaptureSaveToFile = false;
            ds.CaptureCopyToClipboard = true;
            Assert.Equal("false", AppSettings.Get("developer.captureSaveToFile"));
            Assert.Equal("true", AppSettings.Get("developer.captureCopyToClipboard"));
        }
        finally
        {
            ds.CaptureSaveToFile = wasSave;
            ds.CaptureCopyToClipboard = wasCopy;
        }
    }

    [Fact]
    public void FlashOutcome_ReflectsRequestedAndActualActions()
    {
        Assert.Equal((false, "Off"), MainWindow.FlashOutcome(false, false, new CaptureResult(0, false)));
        Assert.Equal((true, "Saved"), MainWindow.FlashOutcome(true, false, new CaptureResult(1, false)));
        Assert.Equal((true, "Copied"), MainWindow.FlashOutcome(false, true, new CaptureResult(0, true)));
        Assert.Equal((true, "Saved & copied"), MainWindow.FlashOutcome(true, true, new CaptureResult(1, true)));
        Assert.Equal((false, "Failed"), MainWindow.FlashOutcome(false, true, new CaptureResult(0, false)));
    }
}
