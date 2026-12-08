using System;
using System.Collections.Generic;

namespace OurTaiko.Offset
{
    public sealed class OffsetOptions
    {
        // The scan radius in milliseconds; null derives it from the note spacing (half the median
        // gap, clamped to MinWindowMs–MaxWindowMs).
        public double? WindowMs;
        // 100, not 200: on the ESE charts (2026-12-07) a 200 ms cap let sparse charts (quarter notes)
        // lock a whole beat away (about ±190 ms), while no chart measured as a whole was off by more
        // than 50 ms. With 100 no song got worse and three such jumps came back to about 0.
        // The floor of 50 is a judgement, not a measurement: dense charts (16ths at 200 BPM, a 75 ms
        // gap) would otherwise scan only ±37 ms and miss real errors of 40–50 ms; a shift found one
        // grid step away shows as a rival. On ESE, 532 songs sat at the floor, none ended at its
        // edge, none measured beyond ±25 ms, and 9 had a rival scoring ≥ 95 %.
        public double MinWindowMs = 50, MaxWindowMs = 100;
        public int MinimumNotes = 16;
        // Below this contrast no shift stands out.
        public double UnreliableContrast = 1.10, MediumContrast = 1.25;
        public double UnreliableScatterMs = 20, MediumScatterMs = 8;
        public double UnreliableDriftMs = 25, MediumDriftMs = 12;
        // A rival maximum scoring this close to the best one makes the result Medium.
        public double RivalScore = 0.95;
        // A further correction for real music, subtracted like DetectorLatencyMs. 0: the ESE charts
        // (2026-12-07, mostly timed like the official ones) read -2.7 ms before any correction (the
        // median of 2307 High results), which is the detector's response to an impulse, so the
        // detector correction alone puts them at 0. Kept as an option for a reference set that
        // disagrees.
        public double MusicCalibrationMs = 0;
    }

    // Measures how far a chart's notes sit from the attacks in its audio. The notes already say where
    // every hit was meant to be, so the only unknown is a uniform shift Δ, scored as
    //
    //     score(Δ) = mean onset envelope at (note time + Δ)
    //
    // over a 1 ms grid inside a radius of half the median note gap: within one cell of the note
    // pattern no shifted copy of it can line up as well by accident. The tempo is never read; a
    // chart whose tempo or #BPMCHANGE is wrong makes its notes drift or jump, which shows as scatter
    // and drift and makes the result Unreliable instead of a forced number.
    public static class OffsetAnalyzer
    {
        // Where the envelope peaks relative to the start of an attack, subtracted so Δ is about the
        // attack itself: the detector's response to an impulse. It is negative because a frame is
        // labelled by its centre and already rises as an attack enters the front of its window.
        // Measured on synthetic tracks (2026-12-07, 495 tracks placed at 44.1 kHz and resampled to
        // 16 kHz): an impulse reads -2.7 ms under every interference tried (noise to 0 dB SNR, pad,
        // distractor hits, reverb, low-pass, Vorbis). Slower attacks read later because their
        // energy keeps rising after the start (kick -2.6, taiko ka -1.1, don 0.0, a 3 ms ramp +1.2,
        // 6 ms +2.5); real music (the ESE charts) reads -2.7, like an impulse.
        public const double DetectorLatencyMs = -2.7;
        const double StepSeconds = 0.001;
        const int MaxCandidates = 4;
        // The drift scan's radius around Δ, and the scatter search's.
        const double QuarterRadiusSeconds = 0.05, ScatterRadiusSeconds = 0.04;

        // `noteTimes`: audio seconds of every note to hit (a TaikoChart's ChartNote.Time, OFFSET
        // already applied), in any order.
        public static OffsetResult Measure(OnsetEnvelope envelope, IEnumerable<double> noteTimes, OffsetOptions options = null)
        {
            if (envelope == null) throw new ArgumentNullException(nameof(envelope));
            if (noteTimes == null) throw new ArgumentNullException(nameof(noteTimes));
            options = options ?? new OffsetOptions();
            var notes = Prepare(noteTimes, envelope.Duration);
            double window = options.WindowMs.HasValue ? options.WindowMs.Value / 1000 : WindowFromSpacing(notes, options);
            var result = new OffsetResult { NoteCount = notes.Length, WindowMs = window * 1000, Confidence = OffsetConfidence.Unreliable };
            if (notes.Length < Math.Max(2, options.MinimumNotes))
            {
                result.Reason = $"only {notes.Length} notes inside the track";
                return result;
            }

            // What the envelope's peak reads, relative to the notes, when the chart is right.
            double latency = (DetectorLatencyMs + options.MusicCalibrationMs) / 1000;
            var scan = Scan(envelope, notes, 0, notes.Length, 0, window);
            PreferSmallest(scan, options.RivalScore, latency);
            double delta = scan.Best - latency;
            result.DeltaMs = delta * 1000;
            result.Contrast = scan.Contrast;
            result.BeyondWindow = Math.Abs(scan.Best) > window - 2 * StepSeconds;
            var candidates = new OffsetCandidate[scan.Peaks.Count];
            for (int i = 0; i < candidates.Length; i++)
                candidates[i] = new OffsetCandidate((scan.Peaks[i].Delta - latency) * 1000, scan.Peaks[i].Score / scan.BestScore);
            result.Candidates = candidates;
            result.ScatterMs = Scatter(envelope, notes, scan.Best, Math.Min(ScatterRadiusSeconds, window));
            result.DriftMs = Drift(envelope, notes, scan.Best, Math.Min(QuarterRadiusSeconds, window));
            bool rival = candidates.Length > 1 && candidates[1].RelativeScore >= options.RivalScore;
            Judge(result, options, rival);
            return result;
        }

        // Sorted, inside the track, and with notes at the same time (a branch's routes, or
        // several courses measured together) counted once.
        static double[] Prepare(IEnumerable<double> noteTimes, double duration)
        {
            var list = new List<double>();
            foreach (double t in noteTimes) if (t >= 0 && t <= duration) list.Add(t);
            list.Sort();
            int count = 0;
            for (int i = 0; i < list.Count; i++)
                if (count == 0 || list[i] - list[count - 1] > 0.0005) list[count++] = list[i];
            list.RemoveRange(count, list.Count - count);
            return list.ToArray();
        }

        static double WindowFromSpacing(double[] notes, OffsetOptions options)
        {
            double min = options.MinWindowMs / 1000, max = options.MaxWindowMs / 1000;
            if (notes.Length < 2) return max;
            var gaps = new double[notes.Length - 1];
            for (int i = 1; i < notes.Length; i++) gaps[i - 1] = notes[i] - notes[i - 1];
            Array.Sort(gaps);
            return Math.Max(min, Math.Min(max, gaps[gaps.Length / 2] / 2));
        }

        struct Peak { public double Delta, Score; }

        sealed class ScanResult
        {
            public double Best, BestScore, Contrast;
            public readonly List<Peak> Peaks = new List<Peak>();
        }

        static double Score(OnsetEnvelope envelope, double[] notes, int from, int to, double delta)
        {
            double sum = 0; int counted = 0;
            for (int i = from; i < to; i++)
            {
                double v = envelope.At(notes[i] + delta);
                if (double.IsNaN(v)) continue;
                sum += v; counted++;
            }
            return counted > 0 ? sum / counted : 0;
        }

        // Scores notes[from, to) at every millisecond of center ± radius.
        static ScanResult Scan(OnsetEnvelope envelope, double[] notes, int from, int to, double center, double radius)
        {
            int steps = Math.Max(1, (int)Math.Round(radius / StepSeconds));
            var scores = new double[2 * steps + 1];
            int best = 0;
            for (int i = 0; i < scores.Length; i++)
            {
                scores[i] = Score(envelope, notes, from, to, center + (i - steps) * StepSeconds);
                if (scores[i] > scores[best]) best = i;
            }
            var result = new ScanResult { BestScore = scores[best], Best = center + (best - steps) * StepSeconds };
            if (best > 0 && best < scores.Length - 1) result.Best += Vertex(scores[best - 1], scores[best], scores[best + 1]) * StepSeconds;
            var sorted = (double[])scores.Clone();
            Array.Sort(sorted);
            double median = sorted[sorted.Length / 2];
            result.Contrast = median > 0 ? result.BestScore / median : double.PositiveInfinity;

            for (int i = 0; i < scores.Length; i++)
            {
                bool left = i == 0 || scores[i] >= scores[i - 1], right = i == scores.Length - 1 || scores[i] > scores[i + 1];
                if (!left || !right || scores[i] <= median) continue;
                double at = center + (i - steps) * StepSeconds;
                if (i > 0 && i < scores.Length - 1) at += Vertex(scores[i - 1], scores[i], scores[i + 1]) * StepSeconds;
                var peaks = result.Peaks;
                int position = peaks.Count;
                while (position > 0 && peaks[position - 1].Score < scores[i]) position--;
                if (position >= MaxCandidates) continue;
                peaks.Insert(position, new Peak { Delta = at, Score = scores[i] });
                if (peaks.Count > MaxCandidates) peaks.RemoveAt(MaxCandidates);
            }
            return result;
        }

        // A regular pattern scores nearly as well one grid step away (quarter notes on music full of
        // eighths). Charts are written close to the audio, so of the shifts that score within
        // `rival` of the best, the one nearest a correct chart's reading (`zero`) is taken; the
        // other stays as the rival.
        static void PreferSmallest(ScanResult scan, double rival, double zero)
        {
            var peaks = scan.Peaks;
            int chosen = 0;
            for (int i = 1; i < peaks.Count; i++)
                if (peaks[i].Score >= rival * scan.BestScore && Math.Abs(peaks[i].Delta - zero) < Math.Abs(peaks[chosen].Delta - zero)) chosen = i;
            if (chosen == 0) return;
            var peak = peaks[chosen];
            peaks.RemoveAt(chosen);
            peaks.Insert(0, peak);
            scan.Best = peak.Delta;
        }

        // The offset of a parabola's vertex through three equally spaced points, in steps (−0.5–0.5).
        static double Vertex(double y0, double y1, double y2)
        {
            double d = y0 - 2 * y1 + y2;
            return Math.Abs(d) > 1e-12 ? Math.Max(-0.5, Math.Min(0.5, 0.5 * (y0 - y2) / d)) : 0;
        }

        // Each note's distance to the strongest attack within `radius` of where Δ puts it; notes
        // whose strongest point is the edge of the search (no attack there) are left out.
        static double Scatter(OnsetEnvelope envelope, double[] notes, double delta, double radius)
        {
            var residuals = new List<double>(notes.Length);
            int span = (int)Math.Round(radius / OnsetEnvelope.FrameSeconds);
            foreach (double note in notes)
            {
                double center = note + delta;
                int middle = (int)Math.Round(center / OnsetEnvelope.FrameSeconds);
                int from = middle - span, to = middle + span;
                if (from < 1 || to > envelope.Count - 2) continue;
                int peak = from;
                for (int f = from + 1; f <= to; f++) if (envelope[f] > envelope[peak]) peak = f;
                if (peak == from || peak == to || envelope[peak] <= 0) continue;
                double at = (peak + Vertex(envelope[peak - 1], envelope[peak], envelope[peak + 1])) * OnsetEnvelope.FrameSeconds;
                residuals.Add(at - center);
            }
            if (residuals.Count == 0) return double.NaN;
            residuals.Sort();
            double median = residuals[residuals.Count / 2];
            for (int i = 0; i < residuals.Count; i++) residuals[i] = Math.Abs(residuals[i] - median);
            residuals.Sort();
            return residuals[residuals.Count / 2] * 1.4826 * 1000;
        }

        // The spread of the four quarters' own best shifts, each scanned around Δ.
        static double Drift(OnsetEnvelope envelope, double[] notes, double delta, double radius)
        {
            int quarter = notes.Length / 4;
            if (quarter < 8) return double.NaN;
            double min = double.MaxValue, max = double.MinValue;
            for (int q = 0; q < 4; q++)
            {
                int from = q * quarter, to = q == 3 ? notes.Length : from + quarter;
                double local = Scan(envelope, notes, from, to, delta, radius).Best;
                min = Math.Min(min, local); max = Math.Max(max, local);
            }
            return (max - min) * 1000;
        }

        static void Judge(OffsetResult r, OffsetOptions o, bool rival)
        {
            var unreliable = new List<string>();
            if (!(r.Contrast >= o.UnreliableContrast)) unreliable.Add($"contrast {r.Contrast:F2} < {o.UnreliableContrast:F2}");
            if (!(r.ScatterMs <= o.UnreliableScatterMs)) unreliable.Add($"scatter {r.ScatterMs:F1} ms > {o.UnreliableScatterMs:F0}");
            if (r.DriftMs > o.UnreliableDriftMs) unreliable.Add($"drift {r.DriftMs:F1} ms > {o.UnreliableDriftMs:F0}");
            if (r.BeyondWindow) unreliable.Add($"best shift at the edge of ±{r.WindowMs:F0} ms");
            if (unreliable.Count > 0)
            {
                r.Confidence = OffsetConfidence.Unreliable;
                r.Reason = string.Join(", ", unreliable);
                return;
            }
            var medium = new List<string>();
            if (rival) medium.Add($"rival shift {r.Candidates[1].DeltaMs:+0.0;-0.0;0.0} ms scores {r.Candidates[1].RelativeScore:P0}");
            if (r.Contrast < o.MediumContrast) medium.Add($"contrast {r.Contrast:F2} < {o.MediumContrast:F2}");
            if (r.ScatterMs > o.MediumScatterMs) medium.Add($"scatter {r.ScatterMs:F1} ms > {o.MediumScatterMs:F0}");
            if (r.DriftMs > o.MediumDriftMs) medium.Add($"drift {r.DriftMs:F1} ms > {o.MediumDriftMs:F0}");
            r.Confidence = medium.Count > 0 ? OffsetConfidence.Medium : OffsetConfidence.High;
            r.Reason = string.Join(", ", medium);
        }
    }
}
