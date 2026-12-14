using ReunionLiterary.Core.Build;

namespace ReunionLiterary.Core.Tests.Access;

/// <summary>F-05.3: the release channel comes from the build's version.</summary>
public class ReleaseChannelTests
{
    [Theory]
    [InlineData("1.4.0", ReleaseChannel.Stable)]
    [InlineData("1.4.0+abc123", ReleaseChannel.Stable)]
    [InlineData("1.4.0-beta.2", ReleaseChannel.Beta)]
    [InlineData("2.0.0-rc.1+sha", ReleaseChannel.Beta)]
    [InlineData("1.4.0-dev", ReleaseChannel.Dev)]
    [InlineData("0.0.0", ReleaseChannel.Dev)]
    [InlineData("1.0.0.0", ReleaseChannel.Stable)]
    [InlineData("", ReleaseChannel.Dev)]
    [InlineData(null, ReleaseChannel.Dev)]
    public void The_channel_follows_the_version_F_05_3(string? version, ReleaseChannel expected) =>
        Assert.Equal(expected, ReleaseChannels.FromVersion(version));

    [Fact]
    public void A_debug_build_is_Dev_whatever_its_version_F_05_3() =>
        Assert.Equal(ReleaseChannel.Dev, ReleaseChannels.FromVersion("1.4.0", isDebugBuild: true));

    [Theory]
    [InlineData(ReleaseChannel.Stable, false)]
    [InlineData(ReleaseChannel.Beta, true)]
    [InlineData(ReleaseChannel.Dev, true)]
    public void Only_non_stable_builds_open_protected_universes_read_only_F_05_5(ReleaseChannel channel, bool readOnly) =>
        Assert.Equal(readOnly, ReleaseChannels.OpensProtectedReadOnly(channel));
}
