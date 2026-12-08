using Xunit;
using Xunit.Abstractions;

namespace OurTaiko.Offset.Tests;

public class OffsetAnalyzerTests(ITestOutputHelper output)
{
    // Synthetic hits measure the detector alone: no music calibration.
    static OffsetResult Measure(float[] pcm, IEnumerable<double> notes, OffsetOptions options = null)
    {
        options ??= new OffsetOptions();
        options.MusicCalibrationMs = 0;
        return OffsetAnalyzer.Measure(OnsetEnvelope.Build(pcm), notes, options);
    }

    [Fact]
    public void NotesOnTheAttacksMeasureZero()
    {
        var hits = Synth.Pattern(150, 1, 60);
        var r = Measure(Synth.Track(60, hits), hits);
        output.WriteLine(r.ToString());
        Assert.Equal(OffsetConfidence.High, r.Confidence);
        Assert.InRange(r.DeltaMs, -1, 1);
    }

    [Theory]
    [InlineData(-37.0)]
    [InlineData(-6.0)]
    [InlineData(2.5)]
    [InlineData(23.0)]
    public void AShiftedChartMeasuresItsShift(double shiftMs)
    {
        var hits = Synth.Pattern(140, 1, 60, seed: 3);
        // The chart is written shiftMs earlier than the audio: its notes must move later by shiftMs.
        var notes = hits.Select(t => t - shiftMs / 1000);
        var r = Measure(Synth.Track(60, hits, seed: 4), notes);
        output.WriteLine(r.ToString());
        Assert.Equal(OffsetConfidence.High, r.Confidence);
        Assert.InRange(r.DeltaMs, shiftMs - 1, shiftMs + 1);
        // OFFSET is minus the chart's start: later notes, smaller OFFSET.
        Assert.Equal(-1.5 - r.DeltaMs / 1000, r.TjaOffset(-1.5), 9);
    }

    [Fact]
    public void LoudnessChangesDoNotMoveTheAnswer()
    {
        var hits = Synth.Pattern(160, 1, 60, seed: 5);
        var gains = new[] { 0.9, 0.05, 0.3, 0.6, 0.02, 0.8 };
        var r = Measure(Synth.Track(60, hits, seed: 6, gains: gains), hits.Select(t => t + 0.004));
        output.WriteLine(r.ToString());
        Assert.InRange(r.DeltaMs, -5, -3);
        Assert.NotEqual(OffsetConfidence.Unreliable, r.Confidence);
    }

    [Fact]
    public void AWrongTempoIsUnreliable()
    {
        // The chart's notes run 0.4 % fast against the audio: a wrong BPM drifts ~240 ms over a minute.
        var hits = Synth.Pattern(150, 1, 60, seed: 8);
        var notes = hits.Select(t => 1 + (t - 1) * 0.996);
        var r = Measure(Synth.Track(60, hits, seed: 9), notes);
        output.WriteLine(r.ToString());
        Assert.Equal(OffsetConfidence.Unreliable, r.Confidence);
    }

    [Fact]
    public void AJumpHalfwayIsUnreliable()
    {
        // A misplaced #BPMCHANGE or #DELAY: the second half of the chart is 30 ms late.
        var hits = Synth.Pattern(150, 1, 60, seed: 10);
        var notes = hits.Select(t => t < 30 ? t : t + 0.030);
        var r = Measure(Synth.Track(60, hits, seed: 11), notes);
        output.WriteLine(r.ToString());
        Assert.Equal(OffsetConfidence.Unreliable, r.Confidence);
        Assert.True(r.DriftMs > 25, r.ToString());
    }

    [Fact]
    public void NotesOffTheMusicAreUnreliable()
    {
        var hits = Synth.Pattern(150, 1, 60, seed: 12);
        var notes = Synth.Pattern(113, 1.3, 60, seed: 13);
        var r = Measure(Synth.Track(60, hits, seed: 14), notes);
        output.WriteLine(r.ToString());
        Assert.Equal(OffsetConfidence.Unreliable, r.Confidence);
    }

    [Fact]
    public void AnErrorBeyondTheWindowIsReportedAsSuch()
    {
        var hits = Synth.Scattered(1, 60, seed: 15);
        var r = Measure(Synth.Track(60, hits, seed: 16), hits.Select(t => t - 0.3), new OffsetOptions { WindowMs = 80 });
        output.WriteLine(r.ToString());
        Assert.Equal(OffsetConfidence.Unreliable, r.Confidence);
    }

    [Fact]
    public void TooFewNotesMeasureNothing()
    {
        var r = Measure(Synth.Track(10, new[] { 1.0, 2.0, 3.0 }), new[] { 1.0, 2.0, 3.0 });
        Assert.True(double.IsNaN(r.DeltaMs));
        Assert.Equal(OffsetConfidence.Unreliable, r.Confidence);
    }

    [Fact]
    public void AmongEqualShiftsTheSmallestWins()
    {
        // Quarter notes on a track of steady 8ths: shifting by an 8th lands every note on a hit as well.
        double eighth = 60 / 150.0 / 2;
        var hits = Enumerable.Range(0, 200).Select(i => 1 + i * eighth).ToList();
        var notes = hits.Where((_, i) => i % 2 == 0).Select(t => t - 0.003);
        var r = Measure(Synth.Track(90, hits, seed: 17), notes, new OffsetOptions { WindowMs = 250 });
        output.WriteLine(r.ToString());
        Assert.InRange(r.DeltaMs, 2, 4);
        Assert.Equal(OffsetConfidence.Medium, r.Confidence);
    }

    [Fact]
    public void ASlowerAttackReadsLater()
    {
        // The detector finds where the energy rises fastest; a ramped attack keeps rising after it
        // starts, so it reads later than an impulse, by more the slower it is (the 2026-12-07
        // benchmark: impulse -2.7, 3 ms ramp +1.2, 6 ms ramp +2.5 before correction).
        var hits = Synth.Scattered(1, 60, seed: 22);
        double Read(double attack) => Measure(Synth.Track(60, hits, 23, 0.002, null, attack), hits).DeltaMs;
        double impulse = Read(0), ramp3 = Read(0.003), ramp6 = Read(0.006);
        output.WriteLine($"impulse {impulse:F2}  3 ms {ramp3:F2}  6 ms {ramp6:F2}");
        Assert.InRange(impulse, -0.8, 0.8);
        Assert.True(ramp3 > impulse + 1.5, $"3 ms ramp {ramp3:F2}");
        Assert.True(ramp6 > ramp3 + 0.8, $"6 ms ramp {ramp6:F2}");
    }

    [Fact]
    public void TheMusicCalibrationShiftsTheAnswerByItself()
    {
        var hits = Synth.Pattern(150, 1, 60, seed: 20);
        var envelope = OnsetEnvelope.Build(Synth.Track(60, hits, seed: 21));
        var detector = OffsetAnalyzer.Measure(envelope, hits);
        var calibrated = OffsetAnalyzer.Measure(envelope, hits, new OffsetOptions { MusicCalibrationMs = -1.7 });
        Assert.Equal(0, new OffsetOptions().MusicCalibrationMs);
        Assert.Equal(detector.DeltaMs + 1.7, calibrated.DeltaMs, 6);
        Assert.Equal(detector.Candidates[0].DeltaMs + 1.7, calibrated.Candidates[0].DeltaMs, 6);
    }

    [Fact]
    public void NotesAtTheSameTimeCountOnce()
    {
        var hits = Synth.Pattern(150, 1, 30, seed: 18);
        var r = Measure(Synth.Track(30, hits, seed: 19), hits.Concat(hits).Concat(hits.Take(5)));
        Assert.Equal(hits.Count, r.NoteCount);
    }
}
