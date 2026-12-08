namespace OurTaiko.Offset.Tests;

// Synthetic tracks at OnsetEnvelope.SampleRate: drum-like hits (a click, noise gone within a
// millisecond, and a low thump that start at once) over a quiet bed, so every attack's start is
// known exactly and is as sharp as the impulse DetectorLatencyMs is defined by.
static class Synth
{
    public const int Rate = OnsetEnvelope.SampleRate;

    public static float[] Track(double seconds, IEnumerable<double> hits, int seed = 1, double bed = 0.02, double[] gains = null)
        => Track(seconds, hits, seed, bed, gains, 0);

    // `attack`: seconds of a linear rise on a noise burst in place of the click, for slow attacks.
    public static float[] Track(double seconds, IEnumerable<double> hits, int seed, double bed, double[] gains, double attack)
    {
        var random = new Random(seed);
        var pcm = new float[(int)(seconds * Rate)];
        for (int i = 0; i < pcm.Length; i++) pcm[i] = (float)(bed * (random.NextDouble() * 2 - 1));
        int n = 0;
        foreach (double hit in hits)
        {
            double gain = gains == null ? 0.6 : gains[n % gains.Length];
            int start = (int)Math.Round(hit * Rate);
            for (int i = 0; i < Rate / 5 && start + i < pcm.Length; i++)
            {
                if (start + i < 0) continue;
                double t = i / (double)Rate;
                double noise = random.NextDouble() * 2 - 1;
                double thump = Math.Sin(2 * Math.PI * 90 * t);
                if (attack > 0)
                {
                    pcm[start + i] += (float)(gain * noise * Math.Min(1, t / attack) * Math.Exp(-t / 0.03));
                    continue;
                }
                pcm[start + i] += (float)(gain * (0.8 * noise * Math.Exp(-t / 0.0003) + 0.8 * thump * Math.Exp(-t / 0.06)));
            }
            n++;
        }
        return pcm;
    }

    // A rhythm on a 16th grid at `bpm` that is not periodic within a bar: some steps are left out.
    public static List<double> Pattern(double bpm, double start, double seconds, int seed = 7)
    {
        var random = new Random(seed);
        var times = new List<double>();
        double step = 60 / bpm / 4;
        for (double t = start; t < seconds - 0.3; t += step)
            if (random.NextDouble() < 0.45) times.Add(Math.Round(t, 6));
        return times;
    }

    // Hits at irregular times, at least `gap` apart: no shift but the right one lines many up.
    public static List<double> Scattered(double start, double seconds, double gap = 0.12, int seed = 21)
    {
        var random = new Random(seed);
        var times = new List<double>();
        for (double t = start; t < seconds - 0.3; t += gap + random.NextDouble() * 0.25) times.Add(Math.Round(t, 6));
        return times;
    }
}
