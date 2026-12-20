namespace OpenTabletArtist.Domain;

/// <summary>
/// The main window's title. Carries the fork tag in parentheses so tweaked builds are never mistaken
/// for upstream OpenTabletArtist, and appends ", dev" for local Debug builds.
/// </summary>
public static class AppTitle
{
    public const string Name = "OpenTabletArtist";
    public const string ForkTag = "RTM500-RTP700";

    public static bool IsDevBuild =>
#if DEBUG
        true;
#else
        false;
#endif

    public static string Display => For(IsDevBuild);

    public static string For(bool devBuild) =>
        devBuild ? $"{Name} ({ForkTag}, dev)" : $"{Name} ({ForkTag})";
}
