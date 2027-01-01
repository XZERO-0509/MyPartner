using MyPartner.Host.Windows;
using Xunit;

namespace MyPartner.Host.Tests.Windows;

public sealed class KineticPosterComposerTests
{
    [Fact]
    public void Compose_EmptyOrWhitespace_ReturnsMusicNoteHero()
    {
        foreach (string? input in new[] { null, "", "   \t  " })
        {
            ComposedPoster poster = KineticPosterComposer.Compose(input, 0, uppercase: true);
            Assert.Equal(PosterTemplate.HeroMonument, poster.Template);
            Assert.Equal("♪", poster.HeroWord);
            Assert.Single(poster.Segments);
            Assert.True(poster.Segments[0].IsHero);
            Assert.Equal(0.0, poster.Segments[0].StartRatio);
            Assert.Equal(1.0, poster.Segments[0].EndRatio);
        }
    }

    [Fact]
    public void Compose_AlternatesHeroMonumentAndStackedTowerTemplates()
    {
        const string line = "I'll be with you from dusk 'til dawn";

        ComposedPoster even = KineticPosterComposer.Compose(line, lineIndex: 0, uppercase: true);
        Assert.Equal(PosterTemplate.HeroMonument, even.Template);
        Assert.Equal("DAWN", even.HeroWord);
        Assert.True(even.Segments[^1].IsHero);
        Assert.Equal("DAWN", even.Segments[^1].Text);

        ComposedPoster odd = KineticPosterComposer.Compose(line, lineIndex: 1, uppercase: true);
        Assert.Equal(PosterTemplate.StackedTower, odd.Template);
        Assert.Equal("DAWN", odd.HeroWord);
        Assert.True(odd.Segments.Count >= 3);
        Assert.Contains(odd.Segments, s => s.IsSecondaryCase);
    }

    [Fact]
    public void Compose_ShortLineAlwaysUsesHeroMonumentAndRespectsCaseFlag()
    {
        ComposedPoster upper = KineticPosterComposer.Compose("Feel the night", lineIndex: 1, uppercase: true);
        Assert.Equal(PosterTemplate.HeroMonument, upper.Template);
        Assert.Equal("NIGHT", upper.HeroWord);
        Assert.Equal("FEEL THE", upper.Segments[0].Text);

        ComposedPoster preserved = KineticPosterComposer.Compose("Feel the Night", lineIndex: 1, uppercase: false);
        Assert.Equal(PosterTemplate.HeroMonument, preserved.Template);
        Assert.Equal("Night", preserved.HeroWord);
        Assert.Equal("Feel the", preserved.Segments[0].Text);
    }

    [Fact]
    public void Compose_VeryShortLastWordSelectsLongestAnchorWordAsHero()
    {
        ComposedPoster poster = KineticPosterComposer.Compose("Remember forever us", lineIndex: 0, uppercase: true);
        Assert.Equal(PosterTemplate.HeroMonument, poster.Template);
        Assert.Equal("REMEMBER", poster.HeroWord);
        Assert.Equal("REMEMBER", poster.Segments[^1].Text);
    }

    [Fact]
    public void Compose_ProducesMonotonicTimingRatiosSpanningZeroToOne()
    {
        ComposedPoster poster = KineticPosterComposer.Compose("I'll be with you from dusk 'til dawn", lineIndex: 1, uppercase: true);
        Assert.Equal(0.0, poster.Segments[0].StartRatio, precision: 6);
        Assert.Equal(1.0, poster.Segments[^1].EndRatio, precision: 6);

        for (int i = 0; i < poster.Segments.Count; i++)
        {
            PosterSegment seg = poster.Segments[i];
            Assert.True(seg.StartRatio >= 0.0 && seg.StartRatio < seg.EndRatio && seg.EndRatio <= 1.0);
            if (i > 0)
            {
                Assert.Equal(poster.Segments[i - 1].EndRatio, seg.StartRatio, precision: 6);
            }
        }
    }
}
