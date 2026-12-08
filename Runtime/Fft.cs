using System;

namespace OurTaiko.Offset
{
    // Magnitude spectrum of a real frame by an in-place radix-2 complex FFT. One instance per thread:
    // it keeps its working arrays.
    sealed class Fft
    {
        readonly int size;
        readonly int[] reversed;
        readonly double[] cos, sin;
        readonly double[] re, im;

        public Fft(int size)
        {
            if (size < 2 || (size & (size - 1)) != 0) throw new ArgumentException("The FFT size must be a power of two.", nameof(size));
            this.size = size;
            reversed = new int[size];
            int bits = 0;
            while ((1 << bits) < size) bits++;
            for (int i = 0; i < size; i++)
            {
                int r = 0;
                for (int b = 0; b < bits; b++) if ((i & (1 << b)) != 0) r |= 1 << (bits - 1 - b);
                reversed[i] = r;
            }
            cos = new double[size / 2];
            sin = new double[size / 2];
            for (int i = 0; i < size / 2; i++)
            {
                cos[i] = Math.Cos(-2 * Math.PI * i / size);
                sin[i] = Math.Sin(-2 * Math.PI * i / size);
            }
            re = new double[size];
            im = new double[size];
        }

        public int Bins => size / 2 + 1;

        // `frame` holds `size` real samples; `magnitude` receives Bins values.
        public void Magnitude(float[] frame, float[] magnitude)
        {
            for (int i = 0; i < size; i++) { re[reversed[i]] = frame[i]; im[reversed[i]] = 0; }
            for (int length = 2; length <= size; length <<= 1)
            {
                int half = length >> 1, stride = size / length;
                for (int start = 0; start < size; start += length)
                {
                    for (int k = 0; k < half; k++)
                    {
                        double wr = cos[k * stride], wi = sin[k * stride];
                        int a = start + k, b = a + half;
                        double tr = re[b] * wr - im[b] * wi, ti = re[b] * wi + im[b] * wr;
                        re[b] = re[a] - tr; im[b] = im[a] - ti;
                        re[a] += tr; im[a] += ti;
                    }
                }
            }
            for (int k = 0; k <= size / 2; k++) magnitude[k] = (float)Math.Sqrt(re[k] * re[k] + im[k] * im[k]);
        }
    }
}
