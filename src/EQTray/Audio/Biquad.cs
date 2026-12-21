namespace EQTray.Audio;

/// <summary>Stereo biquad equaliser section (direct form 1).</summary>
internal sealed class Biquad
{
    private double _b0 = 1;
    private double _b1;
    private double _b2;
    private double _a1;
    private double _a2;
    private double _x1;
    private double _x2;
    private double _y1;
    private double _y2;

    public void Reset()
    {
        _x1 = _x2 = _y1 = _y2 = 0;
    }

    public void SetPeaking(double sampleRate, double frequency, double q, double gainDb)
    {
        if (Math.Abs(gainDb) < 0.001)
        {
            Configure(1, 0, 0, 1, 0, 0);
            return;
        }

        var a = Math.Pow(10, gainDb / 40.0);
        var w0 = 2 * Math.PI * frequency / sampleRate;
        var cos = Math.Cos(w0);
        var alpha = Math.Sin(w0) / (2 * q);
        Configure(
            1 + alpha * a,
            -2 * cos,
            1 - alpha * a,
            1 + alpha / a,
            -2 * cos,
            1 - alpha / a);
    }

    public void SetHighShelf(double sampleRate, double frequency, double gainDb, double slope = 1.0)
    {
        if (Math.Abs(gainDb) < 0.001)
        {
            Configure(1, 0, 0, 1, 0, 0);
            return;
        }

        var a = Math.Pow(10, gainDb / 40.0);
        var w0 = 2 * Math.PI * frequency / sampleRate;
        var cos = Math.Cos(w0);
        var sin = Math.Sin(w0);
        var alpha = sin / 2 * Math.Sqrt((a + 1 / a) * (1 / slope - 1) + 2);
        var twoSqrtAAlpha = 2 * Math.Sqrt(a) * alpha;
        Configure(
            a * ((a + 1) + (a - 1) * cos + twoSqrtAAlpha),
            -2 * a * ((a - 1) + (a + 1) * cos),
            a * ((a + 1) + (a - 1) * cos - twoSqrtAAlpha),
            (a + 1) - (a - 1) * cos + twoSqrtAAlpha,
            2 * ((a - 1) - (a + 1) * cos),
            (a + 1) - (a - 1) * cos - twoSqrtAAlpha);
    }

    public void SetLowShelf(double sampleRate, double frequency, double gainDb, double slope = 1.0)
    {
        if (Math.Abs(gainDb) < 0.001)
        {
            Configure(1, 0, 0, 1, 0, 0);
            return;
        }

        var a = Math.Pow(10, gainDb / 40.0);
        var w0 = 2 * Math.PI * frequency / sampleRate;
        var cos = Math.Cos(w0);
        var sin = Math.Sin(w0);
        var alpha = sin / 2 * Math.Sqrt((a + 1 / a) * (1 / slope - 1) + 2);
        var twoSqrtAAlpha = 2 * Math.Sqrt(a) * alpha;
        Configure(
            a * ((a + 1) - (a - 1) * cos + twoSqrtAAlpha),
            2 * a * ((a - 1) - (a + 1) * cos),
            a * ((a + 1) - (a - 1) * cos - twoSqrtAAlpha),
            (a + 1) + (a - 1) * cos + twoSqrtAAlpha,
            -2 * ((a - 1) + (a + 1) * cos),
            (a + 1) + (a - 1) * cos - twoSqrtAAlpha);
    }

    private void Configure(double b0, double b1, double b2, double a0, double a1, double a2)
    {
        _b0 = b0 / a0;
        _b1 = b1 / a0;
        _b2 = b2 / a0;
        _a1 = a1 / a0;
        _a2 = a2 / a0;
    }

    public float Process(float input)
    {
        var output = _b0 * input + _b1 * _x1 + _b2 * _x2 - _a1 * _y1 - _a2 * _y2;
        _x2 = _x1;
        _x1 = input;
        _y2 = _y1;
        _y1 = output;
        return (float)output;
    }
}
