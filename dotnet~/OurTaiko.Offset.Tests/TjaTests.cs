using Xunit;

namespace OurTaiko.Offset.Tests;

public class TjaTests
{
    // 150 BPM, 16 bars of a varied rhythm. With OFFSET:-1.2 the first bar starts at 1.2 s.
    static string Tja(double offset, string courseNotes = null)
    {
        string[] bars = { "1020100210201002,", "1000200010102000,", "1012001020010120,", "2010102010002010," };
        var notes = string.Join("\n", Enumerable.Range(0, 16).Select(i => bars[i % bars.Length]));
        return $"TITLE:Test\nBPM:150\nWAVE:x.ogg\nOFFSET:{offset.ToString(System.Globalization.CultureInfo.InvariantCulture)}\n\n"
            + $"COURSE:Oni\nLEVEL:8\n#START\n{courseNotes ?? notes}\n#END\n"
            + $"COURSE:Easy\nLEVEL:2\n#START\n{string.Join("\n", Enumerable.Range(0, 16).Select(_ => "1000100010001000,"))}\n#END\n";
    }

    [Fact]
    public void TheSuggestedOffsetIsTheOneTheAudioWasMadeWith()
    {
        // The audio follows OFFSET:-1.2; the chart says -1.215, 15 ms too late a start.
        var hits = TjaNoteTimes.OfSong(Tja(-1.2));
        var envelope = OnsetEnvelope.Build(Synth.Track(30, hits.Distinct()));
        var r = OffsetAnalyzer.Measure(envelope, TjaNoteTimes.OfSong(Tja(-1.215)), new OffsetOptions { MusicCalibrationMs = 0 });
        Assert.Equal(OffsetConfidence.High, r.Confidence);
        Assert.InRange(r.DeltaMs, -16, -14);
        Assert.InRange(r.TjaOffset(-1.215), -1.201, -1.199);
    }

    [Fact]
    public void MinesAreNotNotes()
    {
        var chart = TjaParser.Parse(Tja(-1, "10C0,\n1C10,"), "Oni");
        var times = TjaNoteTimes.Of(chart);
        Assert.Equal(3, times.Count);
        Assert.Equal(chart.Notes.Count(n => !n.IsMine), times.Count);
    }

    [Fact]
    public void TheSongTakesEveryCourse()
    {
        var text = Tja(-1);
        int oni = TjaNoteTimes.Of(TjaParser.Parse(text, "Oni")).Count, easy = TjaNoteTimes.Of(TjaParser.Parse(text, "Easy")).Count;
        Assert.Equal(oni + easy, TjaNoteTimes.OfSong(text).Count);
    }
}
