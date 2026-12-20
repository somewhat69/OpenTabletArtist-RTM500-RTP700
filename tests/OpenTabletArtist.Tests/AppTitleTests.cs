using OpenTabletArtist.Domain;
using Xunit;

namespace OpenTabletArtist.Tests;

public class AppTitleTests
{
    [Fact]
    public void ReleaseTitle_IncludesForkParenthetical()
    {
        Assert.Equal("OpenTabletArtist (RTM500-RTP700)", AppTitle.For(devBuild: false));
    }

    [Fact]
    public void DevTitle_IncludesForkAndDevTag()
    {
        Assert.Equal("OpenTabletArtist (RTM500-RTP700, dev)", AppTitle.For(devBuild: true));
    }
}
