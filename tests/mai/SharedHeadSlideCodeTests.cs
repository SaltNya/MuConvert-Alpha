using MuConvert.mai;
using MuConvert.utils;

namespace MuConvert.Tests.mai;

public class SharedHeadSlideCodeTests
{
    private static MaiChart Parse(string note)
    {
        var (chart, alerts) = new SimaiParser { StrictLevel = SimaiParser.StrictLevelEnum.Strict }
            .Parse("(120){4}" + note + ",E");
        Assert.DoesNotContain(alerts, a => a.Level == Alert.LEVEL.Error);
        return chart;
    }

    private static string[][] Rows(MaiChart chart)
    {
        var (ma2, alerts) = new MA2Generator().Generate(chart);
        Assert.DoesNotContain(alerts, a => a.Level == Alert.LEVEL.Error);
        return ma2.Split('\n').Select(l => l.Trim().Split('\t')).ToArray();
    }

    [Fact]
    public void ReportedMixedBranchInheritsHeadAndKeepsIndependentTiming()
    {
        var chart = Parse("4-6[0.25##0.1875]*A2K2[0.375##0.3125]");
        var slides = chart.Notes.OfType<Slide>().ToArray();
        Assert.Equal(2, slides.Length);
        Assert.Same(slides[0], slides[1].SharedHeadWith);
        Assert.Null(slides[1].OwnHead);
        Assert.Equal(4, slides[1].Key);
        Assert.Equal("4A2K2", slides[1].RawCustomCode);
        Assert.Equal(.25m, (decimal)slides[0].WaitTime.Seconds);
        Assert.Equal(.1875m, (decimal)slides[0].Duration.Seconds);
        Assert.Equal(.375m, (decimal)slides[1].WaitTime.Seconds);
        Assert.Equal(.3125m, (decimal)slides[1].Duration.Seconds);
        var rows = Rows(chart);
        Assert.Single(rows, r => r[0] == "NMSTR");
        var sc = Assert.Single(rows, r => r[0] == "NMSSS");
        Assert.Equal(new[] { "3", "72", "60" }, sc[3..6]);
        Assert.Equal("4A2K2", sc[7]);
    }

    [Theory]
    [InlineData("4-6[8:1]*A2K2[16:1]", "4A2K2")]
    [InlineData("4-6[8:1]*4A2K2[16:1]", "4A2K2")]
    [InlineData("4-6[8:1]*CK2[16:1]", "4CK2")]
    [InlineData("4-6[8:1]*K2[16:1]", "4K2")]
    [InlineData("3-5[8:1]*Q5K7[16:1]", "3Q5K7")]
    [InlineData("3-5[8:1]*P5K7[16:1]", "3P5K7")]
    [InlineData("4A2K2[8:1]*B4K8[16:1]", "4B4K8")]
    public void SupportsSharedCommandsAndExplicitStarts(string note, string expectedCode)
    {
        var chart = Parse(note);
        var slides = chart.Notes.OfType<Slide>().ToArray();
        Assert.Equal(2, slides.Length);
        Assert.Equal(expectedCode, slides[1].RawCustomCode);
        Assert.Same(slides[0], slides[1].SharedHeadWithRoot);
        Assert.Single(Rows(chart), r => r[0] == "NMSTR");
    }

    [Fact]
    public void NativeBranchAfterCodeUsesSharedHeadAndRealPreviousEndpoint()
    {
        var chart = Parse("4A2K2[8:1]*2-6-3[16:1]*-7[8:1]");
        var slides = chart.Notes.OfType<Slide>().ToArray();
        Assert.Equal(2, slides[0].EndKey);
        Assert.Equal(2, slides[1].segments[0].StartKey);
        Assert.Equal(6, slides[1].segments[1].StartKey);
        Assert.Equal(3, slides[1].EndKey);
        Assert.Equal(4, slides[2].segments[0].StartKey);
        Assert.Single(Rows(chart), r => r[0] == "NMSTR");
    }

    [Fact]
    public void LaterBranchesInheritRootInsteadOfPreviousExplicitStart()
    {
        var chart = Parse("4-6[8:1]*6A2K2[16:1]*B3K7[8:1]");
        var slides = chart.Notes.OfType<Slide>().ToArray();
        Assert.Equal("6A2K2", slides[1].RawCustomCode);
        Assert.Equal("4B3K7", slides[2].RawCustomCode);
        var rows = Rows(chart).Where(r => r[0] == "NMSSS").ToArray();
        Assert.Equal("5", rows.Single(r => r[7] == "6A2K2")[3]);
        Assert.Equal("3", rows.Single(r => r[7] == "4B3K7")[3]);
    }

    [Theory]
    [InlineData("4-6[8:1]*A2K2mb[16:1]")]
    [InlineData("4A2K2[8:1]*B4K8mb[16:1]")]
    public void SharedBodyModifiersDoNotChangeTheHead(string note)
    {
        var chart = Parse(note);
        var slides = chart.Notes.OfType<Slide>().ToArray();
        Assert.False(slides[0].OwnHead!.IsMine);
        Assert.False(slides[0].OwnHead!.IsBreak);
        Assert.True(slides[1].IsMine);
        Assert.True(slides[1].IsBreak);
        var rows = Rows(chart);
        Assert.Single(rows, r => r[0] == "NMSTR");
        Assert.Single(rows, r => r[0] == "MBSSS");
    }

    [Theory]
    [InlineData("4?-6[8:1]*A2K2[16:1]")]
    [InlineData("4A2K2?[8:1]*B4K8[16:1]")]
    public void HeadlessRootDoesNotAcquireAHeadFromAnotherBranch(string note)
    {
        var rows = Rows(Parse(note));
        Assert.DoesNotContain(rows, r => r[0] is "NMSTR" or "MNSTR" or "BRSTR" or "MBSTR");
    }

    [Theory]
    [InlineData("4-6[0.25##0.1875]*A2K2m[0.375##0.3125]")]
    [InlineData("4A2K2?[0.25##0.1875]*B4K8b[0.375##0.3125]*-6[8:1]")]
    [InlineData("4-6[8:1]*6A2K2[16:1]*B3K7[8:1]")]
    [InlineData("4A2K2[8:1]*2-6-3[16:1]*-7[8:1]")]
    public void SimaiRoundTripRetainsRoutesSharingAndTiming(string note)
    {
        var chart = Parse(note);
        var expected = Rows(chart).Where(r => r[0].StartsWith("NM") || r[0].StartsWith("MN") || r[0].StartsWith("BR"))
            .Select(r => string.Join('\t', r)).Order().ToArray();
        var (simai, _) = new SimaiGenerator().Generate(chart);
        var (restored, _) = new SimaiParser { StrictLevel = SimaiParser.StrictLevelEnum.Strict }.Parse(simai);
        var actual = Rows(restored).Where(r => r[0].StartsWith("NM") || r[0].StartsWith("MN") || r[0].StartsWith("BR"))
            .Select(r => string.Join('\t', r)).Order().ToArray();
        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData("4-6[8:1]*A9K2[16:1]")]
    [InlineData("4-6[8:1]*A2K0[16:1]")]
    [InlineData("4-6[8:1]*A2K2f[16:1]")]
    [InlineData("P5K2[16:1]")]
    [InlineData("K2[16:1]")]
    [InlineData("A2K2[16:1]")]
    public void InvalidCodeDoesNotSilentlyGenerateAnotherChart(string note)
    {
        Assert.Throws<ConversionException>(() => Parse(note));
    }

    [Fact]
    public void OrdinarySharedSlidesKeepTheirExistingShape()
    {
        var chart = Parse("4-6[8:1]*-2[16:1]");
        var slides = chart.Notes.OfType<Slide>().ToArray();
        Assert.All(slides, s => Assert.Null(s.RawCustomCode));
        Assert.Equal(4, slides[1].segments[0].StartKey);
        Assert.Single(Rows(chart), r => r[0] == "NMSTR");
    }
}
