using System;

namespace OurTaiko.Offset
{
    // How much new sound starts at every moment of a track: the spectral flux (the sum of every
    // frequency's rise in compressed magnitude since the previous frame), one value per 4 ms. Built
    // once per track and shared by every course measured against it.
    public sealed class OnsetEnvelope
    {
        // The rate the PCM must be at: BASS's mixer and ffmpeg both resample while they decode.
        public const int SampleRate = 16000;
        // 16 ms Hann frames every 4 ms.
        public const int FrameLength = 256;
        public const int Hop = 64;
        public const double FrameSeconds = Hop / (double)SampleRate;
        // Gaussian smoothing of the flux, so a 1 ms scan reads a curve rather than 4 ms steps.
        const double SmoothingSeconds = 0.006;
        // Magnitudes go through log(1 + Compression·m): a quiet section's attacks then count nearly
        // as much as a loud one's, instead of the loudest minute deciding the whole answer.
        const double Compression = 10;

        readonly float[] values;

        // Frame f is centred at f·FrameSeconds.
        public int Count { get; }
        public double Duration => (Count - 1) * FrameSeconds;

        OnsetEnvelope(float[] values, int count) { this.values = values; Count = count; }

        // `pcm`: mono at SampleRate. Throws when it is shorter than two frames.
        public static OnsetEnvelope Build(ReadOnlySpan<float> pcm)
        {
            if (pcm.Length < FrameLength * 2) throw new ArgumentException("The track is too short to analyse.", nameof(pcm));
            int count = 1 + pcm.Length / Hop;
            var flux = new float[count];
            var fft = new Fft(FrameLength);
            var window = new float[FrameLength];
            for (int i = 0; i < FrameLength; i++) window[i] = (float)(0.5 - 0.5 * Math.Cos(2 * Math.PI * i / FrameLength));
            var frame = new float[FrameLength];
            var magnitude = new float[fft.Bins];
            var previous = new float[fft.Bins];
            for (int f = 0; f < count; f++)
            {
                int start = f * Hop - FrameLength / 2;
                for (int i = 0; i < FrameLength; i++)
                {
                    int at = start + i;
                    frame[i] = at >= 0 && at < pcm.Length ? pcm[at] * window[i] : 0;
                }
                fft.Magnitude(frame, magnitude);
                double rise = 0;
                for (int k = 0; k < magnitude.Length; k++)
                {
                    float compressed = (float)Math.Log(1 + Compression * magnitude[k]);
                    if (f > 0 && compressed > previous[k]) rise += compressed - previous[k];
                    previous[k] = compressed;
                }
                flux[f] = (float)rise;
            }
            return new OnsetEnvelope(Smooth(flux), count);
        }

        static float[] Smooth(float[] values)
        {
            int radius = (int)Math.Ceiling(3 * SmoothingSeconds / FrameSeconds);
            var weights = new double[2 * radius + 1];
            for (int i = -radius; i <= radius; i++)
            {
                double x = i * FrameSeconds / SmoothingSeconds;
                weights[i + radius] = Math.Exp(-0.5 * x * x);
            }
            var smoothed = new float[values.Length];
            for (int i = 0; i < values.Length; i++)
            {
                double sum = 0, weight = 0;
                for (int j = -radius; j <= radius; j++)
                {
                    int at = i + j;
                    if (at < 0 || at >= values.Length) continue;
                    sum += values[at] * weights[j + radius];
                    weight += weights[j + radius];
                }
                smoothed[i] = (float)(sum / weight);
            }
            return smoothed;
        }

        // The envelope at `seconds`, by Catmull-Rom between frames; NaN outside the track. Linear
        // interpolation would make every score a broken line with corners at the frame grid, and
        // a chart whose notes share their phase against that grid would read up to a millisecond off.
        public double At(double seconds)
        {
            double x = seconds / FrameSeconds;
            if (!(x >= 0) || x > Count - 1) return double.NaN;
            int i = Math.Min((int)x, Count - 2);
            double t = x - i;
            double p0 = values[Math.Max(i - 1, 0)], p1 = values[i], p2 = values[i + 1], p3 = values[Math.Min(i + 2, Count - 1)];
            return p1 + 0.5 * t * (p2 - p0 + t * (2 * p0 - 5 * p1 + 4 * p2 - p3 + t * (3 * (p1 - p2) + p3 - p0)));
        }

        // The frame value itself, for peak searches.
        public float this[int frame] => values[frame];
    }
}
