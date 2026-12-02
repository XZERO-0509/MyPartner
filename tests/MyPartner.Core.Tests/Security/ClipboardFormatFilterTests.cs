using MyPartner.Core.Security;
using Xunit;

namespace MyPartner.Core.Tests.Security;

public sealed class ClipboardFormatFilterTests
{
    [Theory]
    [InlineData(new[] { "CF_UNICODETEXT", "ExcludeClipboardContentFromMonitorProcessing" }, null, true)]
    [InlineData(new[] { "CF_UNICODETEXT", "excludeclipboardcontentfrommonitorprocessing" }, null, true)]
    [InlineData(new[] { "CF_UNICODETEXT", "Clipboard Viewer Ignore" }, null, true)]
    [InlineData(new[] { "CF_UNICODETEXT", "CanIncludeInClipboardHistory" }, 0, true)]
    [InlineData(new[] { "CF_UNICODETEXT", "CanIncludeInClipboardHistory" }, 1, false)]
    [InlineData(new[] { "CF_UNICODETEXT", "CanIncludeInClipboardHistory" }, null, false)]
    [InlineData(new[] { "CF_UNICODETEXT" }, null, false)]
    [InlineData(new[] { "CF_UNICODEXT" }, null, false)]
    [InlineData(new[] { "CF_BITMAP", "CF_DIB" }, null, false)]
    [InlineData(new[] { "CF_BITMAP", "ExcludeClipboardContentFromMonitorProcessing" }, 1, true)]
    public void ClipboardExclusionFilter_SkipsPasswordManagerPayloads(
        string[] formatNames,
        int? canIncludeFlag,
        bool expectedSkipped)
    {
        Assert.Equal(expectedSkipped, ClipboardFormatFilter.ShouldIgnore(formatNames, canIncludeFlag));
    }

    [Fact]
    public void ShouldIgnore_HandlesNullEmptyAndWhitespaceFormatArraysCleanly()
    {
        Assert.False(ClipboardFormatFilter.ShouldIgnore(null, null));
        Assert.False(ClipboardFormatFilter.ShouldIgnore([], null));
        Assert.False(ClipboardFormatFilter.ShouldIgnore(["", "  "], null));
        Assert.True(ClipboardFormatFilter.ShouldIgnore(null, 0));
        Assert.True(ClipboardFormatFilter.ShouldIgnore([], 0));
        Assert.False(ClipboardFormatFilter.ShouldIgnore([], 1));
    }
}
