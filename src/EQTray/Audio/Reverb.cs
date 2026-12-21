namespace EQTray.Audio;

/// <summary>Small stereo Schroeder reverb used by the Ambience slider.</summary>
internal sealed class Reverb
{
    private static readonly int[] CombLengths = { 1116, 1188, 1277, 1356 };
    private static readonly int[] AllpassLengths = { 556, 441 };

    private readonly Comb[] _combLeft;
    private readonly Comb[] _combRight;
    private readonly Allpass[] _allpassLeft;
    private readonly Allpass[] _allpassRight;

    public Reverb(int sampleRate)
    {
        var scale = sampleRate / 44100.0;
        _combLeft = new Comb[CombLengths.Length];
        _combRight = new Comb[CombLengths.Length];
        _allpassLeft = new Allpass[AllpassLengths.Length];
        _allpassRight = new Allpass[AllpassLengths.Length];

        for (var i = 0; i < CombLengths.Length; i++)
        {
            var length = Math.Max(1, (int)(CombLengths[i] * scale));
            _combLeft[i] = new Comb(length);
            _combRight[i] = new Comb(length + 23);
        }

        for (var i = 0; i < AllpassLengths.Length; i++)
        {
            var length = Math.Max(1, (int)(AllpassLengths[i] * scale));
            _allpassLeft[i] = new Allpass(length);
            _allpassRight[i] = new Allpass(length + 23);
        }
    }

    public void Process(float left, float right, float wet, out float wetLeft, out float wetRight)
    {
        if (wet <= 0.0001f)
        {
            wetLeft = 0;
            wetRight = 0;
            return;
        }

        var send = (left + right) * 0.5f * 0.45f;
        var sumLeft = 0f;
        var sumRight = 0f;

        for (var i = 0; i < _combLeft.Length; i++)
        {
            sumLeft += _combLeft[i].Process(send, 0.76f, 0.30f);
            sumRight += _combRight[i].Process(send, 0.76f, 0.30f);
        }

        sumLeft *= 0.25f;
        sumRight *= 0.25f;

        for (var i = 0; i < _allpassLeft.Length; i++)
        {
            sumLeft = _allpassLeft[i].Process(sumLeft, 0.5f);
            sumRight = _allpassRight[i].Process(sumRight, 0.5f);
        }

        wetLeft = sumLeft * wet;
        wetRight = sumRight * wet;
    }

    private sealed class Comb
    {
        private readonly float[] _buffer;
        private int _index;
        private float _filterStore;

        public Comb(int length)
        {
            _buffer = new float[Math.Max(1, length)];
        }

        public float Process(float input, float feedback, float damping)
        {
            var output = _buffer[_index];
            _filterStore = output * (1 - damping) + _filterStore * damping;
            _buffer[_index] = input + _filterStore * feedback;
            if (++_index >= _buffer.Length)
            {
                _index = 0;
            }

            return output;
        }
    }

    private sealed class Allpass
    {
        private readonly float[] _buffer;
        private int _index;

        public Allpass(int length)
        {
            _buffer = new float[Math.Max(1, length)];
        }

        public float Process(float input, float feedback)
        {
            var buffered = _buffer[_index];
            var output = -input + buffered;
            _buffer[_index] = input + buffered * feedback;
            if (++_index >= _buffer.Length)
            {
                _index = 0;
            }

            return output;
        }
    }
}
