namespace EQTray.Audio;

/// <summary>
/// Ten peaking bands from 62.5 Hz to 16 kHz, with the same band centres and filter design
/// as the Aviqualizer presets. The panel does not show these bands; a preset sets them.
/// </summary>
internal sealed class TenBandEq
{
    public const int BandCount = 10;

    public static readonly double[] BandFreqs =
    {
        62.5, 115.734, 214.311, 396.85, 734.867,
        1360.79, 2519.84, 4666.12, 8640.48, 16000.0
    };

    private readonly record struct Coefficients(
        bool On, double B0, double B1, double B2, double A1, double A2);

    private sealed class Section
    {
        public bool On;
        public double B0 = 1;
        public double B1;
        public double B2;
        public double A1;
        public double A2;
        public double L1, L2, R1, R2;

        public void Reset()
        {
            L1 = L2 = R1 = R2 = 0;
        }

        public double ProcessLeft(double x)
        {
            var y = L1 + B0 * x;
            L1 = (x - y) * B1 + L2;
            L2 = B2 * x - A2 * y;
            return y;
        }

        public double ProcessRight(double x)
        {
            var y = R1 + B0 * x;
            R1 = (x - y) * B1 + R2;
            R2 = B2 * x - A2 * y;
            return y;
        }
    }

    private readonly double _sampleRate;
    private readonly double _q;
    private readonly Section[] _sections = new Section[BandCount];
    private readonly object _gainLock = new();
    private readonly double[] _pendingGains = new double[BandCount];
    private volatile bool _gainsChanged;

    public TenBandEq(int sampleRate)
    {
        _sampleRate = sampleRate;
        var r = Math.Pow(BandFreqs[^1] / BandFreqs[0], 1.0 / (BandCount - 1));
        _q = Math.Max(1.0, Math.Sqrt(r) / (r - 1.0));
        for (var i = 0; i < BandCount; i++)
        {
            _sections[i] = new Section();
        }
    }

    /// <summary>Sets all ten band gains in dB. Null or a short array leaves missing bands flat.</summary>
    public void SetGains(double[]? gains)
    {
        lock (_gainLock)
        {
            for (var i = 0; i < BandCount; i++)
            {
                var gain = gains is not null && i < gains.Length ? gains[i] : 0;
                if (double.IsNaN(gain) || double.IsInfinity(gain))
                {
                    gain = 0;
                }

                _pendingGains[i] = Math.Clamp(gain, -12, 12);
            }

            _gainsChanged = true;
        }
    }

    public void Reset()
    {
        for (var i = 0; i < _sections.Length; i++)
        {
            _sections[i].Reset();
        }
    }

    public void Process(float[] interleaved, int frames)
    {
        if (_gainsChanged)
        {
            ApplyPendingGains();
        }

        var index = 0;
        for (var frame = 0; frame < frames; frame++, index += 2)
        {
            var left = (double)interleaved[index];
            var right = (double)interleaved[index + 1];
            for (var band = 0; band < BandCount; band++)
            {
                var section = _sections[band];
                if (!section.On)
                {
                    continue;
                }

                left = section.ProcessLeft(left);
                right = section.ProcessRight(right);
            }

            interleaved[index] = (float)left;
            interleaved[index + 1] = (float)right;
        }
    }

    private void ApplyPendingGains()
    {
        double[] gains;
        lock (_gainLock)
        {
            gains = (double[])_pendingGains.Clone();
            _gainsChanged = false;
        }

        for (var i = 0; i < BandCount; i++)
        {
            var designed = DesignPeaking(BandFreqs[i], gains[i], _q);
            var section = _sections[i];
            if (!designed.On)
            {
                if (section.On)
                {
                    section.Reset();
                }

                section.On = false;
                continue;
            }

            section.B0 = designed.B0;
            section.B1 = designed.B1;
            section.B2 = designed.B2;
            section.A1 = designed.A1;
            section.A2 = designed.A2;
            section.On = true;
        }
    }

    private Coefficients DesignPeaking(double centerFreq, double boostDb, double q)
    {
        if (Math.Abs(boostDb) < 1e-9 || centerFreq * 2 >= _sampleRate)
        {
            return default;
        }

        // The same narrowing rules as the FxSound peaking design used by Aviqualizer.
        if (centerFreq < 60)
        {
            var maxQ = (centerFreq - 20) * (19.0 / 40.0) + 1;
            if (q > maxQ)
            {
                q = maxQ;
            }
        }

        var absBoost = Math.Abs(boostDb);
        if (absBoost < 6)
        {
            var maxQ = absBoost * ((20.0 - 0.2) / 6.0) + 0.2;
            if (q > maxQ)
            {
                q = maxQ;
            }
        }

        var center = centerFreq / _sampleRate;
        var bandwidth = center / q;

        var a = Math.Tan(Math.PI * (center - 0.25));
        var asq = a * a;
        var amp = Math.Pow(10.0, boostDb / 20.0);

        double f;
        if (boostDb < 6 && boostDb > -6)
        {
            f = Math.Sqrt(amp);
        }
        else if (amp > 1)
        {
            f = amp / Math.Sqrt(2.0);
        }
        else
        {
            f = amp * Math.Sqrt(2.0);
        }

        var xfmbw = Bw2Angle(a, bandwidth);
        var c = 1 / Math.Tan(2 * Math.PI * xfmbw);
        var f2 = f * f;
        var tmp = amp * amp - f2;
        var alphad = Math.Abs(tmp) <= 1.65436e-24
            ? c
            : Math.Sqrt(c * c * (f2 - 1) / tmp);
        var alphan = amp * alphad;

        var a2Plus1 = 1 + asq;
        var minusA2Plus1 = 1 - asq;

        var b0 = a2Plus1 + alphan * minusA2Plus1;
        var b1 = 4 * a;
        var b2 = a2Plus1 - alphan * minusA2Plus1;
        var a0 = a2Plus1 + alphad * minusA2Plus1;
        var a2 = a2Plus1 - alphad * minusA2Plus1;

        var recip = 1 / a0;
        return new Coefficients(
            true,
            b0 * recip,
            b1 * recip,
            b2 * recip,
            b1 * recip,
            a2 * recip);
    }

    private static double Bw2Angle(double a, double bandwidth)
    {
        const double twoPi = 2 * Math.PI;
        var t = Math.Tan(twoPi * bandwidth);
        var a2 = a * a;
        var a4 = a2 * a2;

        var d = 2 * a2 * t;
        var sn = (1 + a4) * t;
        var cs = 1 - a4;
        var mag = Math.Sqrt(sn * sn + cs * cs);
        d /= mag;

        var delta = Math.Atan2(sn, cs);
        var asnd = Math.Asin(Math.Clamp(d, -1.0, 1.0));
        var theta = 0.5 * ((Math.PI - asnd) - delta);
        var tmp = 0.5 * (asnd - delta);
        if (tmp > 0 && tmp < theta)
        {
            theta = tmp;
        }

        if (bandwidth >= 0.5)
        {
            theta = 0.005;
        }

        return theta / twoPi;
    }
}
