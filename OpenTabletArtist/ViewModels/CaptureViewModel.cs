using OpenTabletArtist.Services;

namespace OpenTabletArtist.ViewModels;

/// <summary>
/// ViewModel for the top-level Settings › Capture tab, surfacing page capture controls without
/// burying them inside Settings › Dev › Screenshots.
/// </summary>
public sealed class CaptureViewModel
{
    public DeveloperSettings Settings { get; } = DeveloperSettings.Instance;
}
