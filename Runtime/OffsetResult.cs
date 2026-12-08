using System;

namespace OurTaiko.Offset
{
    public enum OffsetConfidence
    {
        // No single shift fits the notes: the chart's timing is inconsistent, its notes are not on
        // attacks, or the error is larger than the search could see. Do not apply the number.
        Unreliable,
        // The notes agree, but loosely, or a rival shift scores almost as well.
        Medium,
        // The notes agree tightly and nothing else comes close.
        High,
    }

    public readonly struct OffsetCandidate
    {
        public readonly double DeltaMs;
        // Its score over the best one's, 0 to 1.
        public readonly double RelativeScore;

        public OffsetCandidate(double deltaMs, double relativeScore) { DeltaMs = deltaMs; RelativeScore = relativeScore; }
    }

    public sealed class OffsetResult
    {
        // How much later than written the notes sit in the audio, in milliseconds: add it to every
        // note time, or subtract it from the TJA OFFSET (TjaOffset). NaN when nothing was measured.
        public double DeltaMs { get; internal set; } = double.NaN;
        // The best score over the median score of the scan: how much the chosen shift stands out.
        public double Contrast { get; internal set; } = double.NaN;
        // Robust spread (1.4826 × MAD) of how far each note sits from the attack nearest it.
        public double ScatterMs { get; internal set; } = double.NaN;
        // How far the four quarters of the chart, measured separately, disagree.
        public double DriftMs { get; internal set; } = double.NaN;
        // The radius that was scanned, from the chart's own note spacing.
        public double WindowMs { get; internal set; }
        // The best shift sat at the edge of the scan, so the real one may lie beyond it.
        public bool BeyondWindow { get; internal set; }
        // Notes inside the track (after merging notes at the same time).
        public int NoteCount { get; internal set; }
        // The best local maxima of the scan, best first (the first is the answer).
        public OffsetCandidate[] Candidates { get; internal set; } = Array.Empty<OffsetCandidate>();
        public OffsetConfidence Confidence { get; internal set; }
        // Why the result is not High, for logs and the editor; empty when it is.
        public string Reason { get; internal set; } = "";

        // The TJA OFFSET header that puts the notes on the audio: OFFSET is minus the time of the
        // chart's start, so a later note means a smaller OFFSET.
        public double TjaOffset(double current) => current - DeltaMs / 1000;

        // One decimal with its sign; a value that rounds to zero (or is −0) reads 0.0.
        static string Signed(double v)
        {
            v = Math.Round(v, 1);
            return v == 0 ? "0.0" : v.ToString("+0.0;-0.0", System.Globalization.CultureInfo.InvariantCulture);
        }

        public override string ToString() => double.IsNaN(DeltaMs)
            ? $"no measurement ({Reason})"
            : $"Δ={Signed(DeltaMs)} ms {Confidence} contrast={Contrast:F2} scatter={ScatterMs:F1} drift={DriftMs:F1} window=±{WindowMs:F0} notes={NoteCount}"
              + (Reason.Length > 0 ? $" ({Reason})" : "");
    }
}
