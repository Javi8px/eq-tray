namespace EQTray.Audio;

/// <summary>
/// The five-slider DSP chain. 0 on every slider is fully neutral.
/// Clarity  : presence peak + high shelf
/// Ambience : small stereo reverb
/// Surround : mid/side stereo widening
/// Dynamic  : compressor with makeup gain and a safety limiter
/// Bass     : low shelf
/// </summary>
internal sealed class DspChain
{
    private readonly int _sampleRate;
    private readonly TenBandEq _tenBandEq;
    private readonly Biquad _clarityLeft = new();
    private readonly Biquad _clarityRight = new();
    private readonly Biquad _presenceLeft = new();
    private readonly Biquad _presenceRight = new();
    private readonly Biquad _bassLeft = new();
    private readonly Biquad _bassRight = new();
    private readonly Reverb _reverb;
    private readonly float[] _target = new float[5];
    private readonly float[] _current = new float[5];
    private readonly float _smoothing;

    private volatile bool _bypass;
    private volatile float _masterGain = 1f;
    private float _currentGain = 1f;
    private int _coefficientCounter;
    private float _compressorEnvelope;
    private float _limiterEnvelope = 0.5f;

    // Level match: the filters and the compressor make the chain louder, so the
    // output level is pulled back to the level of the dry input.
    private volatile bool _levelMatch;
    private float _matchGain = 1f;
    private float _matchTarget = 1f;
    private float _matchSmoothing;
    private double _drySum;
    private double _wetSum;
    private int _matchFrames;
    private const int MatchBlockFrames = 24000; // 0.5 s at 48 kHz

    public DspChain(int sampleRate)
    {
        _sampleRate = sampleRate;
        _tenBandEq = new TenBandEq(sampleRate);
        _reverb = new Reverb(sampleRate);
        _smoothing = (float)(1 - Math.Exp(-1.0 / (0.015 * sampleRate)));
        _matchSmoothing = (float)(1 - Math.Exp(-1.0 / (0.35 * sampleRate)));
    }

    public bool Bypass
    {
        get => _bypass;
        set => _bypass = value;
    }

    /// <summary>True keeps the average output level the same as the dry input.</summary>
    public bool LevelMatch
    {
        get => _levelMatch;
        set => _levelMatch = value;
    }

    /// <summary>
    /// Keeps the output at the same average level as the dry input, so the same
    /// Windows volume sounds as loud with the effect on or off.
    /// </summary>
    public void SetMasterGain(float gain)
    {
        _masterGain = Math.Clamp(gain, 0f, 8f);
    }

    public void SetParameter(string key, int value)
    {
        value = Math.Clamp(value, 0, 10);
        var index = key switch
        {
            "Clarity" => 0,
            "Ambience" => 1,
            "Surround Sound" => 2,
            "Dynamic Boost" => 3,
            "Bass Boost" => 4,
            _ => -1
        };

        if (index >= 0)
        {
            _target[index] = value;
        }
    }

    public void SetEqGains(double[]? gains)
    {
        _tenBandEq.SetGains(gains);
    }

    public void Reset()
    {
        _tenBandEq.Reset();
        _current[0] = 0;
        _current[1] = 0;
        _current[2] = 0;
        _current[3] = 0;
        _current[4] = 0;
        _coefficientCounter = 0;
        _compressorEnvelope = 0;
        _limiterEnvelope = 0.5f;
        _currentGain = _masterGain;
        _matchGain = 1f;
        _matchTarget = 1f;
        _drySum = 0;
        _wetSum = 0;
        _matchFrames = 0;
        _clarityLeft.Reset();
        _clarityRight.Reset();
        _presenceLeft.Reset();
        _presenceRight.Reset();
        _bassLeft.Reset();
        _bassRight.Reset();
        UpdateCoefficients();
    }

    public void Process(float[] interleaved, int frames)
    {
        if (Bypass)
        {
            for (var frame = 0; frame < frames; frame++)
            {
                SmoothGain();
                var index = frame * 2;
                interleaved[index] *= _currentGain;
                interleaved[index + 1] *= _currentGain;
            }

            return;
        }

        _tenBandEq.Process(interleaved, frames);

        for (var frame = 0; frame < frames; frame++)
        {
            SmoothParameters();
            SmoothGain();
            if ((_coefficientCounter++ & 63) == 0)
            {
                UpdateCoefficients();
            }

            var index = frame * 2;
            var left = interleaved[index];
            var right = interleaved[index + 1];
            var dryLeft = left;
            var dryRight = right;

            // Bass shelf, presence and clarity.
            left = _bassLeft.Process(left);
            right = _bassRight.Process(right);
            left = _presenceLeft.Process(left);
            right = _presenceRight.Process(right);
            left = _clarityLeft.Process(left);
            right = _clarityRight.Process(right);

            // Surround: mid/side widening.
            var mid = (left + right) * 0.5f;
            var side = (left - right) * 0.5f * (1f + _current[2] * 0.09f);
            left = mid + side;
            right = mid - side;

            // Ambience: wet reverb added under the dry signal.
            _reverb.Process(left, right, _current[1] * 0.045f, out var wetLeft, out var wetRight);
            left += wetLeft;
            right += wetRight;

            // Dynamic boost before the output limiter.
            var dynamics = _current[3] / 10f;
            if (dynamics > 0.001f)
            {
                ApplyDynamics(ref left, ref right, dynamics);
            }

            _drySum += (double)dryLeft * dryLeft + (double)dryRight * dryRight;
            _wetSum += (double)left * left + (double)right * right;
            if (++_matchFrames >= MatchBlockFrames)
            {
                UpdateMatchTarget();
            }

            var goal = _levelMatch ? _matchTarget : 1f;
            _matchGain += (goal - _matchGain) * _matchSmoothing;

            left *= _currentGain * _matchGain;
            right *= _currentGain * _matchGain;
            ApplyLimiter(ref left, ref right);

            interleaved[index] = left;
            interleaved[index + 1] = right;
        }
    }

    private void UpdateMatchTarget()
    {
        var samples = _matchFrames * 2;
        var dryRms = Math.Sqrt(_drySum / samples);
        var wetRms = Math.Sqrt(_wetSum / samples);
        if (dryRms > 0.002 && wetRms > 1e-7)
        {
            // Cut at most 14 dB and add at most 3 dB.
            _matchTarget = Math.Clamp((float)(dryRms / wetRms), 0.2f, 1.41f);
        }

        _drySum = 0;
        _wetSum = 0;
        _matchFrames = 0;
    }

    private void ApplyLimiter(ref float left, ref float right)
    {
        var peak = MathF.Max(MathF.Abs(left), MathF.Abs(right));
        if (peak > _limiterEnvelope)
        {
            _limiterEnvelope = peak;
        }
        else
        {
            _limiterEnvelope *= 0.99995f;
        }

        if (_limiterEnvelope > 0.98f)
        {
            var gain = 0.98f / _limiterEnvelope;
            left *= gain;
            right *= gain;
        }
    }

    private void SmoothGain()
    {
        _currentGain += (_masterGain - _currentGain) * _smoothing;
    }

    private void SmoothParameters()
    {
        for (var i = 0; i < _current.Length; i++)
        {
            _current[i] += (_target[i] - _current[i]) * _smoothing;
        }
    }

    private void UpdateCoefficients()
    {
        var clarity = _current[0];
        var bass = _current[4];

        _clarityLeft.SetHighShelf(_sampleRate, 3500, clarity * 0.7);
        _clarityRight.SetHighShelf(_sampleRate, 3500, clarity * 0.7);
        _presenceLeft.SetPeaking(_sampleRate, 2500, 1.0, clarity * 0.35);
        _presenceRight.SetPeaking(_sampleRate, 2500, 1.0, clarity * 0.35);
        _bassLeft.SetLowShelf(_sampleRate, 110, bass * 1.2);
        _bassRight.SetLowShelf(_sampleRate, 110, bass * 1.2);
    }

    private void ApplyDynamics(ref float left, ref float right, float amount)
    {
        var peak = MathF.Max(MathF.Abs(left), MathF.Abs(right));
        var attack = 0.997f;
        var release = 0.9997f;
        _compressorEnvelope = peak > _compressorEnvelope
            ? attack * _compressorEnvelope + (1 - attack) * peak
            : release * _compressorEnvelope + (1 - release) * peak;

        var levelDb = 20 * MathF.Log10(MathF.Max(_compressorEnvelope, 1e-6f));
        const float threshold = -18f;
        var ratio = 1 + amount * 4f;
        var over = levelDb - threshold;
        var reductionDb = over > 0 ? over * (1 - 1 / ratio) : 0;
        var makeupDb = amount * 6f;
        var gain = MathF.Pow(10, (-reductionDb + makeupDb) / 20f);
        left *= gain;
        right *= gain;
    }
}
