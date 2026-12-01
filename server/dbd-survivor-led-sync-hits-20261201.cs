using System;
using System.Collections.Generic;
using System.Linq;

public class HitFinder
{
    public const int Kick = 0, BassLine = 1, Vocals = 2, Snare = 3, Hats = 4;
    public static readonly string[] Kinds = { "kick", "bass line", "vocals", "snare", "hats" };
    static readonly double[][] BandsHz = {
        new double[] { 50, 150 }, new double[] { 40, 160 }, new double[] { 250, 1500 }, new double[] { 1500, 6000 },
        new double[] { 7000, 16000 }, new double[] { 150, 400 }, new double[] { 2000, 5000 } };
    static readonly double[] LoudEnough = { 0.03, 0.03, 0.03, 0.03, 0.003, 0.03, 0.01 };
    static readonly double[] ShortestMs = { 110, 120, 150, 90, 45 };
    const int Bands = 7, History = 47;

    readonly Queue<double>[] hist = Enumerable.Range(0, Bands).Select(_ => new Queue<double>()).ToArray();
    readonly double[] top = Enumerable.Repeat(1e-6, Bands).ToArray();
    readonly bool[] armed = Enumerable.Repeat(true, Bands).ToArray();
    readonly double[] last = Enumerable.Repeat(-1e9, 5).ToArray();
    readonly double[] lowE = new double[4];
    double[] prevL, prevP; double kickAvg, level = 1e-9;
    readonly double[] peakP = Enumerable.Repeat(1e-14, Bands).ToArray();
    public readonly double[] Flux = new double[Bands], Bar = new double[Bands], New = new double[Bands], Flat = new double[Bands];
    public double Env, KickStrength, KickEnergy, KickPeak = 1e-12;

    public bool[] Step(double[] mag, double binHz, double norm, bool quiet, int sensitivity, double gapMs, double t)
    {
        var hits = new bool[5];
        double loudest = 0; for (int k = 1; k < mag.Length; k++) loudest = Math.Max(loudest, mag[k] / norm);
        if (!quiet) level = Math.Max(loudest, level * 0.999);
        var L = new double[mag.Length]; var P = new double[mag.Length];
        for (int k = 0; k < mag.Length; k++) { double m = mag[k] / norm; P[k] = m * m; L[k] = Math.Log(1 + 100 * m / Math.Max(level, 1e-9)); }
        double e = 0; int ea = Bin(60, binHz, mag.Length), eb = Bin(150, binHz, mag.Length);
        for (int k = ea; k <= eb; k++) e += P[k];
        e /= eb - ea + 1;
        if (prevL == null) { prevL = L; prevP = P; for (int i = 0; i < lowE.Length; i++) lowE[i] = e; return hits; }

        double k0 = Math.Max(0.6, 4.2 - 0.27 * sensitivity);
        var big = new bool[Bands];
        for (int b = 0; b < Bands; b++)
        {
            int a = Bin(BandsHz[b][0], binHz, mag.Length), z = Bin(BandsHz[b][1], binHz, mag.Length); double sum = 0, fresh = 0, now = 0;
            for (int k = a; k <= z; k++)
            {
                int lo = Math.Max(0, k - 1), hi = Math.Min(mag.Length - 1, k + 1);
                bool wide = b == Vocals || b == Hats;
                double before = !wide ? prevL[k] : Math.Max(prevL[k], Math.Max(prevL[lo], prevL[hi]));
                double beforeP = !wide ? prevP[k] : Math.Max(prevP[k], Math.Max(prevP[lo], prevP[hi]));
                sum += Math.Max(0, L[k] - before); fresh += Math.Max(0, P[k] - beforeP); now += P[k];
            }
            int width = z - a + 1; double f = sum / width;
            if (b == Snare) { double eps = 1e-3 * peakP[b]; f = Math.Max(0, Math.Log((now / width + eps) / (prevBand[b] + eps))); }
            prevBand[b] = now / width; Flux[b] = f;
            if (b == Vocals) Peaky = TopShare(P, prevP, a, z);
            New[b] = fresh / width; peakP[b] = Math.Max(now / width, peakP[b] * 0.9985); big[b] = New[b] >= LoudEnough[b] * peakP[b];
            Flat[b] = Flatness(P, a, z);
            var h = hist[b]; double usual = 0, spread = 0;
            if (h.Count > 4)
            {
                var sorted = h.OrderBy(x => x).ToArray(); double med = sorted[sorted.Length / 2]; usual = sorted[sorted.Length / 4];
                var dev = sorted.Select(x => Math.Abs(x - med)).OrderBy(x => x).ToArray(); spread = 1.4826 * dev[dev.Length / 2];
            }
            h.Enqueue(f); while (h.Count > History) h.Dequeue();
            top[b] = Math.Max(f, top[b] * 0.9985);
            double bar = Math.Max(usual + k0 * spread, Math.Max((b == Hats ? 0.03 : 0.08) * top[b], 0.01)); Bar[b] = bar;
            over[b] = !quiet && f >= bar;
        }

        double ms = t * 1000;
        double before4 = Math.Max(1e-14, lowE.Min()), rise = e / before4, jump = e - Math.Max(lowE[0], lowE[1]);
        bool click = over[6] && big[6];
        bool noisy = Flat[Snare] >= NoisyAt;
        hits[Kick] = Decide(Kick, big[Kick], e >= 0.2 * KickPeak && jump >= KickJump * KickPeak && (rise >= KickRise || (click && rise >= 1.3)), ms, gapMs);
        if (over[Kick] && armed[Kick]) { KickTries.Enqueue(new[] { Math.Round(rise, 2), Math.Round(jump / KickPeak, 2), Math.Round(e / KickPeak, 2), click ? 1 : 0, big[Kick] ? 1 : 0 }); while (KickTries.Count > 12) KickTries.Dequeue(); }
        hits[Snare] = Decide(Snare, big[Snare], noisy && (big[5] || Flux[Snare] >= 2 * Bar[Snare]) && New[Snare] >= 0.5 * New[Hats]
                                               && (!hits[Kick] || Flux[Snare] >= 2 * Bar[Snare]), ms, gapMs);
        hits[Hats] = Decide(Hats, big[Hats], true, ms, gapMs);
        Stage[BassLine] = 0;
        hits[Vocals] = Decide(Vocals, big[Vocals], Flat[Vocals] < NoisyAt && Peaky >= PeakyAt && ms - last[Snare] > 50 && ms - last[Kick] > 50, ms, gapMs);
        for (int b = 0; b < Bands; b++) { if (!over[b]) armed[b] = true; else if (b < 5 && hits[b]) armed[b] = false; }

        KickEnergy = e; KickPeak = Math.Max(e, KickPeak * 0.999);
        if (hits[Kick]) { KickStrength = kickAvg > 0 ? Flux[Kick] / kickAvg : 1; kickAvg = kickAvg > 0 ? kickAvg * 0.8 + Flux[Kick] * 0.2 : Flux[Kick]; }
        Env = Flux[Kick] / top[Kick] + Flux[Snare] / top[Snare] + 0.5 * Flux[Hats] / top[Hats];
        for (int i = lowE.Length - 1; i > 0; i--) lowE[i] = lowE[i - 1]; lowE[0] = e;
        prevL = L; prevP = P;
        return hits;
    }

    public readonly int[] Stage = new int[5];
    public static readonly string[] Stages = { "no rise over the bar", "already counted", "too quiet for its kind", "the wrong shape", "too soon", "hit" };
    readonly bool[] over = new bool[Bands];
    bool Decide(int kind, bool loudEnough, bool shape, double ms, double gapMs)
    {
        int s = !over[kind] ? 0 : !armed[kind] ? 1 : !loudEnough ? 2 : !shape ? 3 : ms - last[kind] < Math.Max(ShortestMs[kind], gapMs) ? 4 : 5;
        Stage[kind] = s; if (s == 5) last[kind] = ms;
        if (s >= 2) Counts[kind, s]++;
        return s == 5;
    }
    public readonly int[,] Counts = new int[5, 6];
    public readonly Queue<double[]> KickTries = new Queue<double[]>();

    public static double NoisyAt = 0.3, PeakyAt = 0.5, KickRise = 1.6, KickJump = 0.15;
    public double Peaky;
    readonly double[] prevBand = new double[Bands];

    public bool BassNoteChanged(int note, int wasNote, double t)
    {
        double ms = t * 1000;
        bool hit = note >= 0 && wasNote >= 0 && note != wasNote && ms - last[Kick] > 150 && ms - last[BassLine] >= ShortestMs[BassLine];
        if (hit) last[BassLine] = ms;
        return hit;
    }

    static double TopShare(double[] p, double[] prev, int a, int z)
    {
        var fresh = new List<double>(); double sum = 0;
        for (int k = a; k <= z; k++) { double before = Math.Max(prev[k], Math.Max(prev[k - 1], prev[k + 1])), f = Math.Max(0, p[k] - before); fresh.Add(f); sum += f; }
        if (sum <= 0) return 0;
        int n = Math.Max(1, (int)Math.Ceiling(fresh.Count * 0.1));
        return fresh.OrderByDescending(x => x).Take(n).Sum() / sum;
    }
    static double Flatness(double[] p, int a, int z)
    {
        double logSum = 0, sum = 0; int n = z - a + 1;
        for (int k = a; k <= z; k++) { logSum += Math.Log(p[k] + 1e-14); sum += p[k] + 1e-14; }
        return Math.Exp(logSum / n) / (sum / n);
    }

    static int Bin(double hz, double binHz, int bins) { return Math.Max(1, Math.Min(bins - 2, (int)Math.Round(hz / binHz))); }
}

public class BassLineTracker
{
    readonly double[] chroma = new double[12]; int held = -1, cand = -1; double candSince;
    public int Note { get { return held; } }
    public bool Look(double[] mag, double binHz, double t, HitFinder hits)
    {
        var b = new double[12];
        for (int k = (int)Math.Ceiling(80 / binHz); k <= (int)(250 / binHz) && k < mag.Length; k++)
        {
            if (mag[k] <= 0) continue;
            b[((int)Math.Round(69 + 12 * Math.Log(k * binHz / 440, 2)) % 12 + 12) % 12] += mag[k];
        }
        for (int i = 0; i < 12; i++) chroma[i] = chroma[i] * 0.5 + b[i] * 0.5;
        int best = 0; for (int i = 1; i < 12; i++) if (chroma[i] > chroma[best]) best = i;
        int was = held;
        if (held < 0) held = best;
        else if (best == held || chroma[best] < chroma[held] * 1.2) cand = -1;
        else if (best != cand) { cand = best; candSince = t; }
        else if (t - candSince >= 0.1) { held = best; cand = -1; }
        return hits.BassNoteChanged(held, was, t);
    }
}

public class TempoFinder
{
    readonly double[] ring = new double[360]; int pos, count, since, pendingCount; double period, pending;
    public double Period { get { return period; } }
    public double Bpm { get { return period > 0 ? Math.Round(60 / period, 1) : 0; } }
    double At(int back) { return ring[(pos - 1 - back + 2 * ring.Length) % ring.Length]; }

    public void Feed(double env, double frameSec)
    {
        ring[pos] = env; pos = (pos + 1) % ring.Length; count = Math.Min(count + 1, ring.Length);
        if (++since < 24 || count < 160) return;
        since = 0;
        int n = count; double mean = 0; for (int i = 0; i < n; i++) mean += At(i); mean /= n;
        var x = new double[n]; for (int i = 0; i < n; i++) x[i] = At(i) - mean;
        int minL = (int)Math.Floor(60 / 200.0 / frameSec), maxL = (int)Math.Ceiling(60 / 60.0 / frameSec);
        var ac = new double[Math.Min(n - 1, 4 * maxL + 3)];
        for (int L = 0; L < ac.Length; L++) { double s = 0; for (int i = L; i < n; i++) s += x[i] * x[i - L]; ac[L] = s / (n - L); }
        if (ac[0] <= 0) return;
        Func<double, double> acAt = l => { if (l >= ac.Length - 1) return 0; int f = (int)l; double t = l - f; return ac[f] + t * (ac[f + 1] - ac[f]); };
        Func<int, double> score = L => 0.5 * acAt(L / 2.0) + ac[L] + 0.5 * acAt(2 * L) + 0.25 * acAt(4 * L);
        double best = double.MinValue; int bestL = 0;
        for (int L = minL; L <= maxL && L + 1 < ac.Length; L++)
        {
            double bpm = 60 / (L * frameSec), oct = Math.Log(bpm / 125, 2), w = Math.Exp(-0.5 * oct * oct / (0.75 * 0.75));
            double v = score(L) * w; if (v > best) { best = v; bestL = L; }
        }
        if (bestL <= minL || score(bestL) / ac[0] < 0.1) return;
        double a = score(bestL - 1), b = score(bestL), c = score(bestL + 1), den = a - 2 * b + c;
        double p = (bestL + (Math.Abs(den) > 1e-12 ? Math.Max(-0.5, Math.Min(0.5, 0.5 * (a - c) / den)) : 0)) * frameSec;
        if (period > 0 && Math.Abs(p - period) / period < 0.08) { period = period * 0.85 + p * 0.15; pendingCount = 0; }
        else if (pending > 0 && Math.Abs(p - pending) / pending < 0.08) { pending = (pending + p) / 2; if (++pendingCount >= 2 || period == 0) { period = pending; pending = 0; pendingCount = 0; } }
        else { pending = p; pendingCount = 0; }
    }
}

public static class Spectrum
{
    public static void Fft(double[] re, double[] im)
    {
        int n = re.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            int bit = n >> 1; for (; (j & bit) != 0; bit >>= 1) j ^= bit; j ^= bit;
            if (i < j) { double t = re[i]; re[i] = re[j]; re[j] = t; t = im[i]; im[i] = im[j]; im[j] = t; }
        }
        for (int len = 2; len <= n; len <<= 1)
        {
            double ang = -2 * Math.PI / len, wr = Math.Cos(ang), wi = Math.Sin(ang);
            for (int i = 0; i < n; i += len)
            {
                double cr = 1, ci = 0;
                for (int j = 0; j < len / 2; j++)
                {
                    int a = i + j, b = a + len / 2;
                    double tr = re[b] * cr - im[b] * ci, ti = re[b] * ci + im[b] * cr;
                    re[b] = re[a] - tr; im[b] = im[a] - ti; re[a] += tr; im[a] += ti;
                    double nr = cr * wr - ci * wi; ci = cr * wi + ci * wr; cr = nr;
                }
            }
        }
    }
}
